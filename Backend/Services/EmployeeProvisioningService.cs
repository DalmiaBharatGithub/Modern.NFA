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
/// HR4U business / unit / department / designation text is matched to the NFA masters by description; unmatched values use the
/// EmployeeMaster defaults (0 = not set).
/// </summary>
public sealed class EmployeeProvisioningService(
    IDbExecutor db, IEmployeeMasterSource source, IEmployeeMirrorStore mirror, IUserAdminService users,
    IOptions<EmployeeMasterOptions> options, ILogger<EmployeeProvisioningService> logger) : IEmployeeProvisioningService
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
            logger.LogError(ex, "HR4U search: MySQL not reachable – searching the MSSQL copy for '{Text}'", t);
            rows = await mirror.SearchAsync(t, MaxResults, ct);
            fromLocal = true;
        }
        return (await PrepareAsync(rows, ct), fromLocal);
    }

    public async Task<EmployeeSyncResult> DownloadAsync(IReadOnlyCollection<string> employeeCodes, CancellationToken ct)
    {
        EnsureEnabled();
        var codes = employeeCodes.Select(c => c?.Trim() ?? string.Empty).Where(c => c.Length > 0)
                                 .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (codes.Count == 0) throw new BadRequestException("No employees to download.");
        if (codes.Count > MaxDownload) throw new BadRequestException($"At most {MaxDownload} employees can be downloaded at a time.");

        var sw = Stopwatch.StartNew();
        var rows = await FromHr4uAsync(() => source.GetByCodesAsync(codes, ct));
        var (inserted, updated) = await mirror.UpsertAsync(rows, ct);
        logger.LogInformation("HR4U download: {Count} requested, {Pulled} found, {Inserted} inserted, {Updated} updated", codes.Count, rows.Count, inserted, updated);
        return new EmployeeSyncResult(rows.Count, inserted, updated, sw.Elapsed);
    }

    public async Task<Hr4uImportResultDto> ImportAsync(CurrentUser by, string employeeCode, CancellationToken ct)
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
        if (fromMySql) await mirror.UpsertAsync([rec], ct);

        var emp = (await PrepareAsync([rec], ct))[0];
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
        if (emp.BusinessId <= 0) missing.Add($"Business{Hint(emp.Business)}");
        if (emp.OuId <= 0) missing.Add($"Operating unit{Hint(emp.OperatingUnit)}");
        if (emp.PrgId <= 0) missing.Add($"Department{Hint(emp.Department)}");
        if (emp.DesignationId <= 0) missing.Add($"Designation{Hint(emp.Designation)}");
        if (emp.UserType <= 0) missing.Add("User type");
        if (missing.Count > 0) return new Hr4uImportResultDto("NeedsInput", null, emp, missing);

        var id = await InsertUserAsync(by, emp, ct);
        logger.LogInformation("HR4U import: user {Id} created from employee {Code} by {By}", id, emp.EmployeeCode, by.UserId);
        return new Hr4uImportResultDto("Created", await users.GetAsync(id, ct), emp, []);
    }

    public async Task<Hr4uExportDto> ExportAsync(IReadOnlyCollection<string>? employeeCodes, CancellationToken ct)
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
        return new Hr4uExportDto(columns, data, fromLocal, rows.Count - unique.Count);
    }

    private static string Hint(string? hr4uText) => string.IsNullOrWhiteSpace(hr4uText) ? string.Empty : $" ('{hr4uText}' not found in NFA)";

    private async Task<long> InsertUserAsync(CurrentUser by, Hr4uEmployeeDto e, CancellationToken ct) =>
        await db.InTransactionAsync(async s =>
        {
            var dup = Convert.ToInt32(await s.ExecuteScalarAsync(
                "SELECT COUNT(1) FROM NFA_USER_MASTER WITH (UPDLOCK, HOLDLOCK) WHERE NUM_USER_WITHOUT_DOMAIN = @Login OR NUM_USER_MAIL = @Mail OR NUM_USER_CODE = @Code",
                new { Login = e.UserName, Mail = e.Email, Code = e.UserCode }, ct: ct) ?? 0);
            if (dup > 0) throw new ConflictException($"A user with user name '{e.UserName}', this e-mail or employee code already exists in NFA.");

            return Convert.ToInt64(await s.ExecuteScalarAsync(
                "INSERT INTO NFA_USER_MASTER (NUM_USER_CODE, NUM_USER_WITHOUT_DOMAIN, NUM_USER_NAME, NUM_USER_MAIL, NUM_USER_BUSINESS, NUM_USER_OU, NUM_USER_PRG, " +
                "NUM_USER_TYPE, NUM_USER_ACTIVE, NUM_SME_INITIATOR, NUM_SME_FLAG, CR_DATE, CR_USER, NUM_UNIT_UNIVERSAL_APVR, NUM_UNIVERSAL_APVR, NUM_DESIGNATION) " +
                "OUTPUT inserted.NUM_USER_ID VALUES (@Code, @Login, @Name, @Mail, @Bus, @Ou, @Prg, @Type, 1, 2, 2, GETDATE(), @By, 2, 2, @Desg)",
                new DbParams().Add("Code", e.UserCode).Add("Login", e.UserName).Add("Name", e.Name).Add("Mail", e.Email)
                    .Add("Bus", e.BusinessId).Add("Ou", e.OuId).Add("Prg", e.PrgId).Add("Type", e.UserType)
                    .Add("By", by.UserName.ToUpperInvariant()).Add("Desg", e.DesignationId), ct: ct));
        }, ct: ct);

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
    }

    /// <summary>HR4U rows → DTOs with matched NFA codes and the NFA user each one already matches (employee code or e-mail).</summary>
    private async Task<IReadOnlyList<Hr4uEmployeeDto>> PrepareAsync(List<EmployeeMasterRecord> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var o = options.Value;
        var business = await LookupAsync("SELECT NB_CODE C, NB_DESC D FROM NFA_BUSINESS", ct);
        var ous = await LookupAsync("SELECT NOU_CODE C, NOU_OU_DESC D FROM NFA_OPERATING_UNITS", ct);
        var depts = await LookupAsync("SELECT NPG_CODE C, NPG_DESC D FROM NFA_PR_GROUP", ct);
        var desgs = await LookupAsync("SELECT ND_CODE C, ND_DESC D FROM NFA_DESIGNATION", ct);

        var p = new DbParams();
        var codeIn = p.AddList("Code", rows.Select(r => r.EmployeeNumber ?? 0).Where(c => c > 0).DefaultIfEmpty(-1).Distinct());
        var mailIn = p.AddList("Mail", rows.Select(r => r.Email).Where(m => m.Length > 0).DefaultIfEmpty("~").Distinct(StringComparer.OrdinalIgnoreCase));
        var existing = await db.QueryAsync(
            $"SELECT NUM_USER_ID, NUM_USER_CODE, NUM_USER_MAIL, NUM_USER_ACTIVE FROM NFA_USER_MASTER WHERE NUM_USER_CODE IN ({codeIn}) OR NUM_USER_MAIL IN ({mailIn})",
            r => (Id: r.Long("NUM_USER_ID"), Code: r.Long("NUM_USER_CODE"), Mail: r.Str("NUM_USER_MAIL"), Active: r.Int("NUM_USER_ACTIVE")), p, ct: ct);

        static int Find(Dictionary<string, int> map, string? text, int fallback) =>
            !string.IsNullOrWhiteSpace(text) && map.TryGetValue(Norm(text), out var code) ? code : fallback;

        return rows
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r =>
            {
                // employee code match first, then e-mail
                var hit = existing.FirstOrDefault(x => r.EmployeeNumber is > 0 && x.Code == r.EmployeeNumber);
                if (hit.Id == 0) hit = existing.FirstOrDefault(x => r.Email.Length > 0 && string.Equals(x.Mail, r.Email, StringComparison.OrdinalIgnoreCase));
                var mail = r.Email.Trim();
                var login = !string.IsNullOrWhiteSpace(r.Login) ? r.Login!.Trim() : mail.Contains('@') ? mail[..mail.IndexOf('@')] : string.Empty;
                return new Hr4uEmployeeDto(
                    r.EmployeeCode, r.EmployeeNumber ?? 0, r.Name.Trim().ToUpperInvariant(), mail, login,
                    r.Business, r.OperatingUnit, r.Department, r.Designation,
                    Find(business, r.Business, o.DefaultBusiness), Find(ous, r.OperatingUnit, o.DefaultOperatingUnit),
                    Find(depts, r.Department, o.DefaultPrGroup), Find(desgs, r.Designation, o.DefaultDesignation), o.DefaultUserType,
                    hit.Id > 0 ? hit.Id : null, hit.Id > 0 ? (hit.Active == 1 ? "Active" : "Inactive") : null, r.SourceUpdatedOn);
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

    /// <summary>Description (trimmed, upper case) → lowest code with that description.</summary>
    private async Task<Dictionary<string, int>> LookupAsync(string sql, CancellationToken ct) =>
        (await db.QueryAsync(sql, r => (Code: r.Int("C"), Desc: r.Str("D")), ct: ct))
        .Where(x => x.Code > 0 && x.Desc.Length > 0)
        .GroupBy(x => Norm(x.Desc))
        .ToDictionary(g => g.Key, g => g.Min(x => x.Code));

    private static string Norm(string s) => s.Trim().ToUpperInvariant();
}
