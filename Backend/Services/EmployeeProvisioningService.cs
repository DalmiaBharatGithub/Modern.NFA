using System.Diagnostics;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// User Maintenance → Import from HR4U.
/// - Search: read-only query of HR4U MySQL (falls back to the MSSQL employee_master copy when MySQL is unreachable). Nothing is saved.
/// - Download Search Results: the listed employees are copied from MySQL into the MSSQL employee_master (same MERGE as the sync).
/// - Import (one row): the employee is copied into the MSSQL employee_master, then NFA_USER_MASTER is inserted (new employee)
///   or updated (employee code / e-mail already in NFA: name, e-mail, business, unit, department, designation).
///   The saved NFA record is returned for the edit form. If mandatory NFA values cannot be matched, nothing is saved and
///   the result is "NeedsInput" so the New User form opens pre-filled.
/// HR4U business / unit / line / department / designation text is matched to the NFA masters (<see cref="Hr4uMasterMap"/>); unmatched values use the
/// EmployeeMaster defaults (0 = not set).
/// </summary>
public sealed class EmployeeProvisioningService(
    IDbExecutor db, IEmployeeMasterSource source, IEmployeeMirrorStore mirror, IUserAdminService users,
    IOptions<EmployeeMasterOptions> options, IOptions<ApplicationOptions> app, ILogger<EmployeeProvisioningService> logger) : IEmployeeProvisioningService
{
    private const int MaxResults = 50;
    private const int MaxDownload = 500;

    public async Task<(IReadOnlyList<Hr4uEmployeeDto> Items, bool FromLocalCopy)> SearchAsync(string? text, CancellationToken ct)
    {
        EnsureEnabled();
        var t = (text ?? string.Empty).Trim();
        if (t.Length < 3) throw new BadRequestException("Enter at least 3 characters of the employee code, name or e-mail.");

        List<EmployeeMasterRecord> rows;
        var fromLocal = false;
        try
        {
            rows = await source.SearchAsync(t, MaxResults, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "HR4U search: MySQL not reachable – searching the MSSQL copy");
            fromLocal = true;
            try { rows = await mirror.SearchAsync(t, MaxResults, ct); }
            catch (Exception local) when (local is not OperationCanceledException)
            {
                logger.LogError(local, "HR4U search: the MSSQL copy cannot be searched either");
                throw new BusinessRuleException($"The employee search is not possible: HR4U is not reachable and the local copy ({options.Value.MirrorTable}) cannot be read. The reason is in the Error log of the application.");
            }
        }
        return (await PrepareAsync(rows, ct), fromLocal);
    }

    public async Task<IReadOnlyList<Hr4uTraceStepDto>> TraceAsync(string? email, CancellationToken ct)
    {
        var mail = (email ?? string.Empty).Trim();
        if (!mail.Contains('@') || mail.Length > 150) throw new BadRequestException("Please enter the full e-mail address.");
        var o = options.Value;
        var steps = new List<Hr4uTraceStepDto>();
        void Step(string title, string state, string detail) => steps.Add(new Hr4uTraceStepDto(title, state, detail));

        if (!o.Enabled || !o.UpdateUserMaster) Step("Synchronisation", "problem", !o.Enabled ? "HR4U is switched off (EmployeeMaster:Enabled)." : "The update of NFA users is switched off (EmployeeMaster:UpdateUserMaster).");
        List<EmployeeMasterRecord> found = [];
        try
        {
            found = await source.SearchAsync(mail, 5, ct);
            // The same person can have the other mail domain in HR4U.
            if (found.Count == 0) found = await source.SearchAsync(mail[..(mail.IndexOf('@') + 1)], 5, ct);
            if (found.Count == 0) Step("HR4U", "problem", $"No row with this e-mail address in {o.Table}, column {o.Columns.Email}. The address must be entered in HR4U first.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "HR4U trace: MySQL not reachable");
            Step("HR4U", "problem", "HR4U is not reachable; the reason is in the Error log of the application.");
        }
        foreach (var r in found)
        {
            var same = r.Email.Equals(mail, StringComparison.OrdinalIgnoreCase);
            Step("HR4U", same ? "ok" : "problem", $"{r.Name}, employee code {r.EmployeeCode}, e-mail {r.Email}{(same ? "" : " (another address than the one you entered)")}, unit '{r.OperatingUnit}', department '{r.Department}', status '{EmployeeEligibility.StatusOf(r, o)}'.");
            if (!EmployeeEligibility.HasAllowedDomain(r.Email, o)) Step("E-mail domain", "problem", $"Only {string.Join(" and ", o.AllowedEmailDomains)} addresses are synchronised.");
            if (EmployeeEligibility.WhyInactive(r, o, DateTime.Today) is { } why) Step("Active employee", "problem", $"{why}. Only active employees are synchronised.");
            else Step("Active employee", "ok", "Yes.");
            if (r.EmployeeNumber is not > 0) Step("Employee code", "problem", "The code has no number and cannot be used in NFA.");
            var copied = await mirror.FindByCodeAsync(r.EmployeeCode, ct) is not null;
            Step("Copy (employee_master)", copied ? "ok" : "problem", !copied ? "Not copied yet; it comes with the next synchronisation when the checks above are ok." : "Copied.");
        }

        var number = found.Select(r => r.EmployeeNumber ?? 0).FirstOrDefault(n => n > 0);
        var users = await db.QueryAsync(
            "SELECT NUM_USER_NAME, NUM_USER_MAIL, NUM_USER_CODE, NUM_USER_WITHOUT_DOMAIN, NUM_USER_ACTIVE, ISNULL(TRY_CONVERT(int, NUM_USER_BUSINESS), 0) B, ISNULL(TRY_CONVERT(int, NUM_USER_OU), 0) O, ISNULL(TRY_CONVERT(int, NUM_USER_PRG), 0) P " +
            "FROM NFA_USER_MASTER WHERE NUM_USER_MAIL = @Mail OR NUM_USER_WITHOUT_DOMAIN = @Login OR (@Code > 0 AND TRY_CONVERT(bigint, NUM_USER_CODE) = @Code)",
            r => (Name: r.Str("NUM_USER_NAME"), Mail: r.Str("NUM_USER_MAIL"), Code: r.Long("NUM_USER_CODE"), Login: r.Str("NUM_USER_WITHOUT_DOMAIN"), Active: r.Int("NUM_USER_ACTIVE") == 1, Business: r.Int("B"), Ou: r.Int("O"), Prg: r.Int("P")),
            new { Mail = mail, Login = mail[..mail.IndexOf('@')], Code = number }, ct: ct);
        if (users.Count == 0) Step("NFA user", "problem", "Not in NFA_USER_MASTER. When the checks above are ok, run Sync now or import the employee.");
        foreach (var u in users)
        {
            var same = u.Mail.Equals(mail, StringComparison.OrdinalIgnoreCase);
            var missing = new[] { (u.Business, "business"), (u.Ou, "operating unit"), (u.Prg, "department") }.Where(x => x.Item1 <= 0).Select(x => x.Item2).ToList();
            Step("NFA user", same && u.Active && missing.Count == 0 ? "ok" : "problem", $"{u.Name}, code {u.Code}, user name {u.Login}, e-mail {u.Mail}, {(u.Active ? "active" : "INACTIVE")}." +
                (same ? "" : " This user has the same user name or employee code, but another e-mail address.") + (missing.Count > 0 ? $" Not set: {string.Join(", ", missing)} (Review user master)." : ""));
        }
        foreach (var p in await db.QueryAsync("SELECT TOP(10) NHD_RUN_DATE, NHD_RESULT, NHD_FIELD, NHD_VALUE, NHD_PROBLEM FROM NFA_HR4U_DISCREPANCY WHERE NHD_MAIL = @Mail ORDER BY NHD_ID",
                     r => $"{r.Date("NHD_RUN_DATE"):dd-MMM-yyyy HH:mm}, {r.Str("NHD_RESULT")}, {r.Str("NHD_FIELD")} '{r.Str("NHD_VALUE")}': {r.Str("NHD_PROBLEM")}", new { Mail = mail }, ct: ct))
            Step("Last synchronisation", "info", p);
        return steps;
    }

    public async Task<EmployeeSyncResult> DownloadAsync(IReadOnlyCollection<string> employeeCodes, CancellationToken ct)
    {
        EnsureEnabled();
        var codes = employeeCodes.Select(c => c?.Trim() ?? string.Empty).Where(c => c.Length > 0)
                                 .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (codes.Count == 0) throw new BadRequestException("No employees to download.");
        if (codes.Count > MaxDownload) throw new BadRequestException($"At most {MaxDownload} employees can be downloaded at a time.");

        var sw = Stopwatch.StartNew();
        var rows = Eligible(await FromHr4uAsync(() => source.GetByCodesAsync(codes, ct)));
        var (inserted, updated) = await mirror.UpsertAsync(rows, ct);
        logger.LogInformation("HR4U download: {Count} requested, {Pulled} found, {Inserted} inserted, {Updated} updated", codes.Count, rows.Count, inserted, updated);
        return new EmployeeSyncResult(rows.Count, inserted, updated, sw.Elapsed);
    }

    public async Task<Hr4uImportResultDto> ImportAsync(CurrentUser by, string employeeCode, CancellationToken ct, int? onlyOu = null)
    {
        EnsureEnabled();
        var code = (employeeCode ?? string.Empty).Trim();
        if (code.Length == 0) throw new BadRequestException("Employee code is required.");

        // 1) HR4U row -> MSSQL employee_master (MySQL first; the MSSQL copy when MySQL is unreachable)
        EmployeeMasterRecord? rec = null;
        var fromMySql = false;
        try
        {
            rec = (await source.GetByCodesAsync([code], ct)).FirstOrDefault();
            fromMySql = rec is not null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "HR4U import: MySQL not reachable – using the MSSQL copy for {Code}", code);
        }
        rec ??= await mirror.FindByCodeAsync(code, ct) ?? throw new NotFoundException($"Employee {code} not found in HR4U.");
        if (!EmployeeEligibility.IsEligible(rec, options.Value, DateTime.Today))
            throw new BusinessRuleException($"{rec.Name} ({code}) cannot be imported: only active employees with a {string.Join(" or ", options.Value.AllowedEmailDomains)} e-mail address are taken from HR4U.");
        var emp = (await PrepareAsync([rec], ct))[0];
        if (onlyOu is { } unit && emp.OuId != unit)
            throw new ForbiddenException($"{emp.Name} ({code}) belongs to {(string.IsNullOrWhiteSpace(rec.OperatingUnit) ? "no operating unit" : $"the unit '{rec.OperatingUnit}'")} in HR4U. You maintain only your own unit (Rule 12).");
        if (fromMySql) await mirror.UpsertAsync([rec], ct);
        if (emp.UserCode <= 0) throw new BadRequestException($"Employee code '{emp.EmployeeCode}' is not numeric and cannot be used as the NFA employee code.");

        // 2a) Already in NFA -> update the HR4U-maintained columns
        if (emp.ExistingUserId is long existingId)
        {
            await UpdateUserAsync(by, existingId, emp, ct);
            logger.LogInformation("HR4U import: user {Id} updated from employee {Code} by {By}", existingId, emp.EmployeeCode, by.UserId);
            return new Hr4uImportResultDto("Updated", await users.GetAsync(existingId, ct), emp, []);
        }

        // 2b) New -> insert, only when every mandatory NFA value is known
        var missing = new List<string>();
        if (emp.UserName.Length == 0) missing.Add("User name");
        if (emp.Name.Length == 0) missing.Add("Name");
        if (!emp.Email.Contains('@')) missing.Add("e-Mail");
        if (emp.BusinessId <= 0) missing.Add($"Business{Hint(emp, "Business")}");
        if (emp.OuId <= 0) missing.Add($"Operating unit{Hint(emp, "Operating unit")}");
        if (emp.PrgId <= 0) missing.Add($"Department{Hint(emp, "Department")}");
        if (emp.DesignationId <= 0) missing.Add($"Designation{Hint(emp, "Designation")}");
        if (emp.UserType <= 0) missing.Add("User type");
        if (missing.Count > 0) return new Hr4uImportResultDto("NeedsInput", null, emp, missing);

        var id = await EmployeeUserSyncService.InsertAsync(db, by, emp.UserCode, emp.UserName, emp.Name, emp.Email, emp.BusinessId, emp.OuId, emp.PrgId, emp.DesignationId, emp.LineId, emp.UserType, ct);
        logger.LogInformation("HR4U import: user {Id} created from employee {Code} by {By}", id, emp.EmployeeCode, by.UserId);
        return new Hr4uImportResultDto("Created", await users.GetAsync(id, ct), emp, []);
    }

    private const int MaxReport = 20000;

    public async Task<Hr4uPeriodReportDto> PeriodReportAsync(DateTime from, DateTime to, string? basis, int? onlyOu, CancellationToken ct)
    {
        EnsureEnabled();
        if (from == default || to == default) throw new BadRequestException("Please enter the from date and the to date.");
        if (from.Date > to.Date) throw new BadRequestException("The from date must not be after the to date.");
        bool created = !string.Equals(basis, "modified", StringComparison.OrdinalIgnoreCase), modified = !string.Equals(basis, "created", StringComparison.OrdinalIgnoreCase);
        var o = options.Value;
        (List<EmployeeMasterRecord> Rows, string CreatedOn, string UpdatedOn) found = default;
        await FromHr4uAsync(async () => (found = await source.GetByPeriodAsync(from, to, created, modified, MaxReport + 1, ct)).Rows);
        if (created && !modified && found.CreatedOn.Length == 0) throw new BusinessRuleException("HR4U has no creation date in employee_master (setting EmployeeMaster:Columns:CreatedOn). Please select Modified.");
        if (found.CreatedOn.Length == 0 && found.UpdatedOn.Length == 0) throw new BusinessRuleException("HR4U has neither a creation date nor a change date in employee_master, so a period cannot be selected.");

        // One row per employee: the latest version.
        var rows = found.Rows.Take(MaxReport).GroupBy(r => r.EmployeeCode, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderByDescending(r => r.SourceUpdatedOn ?? DateTime.MinValue).First()).ToList();
        var byCode = rows.ToDictionary(r => r.EmployeeCode, StringComparer.OrdinalIgnoreCase);
        static DateTime? Date(EmployeeMasterRecord r, string column) => column.Length > 0 && r.Values.TryGetValue(column, out var v) ? v is DateTime d ? d : DateTime.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : null : null;
        var result = (await PrepareAsync(rows, ct)).Where(e => onlyOu is null || e.OuId == onlyOu).Select(e =>
        {
            var r = byCode[e.EmployeeCode];
            var blocked = r.EmployeeNumber is not > 0 ? "The employee code has no number"
                : r.Email.Length == 0 ? "HR4U has no e-mail address"
                : !EmployeeEligibility.HasAllowedDomain(r.Email, o) ? $"Only {string.Join(" and ", o.AllowedEmailDomains)} addresses are allowed"
                : EmployeeEligibility.WhyInactive(r, o, DateTime.Today);
            var last = EmployeeEligibility.LastWorkingDay(r, o);
            return new Hr4uPeriodRowDto(e, EmployeeEligibility.StatusOf(r, o), Date(r, found.CreatedOn), Date(r, found.UpdatedOn), e.ExistingUserId is null ? "MISSING" : e.ExistingStatus == "Active" ? "PRESENT" : "INACTIVE", blocked, last, last?.Date < DateTime.Today);
        }).ToList();
        logger.LogInformation("HR4U missing employees {From:yyyy-MM-dd} to {To:yyyy-MM-dd} ({Basis}): {Found} records, {Missing} missing", from, to, basis ?? "both", rows.Count, result.Count(x => x.State == "MISSING"));
        return new Hr4uPeriodReportDto(result, found.CreatedOn.Length > 0, found.UpdatedOn.Length > 0, found.Rows.Count > MaxReport);
    }

    public async Task<IReadOnlyList<Hr4uListImportDto>> ImportListAsync(CurrentUser by, IReadOnlyCollection<string> employeeCodes, int? onlyOu, CancellationToken ct)
    {
        var list = new List<Hr4uListImportDto>();
        foreach (var code in employeeCodes.Select(c => c?.Trim() ?? string.Empty).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            try
            {
                var r = await ImportAsync(by, code, ct, onlyOu);
                list.Add(r.Action == "NeedsInput" ? new(code, r.Action, "Please complete: " + string.Join(", ", r.Missing), r.Employee) : new(code, r.Action, (r.Action == "Created" ? "User created in NFA" : "User updated in NFA") + (NotUpdated(r.Employee) is { Length: > 0 } not ? "." + not : string.Empty), r.Employee));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (ex is not AppException) logger.LogError(ex, "HR4U import of employee {Code} failed", code);
                var why = SaveError.Find(ex) is { } sql ? SaveError.Explain(sql.Number, sql.Message, new Dictionary<string, string>(), new Dictionary<string, int>()).Problem : SaveError.Reason(ex);
                list.Add(new(code, "Failed", why));
            }
        return list;
    }

    public async Task<Hr4uExportDto> ExportAsync(IReadOnlyCollection<string>? employeeCodes, CancellationToken ct, int? onlyOu = null)
    {
        EnsureEnabled();
        var codes = employeeCodes?.Select(c => c?.Trim() ?? string.Empty).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (codes is { Count: 0 }) throw new BadRequestException("No employees to export.");

        List<EmployeeMasterRecord> rows;
        var fromLocal = false;
        try
        {
            rows = codes is null ? await source.GetAllAsync(ct) : await source.GetByCodesAsync(codes, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "HR4U export: MySQL not reachable – exporting the MSSQL copy");
            rows = codes is null ? await mirror.GetAllAsync(ct) : await mirror.GetByCodesAsync(codes, ct);
            fromLocal = true;
        }

        // Requirement 6: only active employees with a dalmiabharat / dalmiacement e-mail address.
        var total = rows.Count;
        rows = Eligible(rows);
        if (onlyOu is { } unit)
        {
            var map = await Hr4uMasterMap.LoadAsync(db, ct);
            rows = rows.Where(r => map.Unit(r.OperatingUnit) == unit).ToList();
            total = rows.Count;   // the number of the other units is not told
        }

        // one row per employee code (latest update wins); rows without an employee code never reach this point (mapper)
        var unique = rows.GroupBy(r => r.EmployeeCode, StringComparer.OrdinalIgnoreCase)
                         .Select(g => g.OrderByDescending(r => r.SourceUpdatedOn ?? DateTime.MinValue).First())
                         .OrderBy(r => r.EmployeeCode, StringComparer.OrdinalIgnoreCase).ToList();
        var columns = unique.SelectMany(r => r.Values.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        static string? Text(object? v) => v switch
        {
            null => null,
            DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            byte[] b => Convert.ToBase64String(b),
            _ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
        };
        var data = unique.Select(r => (IReadOnlyList<string?>)columns.Select(c => r.Values.TryGetValue(c, out var v) ? Text(v) : null).ToList()).ToList();
        logger.LogInformation("HR4U export: {Count} employee(s) ({Scope})", data.Count, codes is null ? "all" : $"{codes.Count} requested");
        return new Hr4uExportDto(columns, data, fromLocal, rows.Count - unique.Count, total - rows.Count);
    }

    /// <summary>The HR4U text and the reason, without the field name.</summary>
    private static string Hint(Hr4uEmployeeDto e, string field) => e.NotMatched?.FirstOrDefault(x => x.StartsWith(field + " '", StringComparison.Ordinal)) is { } why ? $" ({why[(field.Length + 1)..]})" : " (empty in HR4U)";

    /// <summary>What an update from HR4U could not change.</summary>
    internal static string NotUpdated(Hr4uEmployeeDto? e) => e?.NotMatched is { Count: > 0 } n ? " Not updated: " + string.Join("; ", n) + "." : string.Empty;

    /// <summary>Updates name, e-mail (unless another NFA user has it) and the organisation values that matched; everything else is kept.</summary>
    private async Task UpdateUserAsync(CurrentUser by, long userId, Hr4uEmployeeDto e, CancellationToken ct)
    {
        var n = await db.ExecuteAsync(
            "UPDATE NFA_USER_MASTER SET " +
            "NUM_USER_NAME = CASE WHEN @Name <> '' THEN @Name ELSE NUM_USER_NAME END, " +
            "NUM_USER_MAIL = CASE WHEN @Mail LIKE '%_@_%' AND NOT EXISTS (SELECT 1 FROM NFA_USER_MASTER X WHERE X.NUM_USER_MAIL = @Mail AND X.NUM_USER_ID <> @Id) " +
            "  THEN @Mail ELSE NUM_USER_MAIL END, " +
            "NUM_USER_BUSINESS = CASE WHEN @Bus > 0 THEN @Bus ELSE NUM_USER_BUSINESS END, " +
            "NUM_USER_OU = CASE WHEN @Ou > 0 THEN @Ou ELSE NUM_USER_OU END, " +
            "NUM_USER_PRG = CASE WHEN @Prg > 0 THEN @Prg ELSE NUM_USER_PRG END, " +
            "NUM_DESIGNATION = CASE WHEN @Desg > 0 THEN @Desg ELSE NUM_DESIGNATION END, " +
            "CH_USER = @By, CH_DATE = GETDATE() WHERE NUM_USER_ID = @Id",
            new DbParams().Add("Name", e.Name).Add("Mail", e.Email).Add("Bus", e.BusinessId).Add("Ou", e.OuId).Add("Prg", e.PrgId)
                .Add("Desg", e.DesignationId).Add("By", by.UserName).Add("Id", userId), ct: ct);
        if (n == 0) throw new NotFoundException("User not found.");
        // One line per user: the HR4U line, otherwise the present line of the unit. Lines of a former unit are removed.
        await db.InTransactionAsync(async s =>
        {
            var own = await s.QueryAsync("SELECT L.NUL_LINE_CODE C FROM NFA_USER_LINES L JOIN NFA_LINE_MASTER M ON M.NLM_CODE = L.NUL_LINE_CODE JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = L.NUL_USER_ID " +
                "WHERE L.NUL_USER_ID = @Id AND M.NLM_OU = TRY_CONVERT(int, U.NUM_USER_OU)", r => r.Int("C"), new { Id = userId }, ct: ct);
            await UserAdminService.SaveLinesAsync(s, by, userId, e.LineId > 0 ? [e.LineId] : own, ct);
            return true;
        }, ct: ct);
        await UserAdminService.EnsureHomeUnitAsync(db, by, userId, ct);   // the import may have moved the user to another unit
    }

    /// <summary>HR4U rows → DTOs with matched NFA codes and the NFA user each one already matches (employee code or e-mail).</summary>
    private async Task<IReadOnlyList<Hr4uEmployeeDto>> PrepareAsync(List<EmployeeMasterRecord> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var o = options.Value;
        var map = await Hr4uMasterMap.LoadAsync(db, ct);
        var userType = await EmployeeUserSyncService.NewUserTypeAsync(db, o, app.Value.AdminUserType, ct);

        var existing = new List<(long Id, long Code, string Mail, int Active, int Unit, int Group)>();
        foreach (var part in rows.Chunk(900))   // SQL Server allows 2100 parameters in one statement
        {
            var p = new DbParams();
            var codeIn = p.AddList("Code", part.Select(r => r.EmployeeNumber ?? 0).Where(c => c > 0).DefaultIfEmpty(-1).Distinct());
            var mailIn = p.AddList("Mail", part.Select(r => r.Email).Where(m => m.Length > 0).DefaultIfEmpty("~").Distinct(StringComparer.OrdinalIgnoreCase));
            existing.AddRange(await db.QueryAsync(
                $"SELECT NUM_USER_ID, NUM_USER_CODE, NUM_USER_MAIL, NUM_USER_ACTIVE, ISNULL(TRY_CONVERT(int, NUM_USER_OU), 0) O, ISNULL(TRY_CONVERT(int, NUM_USER_PRG), 0) P FROM NFA_USER_MASTER WHERE TRY_CONVERT(bigint, NUM_USER_CODE) IN ({codeIn}) OR NUM_USER_MAIL IN ({mailIn})",
                r => (Id: r.Long("NUM_USER_ID"), Code: r.Long("NUM_USER_CODE"), Mail: r.Str("NUM_USER_MAIL"), Active: r.Int("NUM_USER_ACTIVE"), Unit: r.Int("O"), Group: r.Int("P")), p, ct: ct));
        }
        var byMail = existing.Where(x => x.Mail.Length > 0).GroupBy(x => x.Mail, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var byNumber = existing.GroupBy(x => x.Code).ToDictionary(g => g.Key, g => g.First());

        return rows
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r =>
            {
                // e-mail first: employee codes with letters can have the number of another employee
                var hit = r.Email.Length > 0 ? byMail.GetValueOrDefault(r.Email) : default;
                if (hit.Id == 0 && r.EmployeeNumber is > 0 and var number) hit = byNumber.GetValueOrDefault(number);
                var mail = r.Email.Trim();
                var login = !string.IsNullOrWhiteSpace(r.Login) ? r.Login!.Trim() : mail.Contains('@') ? mail[..mail.IndexOf('@')] : string.Empty;
                var m = map.Match(r, hit.Unit, hit.Group);
                int Or(int code, int fallback) => code > 0 || hit.Id > 0 ? code : fallback;   // the defaults are for new users; an existing user keeps the present value
                var notMatched = m.Missing.Select(x => $"{x.Field} '{x.Value}': {x.Problem}").ToList();
                if (string.IsNullOrWhiteSpace(r.Department)) notMatched.Add("Department: empty in HR4U");
                return new Hr4uEmployeeDto(
                    r.EmployeeCode, r.EmployeeNumber ?? 0, r.Name.Trim().ToUpperInvariant(), mail, login,
                    r.Business, r.OperatingUnit, r.Department, r.Designation,
                    Or(m.Business, o.DefaultBusiness), Or(m.Unit, o.DefaultOperatingUnit), Or(m.PrGroup, o.DefaultPrGroup), Or(m.Designation, o.DefaultDesignation), userType,
                    hit.Id > 0 ? hit.Id : null, hit.Id > 0 ? (hit.Active == 1 ? "Active" : "Inactive") : null, r.SourceUpdatedOn, r.Line, m.Line,
                    notMatched.Count == 0 ? null : notMatched);
            })
            .ToList();
    }

    private async Task<List<EmployeeMasterRecord>> FromHr4uAsync(Func<Task<List<EmployeeMasterRecord>>> call)
    {
        try { return await call(); }
        catch (Exception ex) when (ex is not OperationCanceledException and not AppException)
        {
            logger.LogError(ex, "HR4U (MySQL) not reachable");
            throw new BusinessRuleException("HR4U is not reachable right now. Please try again later.");
        }
    }

    private void EnsureEnabled()
    {
        if (!options.Value.Enabled) throw new BadRequestException("HR4U import is disabled (EmployeeMaster:Enabled = false).");
    }

    private List<EmployeeMasterRecord> Eligible(IEnumerable<EmployeeMasterRecord> rows)
    {
        var all = rows.ToList();
        EmployeeEligibility.WarnWhenStatusUnknown(all, options.Value, logger);
        return all.Where(r => EmployeeEligibility.IsEligible(r, options.Value, DateTime.Today)).ToList();
    }
}
