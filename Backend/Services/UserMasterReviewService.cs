using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// Requirement 7.2-7.4: compares NFA_USER_MASTER with its master tables and saves the administrator's corrections.
///   NUM_USER_BUSINESS – NFA_BUSINESS.NB_CODE          NUM_LINES       – NFA_LINE_MASTER.NLM_CODE (one line of the unit)
///   NUM_USER_OU       – NFA_OPERATING_UNITS.NOU_CODE  NUM_DESIGNATION – NFA_DESIGNATION.ND_CODE
///   NUM_USER_PRG      – COMMON_FUNCTION_GROUP.CFG_CODE = NFA_FUNCTIONS.NF_GROUP (department)
/// The HR4U text of the same field (dbo.employee_master) is shown next to each value, with the code it leads to (<see cref="Hr4uMasterMap"/>).
/// </summary>
public sealed class UserMasterReviewService(IDbExecutor db, IEmployeeMirrorStore mirror, IOptions<EmployeeMasterOptions> options, ILogger<UserMasterReviewService> logger) : IUserMasterReviewService
{
    public async Task<UserMasterReviewDto> ReviewAsync(CancellationToken ct)
    {
        var business = await CodesAsync("SELECT NB_CODE C FROM NFA_BUSINESS", ct);
        var units = await CodesAsync("SELECT NOU_CODE C FROM NFA_OPERATING_UNITS", ct);
        var designations = await CodesAsync("SELECT ND_CODE C FROM NFA_DESIGNATION", ct);
        var departments = await CodesAsync("SELECT CFG_CODE C FROM COMMON_FUNCTION_GROUP", ct);
        var lines = (await db.QueryAsync("SELECT NLM_CODE, NLM_OU FROM NFA_LINE_MASTER", r => (Code: r.Long("NLM_CODE"), Ou: r.Int("NLM_OU")), ct: ct)).ToDictionary(x => x.Code, x => x.Ou);

        var users = await db.QueryAsync(
            "SELECT NUM_USER_ID, NUM_USER_CODE, NUM_USER_NAME, NUM_USER_MAIL, NUM_USER_ACTIVE, NUM_USER_BUSINESS, NUM_USER_OU, NUM_USER_PRG, NUM_DESIGNATION, NUM_LINES " +
            "FROM NFA_USER_MASTER WHERE NUM_USER_ACTIVE = 1 ORDER BY NUM_USER_NAME",
            r => (Id: r.Long("NUM_USER_ID"), Code: r.Long("NUM_USER_CODE"), Name: r.Str("NUM_USER_NAME"), Mail: r.Str("NUM_USER_MAIL"),
                  Business: r.Str("NUM_USER_BUSINESS"), Ou: r.Str("NUM_USER_OU"), Prg: r.Str("NUM_USER_PRG"), Desg: r.Str("NUM_DESIGNATION"), Lines: r.Str("NUM_LINES")), ct: ct);

        var (employees, map) = await Hr4uAsync(ct);
        var rows = new List<UserMasterReviewRowDto>();
        foreach (var u in users)
        {
            var m = new List<UserMasterMismatchDto>();
            void Check(string field, string column, string reference, string value, IReadOnlySet<long> codes)
            {
                if (Number(value) is not { } n || !codes.Contains(n))
                    m.Add(new UserMasterMismatchDto(field, column, reference, value, true, value.Length == 0 || value == "0" ? "Not set" : "Not found in the master table"));
            }
            Check("business", "NUM_USER_BUSINESS", "NFA_BUSINESS.NB_CODE", u.Business, business);
            Check("ou", "NUM_USER_OU", "NFA_OPERATING_UNITS.NOU_CODE", u.Ou, units);
            Check("prg", "NUM_USER_PRG", "COMMON_FUNCTION_GROUP.CFG_CODE", u.Prg, departments);
            Check("designation", "NUM_DESIGNATION", "NFA_DESIGNATION.ND_CODE", u.Desg, designations);

            // A line is optional; at most one, and it must belong to the user's operating unit.
            var own = u.Lines.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var bad = own.Where(l => Number(l) is not { } n || !lines.TryGetValue(n, out var ou) || ou != Number(u.Ou)).ToList();
            if (bad.Count > 0)
                m.Add(new UserMasterMismatchDto("lines", "NUM_LINES", "NFA_LINE_MASTER.NLM_CODE", string.Join(", ", bad), true, "Not found in the master table for the user's operating unit"));
            else if (own.Length > 1)
                m.Add(new UserMasterMismatchDto("lines", "NUM_LINES", "NFA_LINE_MASTER.NLM_CODE", string.Join(", ", own), true, "Only one line is allowed for a user; please select it"));

            // The HR4U text of the same field, and texts that no master table knows.
            var e = employees.TryGetValue(u.Code, out var byCode) ? byCode : employees.Values.FirstOrDefault(x => u.Mail.Length > 0 && x.Email.Equals(u.Mail, StringComparison.OrdinalIgnoreCase));
            if (e is not null && map is not null)
            {
                var hit = map.Match(e, (int)(Number(u.Ou) ?? 0), (int)(Number(u.Prg) ?? 0));
                (string? Text, int Code) Hr4u(string field) => field switch
                {
                    "business" => (e.Business, hit.Business), "ou" => (e.OperatingUnit, hit.Unit), "prg" => (e.Department, hit.PrGroup),
                    "designation" => (e.Designation, hit.Designation), _ => (e.Line, hit.Line),
                };
                for (var i = 0; i < m.Count; i++) m[i] = m[i] with { Hr4uValue = Hr4u(m[i].Field).Text, Suggested = Hr4u(m[i].Field).Code };
                foreach (var (label, value, problem) in hit.Missing)
                {
                    var (field, column, present) = label switch
                    {
                        "Business" => ("business", "NUM_USER_BUSINESS", u.Business), "Operating unit" => ("ou", "NUM_USER_OU", u.Ou), "Department" => ("prg", "NUM_USER_PRG", u.Prg),
                        "Designation" => ("designation", "NUM_DESIGNATION", u.Desg), _ => ("lines", "NUM_LINES", u.Lines),
                    };
                    if (m.All(x => x.Field != field)) m.Add(new UserMasterMismatchDto(field, column, "HR4U", present, false, $"HR4U '{value}': {problem}", value));
                }
            }

            if (m.Count > 0) rows.Add(new UserMasterReviewRowDto(u.Id, u.Code, u.Name, u.Mail, true, (int)(Number(u.Ou) ?? 0), m));
        }
        return new UserMasterReviewDto(users.Count, rows.OrderBy(r => r.Mismatches.Any(x => x.Blocking) ? 0 : 1).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    public async Task CorrectAsync(CurrentUser by, long userId, UserMasterCorrectionRequest r, CancellationToken ct)
    {
        var set = new List<string>();
        var p = new DbParams().Add("Id", userId).Add("By", by.UserName);
        async Task Use(int? value, string column, string param, string sql, string label)
        {
            if (value is null) return;
            if (Convert.ToInt32(await db.ExecuteScalarAsync(sql, new { V = value.Value }, ct: ct) ?? 0) == 0) throw new BadRequestException($"Please select a valid {label}.");
            set.Add($"{column} = @{param}");
            p.Add(param, value.Value);
        }
        await Use(r.BusinessId, "NUM_USER_BUSINESS", "Bus", "SELECT COUNT(1) FROM NFA_BUSINESS WHERE NB_CODE = @V", "business");
        await Use(r.OuId, "NUM_USER_OU", "Ou", "SELECT COUNT(1) FROM NFA_OPERATING_UNITS WHERE NOU_CODE = @V", "operating unit");
        await Use(r.PrgId, "NUM_USER_PRG", "Prg", "SELECT COUNT(1) FROM COMMON_FUNCTION_GROUP WHERE CFG_CODE = @V", "department");
        await Use(r.Designation, "NUM_DESIGNATION", "Desg", "SELECT COUNT(1) FROM NFA_DESIGNATION WHERE ND_CODE = @V", "designation");
        if (set.Count == 0 && r.LineIds is null) throw new BadRequestException("Nothing to update.");

        await db.InTransactionAsync(async s =>
        {
            set.Add("CH_USER = @By");
            set.Add("CH_DATE = GETDATE()");
            if (await s.ExecuteAsync($"UPDATE NFA_USER_MASTER SET {string.Join(", ", set)} WHERE NUM_USER_ID = @Id", p, ct: ct) == 0) throw new NotFoundException("User not found.");
            if (r.LineIds is not null)
            {
                var ids = r.LineIds.Where(i => i > 0).Distinct().ToList();
                if (ids.Count > 1) throw new BadRequestException(UserAdminService.OneLine);
                if (ids.Count > 0)
                {
                    var lp = new DbParams().Add("Id", userId);
                    var inList = lp.AddList("L", ids);
                    var ok = Convert.ToInt32(await s.ExecuteScalarAsync(
                        $"SELECT COUNT(1) FROM NFA_LINE_MASTER L JOIN NFA_USER_MASTER U ON TRY_CONVERT(int, U.NUM_USER_OU) = L.NLM_OU WHERE U.NUM_USER_ID = @Id AND L.NLM_CODE IN ({inList})", lp, ct: ct) ?? 0);
                    if (ok != ids.Count) throw new BadRequestException("The selected lines do not belong to the user's operating unit.");
                }
                await UserAdminService.SaveLinesAsync(s, by, userId, ids, ct);
            }
            await UserAdminService.EnsureHomeUnitAsync(s, by, userId, ct);
            return true;
        }, ct: ct);
        logger.LogInformation("Master values of user {Id} corrected by {By}", userId, by.UserId);
    }

    /// <summary>Employees of dbo.employee_master by number. The review also works without that table.</summary>
    private async Task<(Dictionary<long, EmployeeMasterRecord> Employees, Hr4uMasterMap? Map)> Hr4uAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled) return ([], null);
        try
        {
            var all = await mirror.GetAllAsync(ct);
            return (all.Where(e => e.EmployeeNumber > 0).GroupBy(e => e.EmployeeNumber!.Value).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.SourceUpdatedOn ?? DateTime.MinValue).First()),
                await Hr4uMasterMap.LoadAsync(db, ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Review user master: {Table} could not be read, the HR4U values are not shown", options.Value.MirrorTable);
            return ([], null);
        }
    }

    private async Task<IReadOnlySet<long>> CodesAsync(string sql, CancellationToken ct) => (await db.QueryAsync(sql, r => r.Long("C"), ct: ct)).ToHashSet();

    private static long? Number(string value) => long.TryParse(value.Trim(), out var n) && n > 0 ? n : null;
}
