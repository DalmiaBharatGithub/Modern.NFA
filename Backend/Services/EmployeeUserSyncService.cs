using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Services.Scheduler;

namespace NFA.Api.Services;

/// <summary>
/// Second step of the HR4U synchronisation: every active employee of dbo.employee_master with a dalmiabharat / dalmiacement e-mail is
/// compared with NFA_USER_MASTER (<see cref="Find"/>: employee code, e-mail, user name). Changed users are updated, new employees are added.
/// A text that is not in a master table does not stop anything: an existing user keeps the present value, a new user is added with
/// "not set" (0), listed in User Maintenance and completed there. Each problem goes to the error file and the discrepancy report.
/// Rules: the rules of the user type (Rules screen) are evaluated at every access, so a created or updated user has them at once; the entry for the
/// own Operating Unit (Rule 7) is written here.
/// Status, user type, flags, groups and permissions of existing users are never changed here.
/// </summary>
public sealed class EmployeeUserSyncService(
    IDbExecutor db, IEmployeeMirrorStore mirror, IHr4uIssueLog issueLog, IHr4uDiscrepancyService report, IOptions<EmployeeMasterOptions> options, IOptions<ApplicationOptions> app,
    ILogger<EmployeeUserSyncService> logger) : IEmployeeUserSyncService
{
    /// <summary>Name in CR_USER / CH_USER.</summary>
    public static readonly CurrentUser SystemUser = new(0, 0, "HR4U-SYNC", "HR4U-SYNC", string.Empty, 0, 0, 0, 0, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
    private const int StopAfterFailures = 25;
    private const string NotSaved = "Not saved";

    // Also shown on the Scheduler screen.
    internal const string UpdateSql =
        "UPDATE NFA_USER_MASTER SET NUM_USER_NAME = @Name, NUM_USER_MAIL = @Mail, NUM_USER_BUSINESS = @Bus, NUM_USER_OU = @Ou, NUM_USER_PRG = @Prg, NUM_DESIGNATION = @Desg, " +
        "CH_USER = @By, CH_DATE = GETDATE() WHERE NUM_USER_ID = @Id";
    internal const string InsertSql =
        "INSERT INTO NFA_USER_MASTER (NUM_USER_CODE, NUM_USER_WITHOUT_DOMAIN, NUM_USER_NAME, NUM_USER_MAIL, NUM_USER_BUSINESS, NUM_USER_OU, NUM_USER_PRG, " +
        "NUM_USER_TYPE, NUM_USER_ACTIVE, NUM_SME_INITIATOR, NUM_SME_FLAG, CR_DATE, CR_USER, NUM_UNIT_UNIVERSAL_APVR, NUM_UNIVERSAL_APVR, NUM_DESIGNATION) " +
        "VALUES (@Code, @Login, @Name, @Mail, @Bus, @Ou, @Prg, @Type, 1, 2, 2, GETDATE(), @By, 2, 2, @Desg)";

    private sealed record User(long Id, long Code, string Login, string Name, string Mail, int Business, int Unit, int PrGroup, int Designation, List<int> Lines, bool Active = true);

    public async Task<UserSyncResult> RunAsync(CancellationToken ct, IReadOnlyList<(EmployeeMasterRecord Employee, string Reason)>? leftOut = null)
    {
        JobProgress.Step(SchedulerTasks.UpdateUsers, "Reading the master tables");
        var o = options.Value;
        var issues = new List<Hr4uIssue>();
        var copy = await mirror.GetAllAsync(ct);
        var employees = copy.Where(e => EmployeeEligibility.IsEligible(e, o, DateTime.Today))
            .GroupBy(e => e.EmployeeCode, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderByDescending(e => e.SourceUpdatedOn ?? DateTime.MinValue).First())
            .OrderBy(e => e.EmployeeCode, StringComparer.OrdinalIgnoreCase).ToList();
        var map = await Hr4uMasterMap.LoadAsync(db, ct);
        var users = await db.QueryAsync(
            "SELECT NUM_USER_ID, NUM_USER_CODE, NUM_USER_WITHOUT_DOMAIN, NUM_USER_NAME, NUM_USER_MAIL, NUM_USER_BUSINESS, NUM_USER_OU, NUM_USER_PRG, NUM_DESIGNATION, NUM_LINES, NUM_USER_ACTIVE FROM NFA_USER_MASTER ORDER BY NUM_USER_ID",
            r => new User(r.Long("NUM_USER_ID"), r.Long("NUM_USER_CODE"), r.Str("NUM_USER_WITHOUT_DOMAIN"), r.Str("NUM_USER_NAME"), r.Str("NUM_USER_MAIL"),
                r.Int("NUM_USER_BUSINESS"), r.Int("NUM_USER_OU"), r.Int("NUM_USER_PRG"), r.Int("NUM_DESIGNATION"), Codes(r.Str("NUM_LINES")), r.Int("NUM_USER_ACTIVE") == 1), ct: ct);
        var byCode = users.Where(u => u.Code > 0).GroupBy(u => u.Code).ToDictionary(g => g.Key, g => g.First());
        var byMail = users.Where(u => u.Mail.Length > 0).GroupBy(u => u.Mail, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var byLogin = users.Where(u => u.Login.Length > 0).GroupBy(u => u.Login, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var current = employees.GroupBy(e => e.Email.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().EmployeeCode, StringComparer.OrdinalIgnoreCase);
        var newUserType = await NewUserTypeAsync(db, o, app.Value.AdminUserType, ct);

        int created = 0, updated = 0, notSaved = 0, failuresInARow = 0, position = 0;
        var done = new HashSet<long>();
        Dictionary<string, int>? limits = null;   // column lengths, read when a text was too long
        foreach (var e in employees)
        {
            ct.ThrowIfCancellationRequested();
            JobProgress.Count(position++, employees.Count);
            var unit = 0;
            void Issue(string result, string field, string value, string problem) => issues.Add(New(e, unit, result, field, value, problem));
            var mail = e.Email.Trim();
            var name = e.Name.Trim().ToUpperInvariant();
            var login = LoginOf(e, mail);
            var (user, sameNumber, note) = Find(e, mail, login, byCode, byMail, byLogin, current);
            unit = map.Match(e).Unit is > 0 and var wanted ? wanted : user?.Unit ?? 0;
            if (user is null && e.EmployeeNumber is not > 0) { Issue(NotSaved, "Employee code", e.EmployeeCode, "The employee code has no number"); notSaved++; continue; }
            if (user is not null && !done.Add(user.Id)) { Issue(NotSaved, "Employee code", e.EmployeeCode, $"NFA user {user.Name} (code {user.Code}) already belongs to another HR4U employee"); notSaved++; continue; }

            var m = map.Match(e, user?.Unit ?? 0, user?.PrGroup ?? 0);
            try
            {
                if (user is not null)
                {
                    if (note is not null) Issue("Unchanged", "Employee code", e.EmployeeCode, note);
                    if (!user.Active) Issue("Unchanged", "Status", EmployeeEligibility.StatusOf(e, o) ?? string.Empty, "Active in HR4U, but inactive in NFA; the user cannot sign in");
                    var mailOfOther = byMail.TryGetValue(mail, out var other) && other.Id != user.Id;
                    if (mailOfOther) Issue("Unchanged", "E-mail", mail, $"NFA user {other!.Name} (code {other.Code}) already has this e-mail address");
                    var changed = await UpdateAsync(user, name, mailOfOther ? user.Mail : mail, m, ct);
                    if (changed) updated++;
                    foreach (var x in m.Missing) Issue(changed ? "Updated" : "Unchanged", x.Field, x.Value, x.Problem + "; the present value was kept");
                }
                else
                {
                    var problem = name.Length == 0 ? "HR4U has no name for this employee"
                        : byLogin.TryGetValue(login, out var holder) ? $"User name '{login}' already belongs to NFA user {holder.Name} (code {holder.Code}, {holder.Mail})"
                        : newUserType <= 0 ? $"The user type '{o.DefaultUserTypeName}' is not in NFA_USER_TYPE; add it, or set EmployeeMaster:DefaultUserType" : null;
                    if (problem is not null) { Issue(NotSaved, "User", login, problem); notSaved++; continue; }
                    var id = await InsertAsync(db, SystemUser, e.EmployeeNumber!.Value, login, name, mail, m.Business, m.Unit, m.PrGroup, m.Designation, m.Line, newUserType, ct, allowSameNumber: sameNumber is not null);
                    if (sameNumber is not null) Issue("Created", "Employee code", e.EmployeeCode, $"NFA user {sameNumber.Name} ({sameNumber.Mail}) has the same number; both users were kept");
                    if (EmployeeEligibility.IsUnknownStatus(e, o)) Issue("Created", "Status", EmployeeEligibility.StatusOf(e, o)!, "Unknown status word, treated as active; add it to EmployeeMaster:ActiveStatusValues, or set the user to Inactive");
                    created++;
                    done.Add(id);
                    byLogin[login] = byMail[mail] = new User(id, e.EmployeeNumber.Value, login, name, mail, m.Business, m.Unit, m.PrGroup, m.Designation, []);
                    foreach (var x in m.Missing) Issue("Created", x.Field, x.Value, x.Problem + "; not set, please complete it");
                    foreach (var (field, text) in new[] { ("Business", e.Business), ("Operating unit", e.OperatingUnit), ("Department", e.Department), ("Designation", e.Designation) })
                        if (string.IsNullOrWhiteSpace(text)) Issue("Created", field, string.Empty, "Empty in HR4U; not set, please complete it");
                    if (map.MultiLine(m.Unit) && string.IsNullOrWhiteSpace(e.Line)) Issue("Created", "Line", string.Empty, "Empty in HR4U, but the operating unit has several lines; not set, please complete it");
                }
                failuresInARow = 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                notSaved++;
                logger.LogError(ex, "HR4U sync: employee {Code} could not be saved in NFA_USER_MASTER", e.EmployeeCode);
                var why = SaveError.Find(ex) is { } sql
                    ? SaveError.Explain(sql.Number, sql.Message, Written(e, user, login, name, mail), limits ??= await LimitsAsync(ct))
                    : (Field: "Database", Value: string.Empty, Problem: SaveError.Reason(ex));
                Issue(NotSaved, why.Field, why.Value, why.Problem);
                if (++failuresInARow < StopAfterFailures) continue;
                Issue(NotSaved, "Database", string.Empty, $"Stopped after {StopAfterFailures} failures in a row; the remaining employees follow with the next synchronisation");
                break;
            }
        }

        // The other direction: gone in HR4U, but still an active NFA user.
        foreach (var e in copy.Where(e => EmployeeEligibility.HasAllowedDomain(e.Email, o)))
        {
            if (EmployeeEligibility.WhyInactive(e, o, DateTime.Today) is not { } why || !byMail.TryGetValue(e.Email.Trim(), out var user) || !user.Active || done.Contains(user.Id)) continue;
            issues.Add(New(e, user.Unit, "Unchanged", "Status", EmployeeEligibility.StatusOf(e, o) ?? string.Empty, $"{why}, but the NFA user is still active; please check"));
        }
        foreach (var (e, reason) in leftOut ?? [])
            issues.Add(New(e, map.Match(e).Unit, NotSaved, "Status", string.Empty, $"{reason}; the employee is not synchronised until HR4U has a status"));

        JobProgress.Step(SchedulerTasks.WriteErrors, $"{issues.Count} problem(s)");
        try { await report.SaveAsync(issues, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "HR4U sync: the problems could not be saved in NFA_HR4U_DISCREPANCY"); }
        string? file = null;
        try { file = issueLog.Write(issues); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogError(ex, "HR4U sync: the error file could not be written"); }
        logger.LogInformation("HR4U sync, NFA_USER_MASTER: {Checked} employees, {Created} created, {Updated} updated, {NotSaved} not saved, {Issues} problems ({File})",
            employees.Count, created, updated, notSaved, issues.Count, file);
        return new UserSyncResult(employees.Count, created, updated, notSaved, issues.Count, file);
    }

    private static Hr4uIssue New(EmployeeMasterRecord e, int unit, string result, string field, string value, string problem) =>
        new(e.EmployeeCode, e.Name, e.Email, result, field, value, problem) { OuId = unit, OuText = e.OperatingUnit ?? string.Empty, Department = e.Department ?? string.Empty };

    /// <summary>The texts that were to be saved, by column.</summary>
    private static Dictionary<string, string> Written(EmployeeMasterRecord e, User? user, string login, string name, string mail) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["NUM_USER_NAME"] = name, ["NUM_USER_MAIL"] = mail, ["NUM_USER_WITHOUT_DOMAIN"] = user?.Login ?? login, ["NUM_USER_CODE"] = e.EmployeeCode,
    };

    private async Task<Dictionary<string, int>> LimitsAsync(CancellationToken ct)
    {
        try
        {
            return (await db.QueryAsync("SELECT COLUMN_NAME, CHARACTER_MAXIMUM_LENGTH LEN FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'NFA_USER_MASTER' AND CHARACTER_MAXIMUM_LENGTH > 0",
                r => (Name: r.Str("COLUMN_NAME"), Len: r.Int("LEN")), ct: ct)).ToDictionary(x => x.Name, x => x.Len, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "The column lengths of NFA_USER_MASTER could not be read"); return []; }
    }

    private static string LoginOf(EmployeeMasterRecord e, string mail) => !string.IsNullOrWhiteSpace(e.Login) ? e.Login.Trim() : mail[..mail.IndexOf('@')];

    /// <summary>
    /// The NFA user of an employee. The number alone is not enough: HR4U codes can have letters ("DBL1234" and "1234" have the same number), so a holder of
    /// the number whose e-mail belongs to another current employee is somebody else. A user name whose e-mail nobody else has is the same person with
    /// a changed e-mail domain.
    /// </summary>
    /// <returns>The user (null = new), the other user with the same number, and a remark for the report.</returns>
    private static (User? User, User? SameNumber, string? Note) Find(EmployeeMasterRecord e, string mail, string login, Dictionary<long, User> byCode, Dictionary<string, User> byMail,
        Dictionary<string, User> byLogin, Dictionary<string, string> current)
    {
        bool Free(User u) => u.Mail.Length == 0 || !current.TryGetValue(u.Mail, out var owner) || owner.Equals(e.EmployeeCode, StringComparison.OrdinalIgnoreCase);
        var code = e.EmployeeNumber is { } n && byCode.TryGetValue(n, out var c) ? c : null;
        if (byMail.TryGetValue(mail, out var m))
        {
            // Same e-mail, other number: the present user of the number counts only when the number is really the employee's.
            if (code is null || code.Id == m.Id) return (m, null, code is null && e.EmployeeNumber is > 0 ? $"Found by e-mail; NFA has the employee code {m.Code}" : null);
            return Free(code) && current.TryGetValue(mail, out var owner) && !owner.Equals(e.EmployeeCode, StringComparison.OrdinalIgnoreCase) ? (code, null, null) : (m, null, $"Found by e-mail; the number belongs to NFA user {code.Name} ({code.Mail})");
        }
        if (code is not null && Free(code)) return (code, null, null);
        if (byLogin.TryGetValue(login, out var l) && Free(l) && SameLocalPart(l.Mail, mail)) return (l, null, $"Found by user name '{login}'; NFA had the e-mail {l.Mail} and the employee code {l.Code}");
        return (null, code, null);
    }

    private static bool SameLocalPart(string a, string b) => a.Length == 0 || a.Split('@')[0].Equals(b.Split('@')[0], StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes only when something is different, so CH_DATE shows real changes.</summary>
    private async Task<bool> UpdateAsync(User u, string name, string mail, Hr4uMatch m, CancellationToken ct)
    {
        var next = u with
        {
            Name = name.Length > 0 ? name : u.Name, Mail = mail, Business = m.Business > 0 ? m.Business : u.Business, Unit = m.Unit > 0 ? m.Unit : u.Unit,
            PrGroup = m.PrGroup > 0 ? m.PrGroup : u.PrGroup, Designation = m.Designation > 0 ? m.Designation : u.Designation,
        };
        // One line per user, of the own unit: the HR4U line; without one the present line stays, unless the user moved to another unit.
        var lines = m.Line > 0 ? [m.Line] : next.Unit == u.Unit ? u.Lines.ToList() : [];
        var linesChanged = !lines.ToHashSet().SetEquals(u.Lines);
        if (!linesChanged && next == u) return false;
        await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync(
                UpdateSql,
                new DbParams().Add("Name", next.Name).Add("Mail", next.Mail).Add("Bus", next.Business).Add("Ou", next.Unit).Add("Prg", next.PrGroup).Add("Desg", next.Designation)
                    .Add("By", SystemUser.UserName).Add("Id", u.Id), ct: ct);
            if (linesChanged) await UserAdminService.SaveLinesAsync(s, SystemUser, u.Id, lines, ct);
            await UserAdminService.EnsureHomeUnitAsync(s, SystemUser, u.Id, ct);
            return true;
        }, ct: ct);
        return true;
    }

    /// <summary>New NFA user from HR4U with the entry for the own Operating Unit.</summary>
    internal static Task<long> InsertAsync(IDbExecutor db, CurrentUser by, long code, string login, string name, string mail,
        int business, int unit, int prGroup, int designation, int line, int userType, CancellationToken ct, bool allowSameNumber = false) =>
        db.InTransactionAsync(async s =>
        {
            var dup = Convert.ToInt32(await s.ExecuteScalarAsync(
                "SELECT COUNT(1) FROM NFA_USER_MASTER WITH (UPDLOCK, HOLDLOCK) WHERE NUM_USER_WITHOUT_DOMAIN = @Login OR NUM_USER_MAIL = @Mail OR (@Same = 0 AND TRY_CONVERT(bigint, NUM_USER_CODE) = @Code)",
                new { Login = login, Mail = mail, Code = code, Same = allowSameNumber ? 1 : 0 }, ct: ct) ?? 0);
            if (dup > 0) throw new ConflictException($"A user with user name '{login}', this e-mail or employee code already exists in NFA.");

            await s.ExecuteAsync(
                InsertSql,
                new DbParams().Add("Code", code).Add("Login", login).Add("Name", name).Add("Mail", mail).Add("Bus", business).Add("Ou", unit).Add("Prg", prGroup)
                    .Add("Type", userType).Add("By", by.UserName.ToUpperInvariant()).Add("Desg", designation), ct: ct);
            // Read back by the unique login: works with triggers on the table and needs no identity function.
            var id = Convert.ToInt64(await s.ExecuteScalarAsync("SELECT MAX(NUM_USER_ID) FROM NFA_USER_MASTER WHERE NUM_USER_WITHOUT_DOMAIN = @Login", new { Login = login }, ct: ct) ?? 0);
            if (id <= 0) throw new InvalidOperationException("The new user was not found after the insert.");
            if (line > 0) await UserAdminService.SaveLinesAsync(s, by, id, [line], ct);
            await UserAdminService.ApplyNewUserRulesAsync(s, by, id, ct);
            return id;
        }, ct: ct);

    /// <summary>User type of new employees: the configured code, else the type named DefaultUserTypeName ("Regular User"). 0 = not found; ADMIN is never returned.</summary>
    internal static async Task<int> NewUserTypeAsync(IDbSession db, EmployeeMasterOptions o, int adminUserType, CancellationToken ct)
    {
        if (o.DefaultUserType > 0) return o.DefaultUserType == adminUserType ? 0 : o.DefaultUserType;
        static string Norm(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        var wanted = Norm(o.DefaultUserTypeName ?? string.Empty);
        if (wanted.Length == 0) return 0;
        var types = await db.QueryAsync("SELECT NUT_CODE, NUT_DESC FROM NFA_USER_TYPE ORDER BY NUT_CODE", r => (Code: r.Int("NUT_CODE"), Name: Norm(r.Str("NUT_DESC"))), ct: ct);
        // "Regular", "Regular User" and "Regular Users" are the same type.
        static string Stem(string s) => s.EndsWith(" USERS", StringComparison.Ordinal) ? s[..^6] : s.EndsWith(" USER", StringComparison.Ordinal) ? s[..^5] : s;
        return types.Where(t => t.Code > 0 && t.Code != adminUserType && Stem(t.Name) == Stem(wanted)).Select(t => t.Code).FirstOrDefault();
    }

    internal static List<int> Codes(string list) =>
        list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => int.TryParse(x, out var i) ? i : 0).Where(i => i > 0).Distinct().ToList();
}
