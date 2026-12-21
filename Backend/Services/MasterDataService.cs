using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// Master Maintenance (Module 1.1 / 4.1): designations can be enabled / disabled, lines are maintained per operating unit.
/// Disabling never changes existing user or routing assignments; inactive values are only refused for new assignments.
/// </summary>
public sealed class MasterDataService(IDbExecutor db, ILogger<MasterDataService> logger) : IMasterDataService
{
    public async Task<IReadOnlyList<DesignationDto>> DesignationsAsync(CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT D.ND_CODE, D.ND_DESC, ISNULL(D.ND_ACTIVE, 1) ND_ACTIVE, (SELECT COUNT(1) FROM NFA_USER_MASTER U WHERE U.NUM_DESIGNATION = D.ND_CODE) USERS " +
            "FROM NFA_DESIGNATION D ORDER BY D.ND_DESC",
            r => new DesignationDto(r.Int("ND_CODE"), r.Str("ND_DESC"), r.Int("ND_ACTIVE"), r.Int("USERS")), ct: ct);

    public async Task SetDesignationActiveAsync(CurrentUser by, int code, int active, CancellationToken ct)
    {
        if (active is not (1 or 2)) throw new BadRequestException("Active must be 1 (Active) or 2 (Inactive).");
        var n = await db.ExecuteAsync("UPDATE NFA_DESIGNATION SET ND_ACTIVE = @A WHERE ND_CODE = @C", new { A = active, C = code }, ct: ct);
        if (n == 0) throw new NotFoundException("Designation not found.");
        logger.LogInformation("Designation {Code} set to {Active} by {By}", code, active, by.UserId);
    }

    public async Task<IReadOnlyList<LineDto>> LinesAsync(int? ouId, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT L.NLM_CODE, L.NLM_OU, ISNULL(O.NOU_OU_DESC, '') NOU_OU_DESC, L.NLM_DESC, L.NLM_ACTIVE, " +
            "(SELECT COUNT(1) FROM NFA_USER_LINES X WHERE X.NUL_LINE_CODE = L.NLM_CODE) USERS, " +
            "(SELECT COUNT(DISTINCT R.NR_CODE) FROM NFA_ROUTING R WHERE R.NR_LINE = L.NLM_CODE AND R.NR_ACTIVE = 1) ROUTINGS, " +
            "L.CR_DATE, ISNULL(L.CR_USER, '') CR_USER, L.CH_DATE, ISNULL(L.CH_USER, '') CH_USER " +
            "FROM NFA_LINE_MASTER L LEFT JOIN NFA_OPERATING_UNITS O ON O.NOU_CODE = L.NLM_OU " +
            "WHERE (@Ou IS NULL OR L.NLM_OU = @Ou) ORDER BY O.NOU_OU_DESC, L.NLM_DESC",
            r => new LineDto(r.Int("NLM_CODE"), r.Int("NLM_OU"), r.Str("NOU_OU_DESC"), r.Str("NLM_DESC"), r.Int("NLM_ACTIVE"), r.Int("USERS"), r.Int("ROUTINGS"),
                r.Date("CR_DATE"), r.Str("CR_USER"), r.Date("CH_DATE"), r.Str("CH_USER")),
            new DbParams().Add("Ou", ouId, System.Data.DbType.Int32), ct: ct);

    public async Task<LineDto> CreateLineAsync(CurrentUser by, LineRequest r, CancellationToken ct)
    {
        var desc = await ValidateLineAsync(r, null, ct);
        var code = Convert.ToInt32(await db.ExecuteScalarAsync(
            "INSERT INTO NFA_LINE_MASTER (NLM_OU, NLM_DESC, NLM_ACTIVE, CR_DATE, CR_USER) OUTPUT inserted.NLM_CODE VALUES (@Ou, @D, @A, GETDATE(), @By)",
            new { Ou = r.OuId, D = desc, A = r.Active, By = by.UserName }, ct: ct));
        logger.LogInformation("Line {Code} ({Desc}, OU {Ou}) created by {By}", code, desc, r.OuId, by.UserId);
        return (await LinesAsync(r.OuId, ct)).First(l => l.Code == code);
    }

    public async Task<LineDto> UpdateLineAsync(CurrentUser by, int code, LineRequest r, CancellationToken ct)
    {
        var current = (await LinesAsync(null, ct)).FirstOrDefault(l => l.Code == code) ?? throw new NotFoundException("Line not found.");
        // A line that is in use keeps its OU, otherwise user / routing assignments would no longer match the OU.
        if (current.OuId != r.OuId && (current.Users > 0 || current.Routings > 0))
            throw new BusinessRuleException("The line is assigned to users or release strategies and cannot be moved to another operating unit.");
        var desc = await ValidateLineAsync(r, code, ct);
        await db.ExecuteAsync(
            "UPDATE NFA_LINE_MASTER SET NLM_OU = @Ou, NLM_DESC = @D, NLM_ACTIVE = @A, CH_DATE = GETDATE(), CH_USER = @By WHERE NLM_CODE = @C",
            new { Ou = r.OuId, D = desc, A = r.Active, By = by.UserName, C = code }, ct: ct);
        logger.LogInformation("Line {Code} updated by {By}", code, by.UserId);
        return (await LinesAsync(r.OuId, ct)).First(l => l.Code == code);
    }

    private async Task<string> ValidateLineAsync(LineRequest r, int? code, CancellationToken ct)
    {
        var desc = (r.Description ?? string.Empty).Trim();
        if (desc.Length == 0) throw new BadRequestException("Please enter the line name.");
        if (r.Active is not (1 or 2)) throw new BadRequestException("Active must be 1 (Active) or 2 (Inactive).");
        var ou = Convert.ToInt32(await db.ExecuteScalarAsync("SELECT COUNT(1) FROM NFA_OPERATING_UNITS WHERE NOU_CODE = @Ou", new { Ou = r.OuId }, ct: ct) ?? 0);
        if (ou == 0) throw new BadRequestException("Operating unit not found.");
        var dup = Convert.ToInt32(await db.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM NFA_LINE_MASTER WHERE NLM_OU = @Ou AND NLM_DESC = @D AND (@C IS NULL OR NLM_CODE <> @C)",
            new DbParams().Add("Ou", r.OuId).Add("D", desc).Add("C", code, System.Data.DbType.Int32), ct: ct) ?? 0);
        if (dup > 0) throw new ConflictException($"Line '{desc}' already exists for this operating unit.");
        return desc;
    }

    /// <summary>Dropdown values with their status; the UI offers inactive values only when they are already assigned.</summary>
    public async Task<IReadOnlyList<MasterOptionDto>> DesignationOptionsAsync(CancellationToken ct) =>
        await db.QueryAsync("SELECT ND_CODE, ND_DESC, ISNULL(ND_ACTIVE, 1) ND_ACTIVE FROM NFA_DESIGNATION ORDER BY ND_DESC",
            r => new MasterOptionDto(r.Int("ND_CODE"), r.Str("ND_DESC"), r.Int("ND_ACTIVE")), ct: ct);

    public async Task<IReadOnlyList<MasterOptionDto>> LineOptionsAsync(int? ouId, CancellationToken ct) =>
        await db.QueryAsync("SELECT NLM_CODE, NLM_DESC, NLM_ACTIVE, NLM_OU FROM NFA_LINE_MASTER WHERE (@Ou IS NULL OR NLM_OU = @Ou) ORDER BY NLM_DESC",
            r => new MasterOptionDto(r.Int("NLM_CODE"), r.Str("NLM_DESC"), r.Int("NLM_ACTIVE"), r.Int("NLM_OU")),
            new DbParams().Add("Ou", ouId, System.Data.DbType.Int32), ct: ct);
}
