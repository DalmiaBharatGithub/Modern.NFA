using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Maps a legacy page id (e.g. "F1311461518131", "packingBag") to the NFA_DOCUMENT_SCREEN row that the old menu linked to
/// (NDS_URL = "page?fngc=..&amp;fndc=.."), giving the menu group (FK_NMG_CODE) and NFA type (FK_NDM_CODE) the page used.
/// </summary>
public sealed class ScreenResolver(IDbExecutor db)
{
    public sealed record Screen(string Page, int GroupCode, int NfaType, string Initials);

    public async Task<Screen> ResolveAsync(string screen, int? nfaType, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(screen) || !Forms.All.Contains(screen, StringComparer.OrdinalIgnoreCase))
            throw new BadRequestException("Unknown NFA screen.");
        var p = new DbParams().Add("Url", screen + "%").Add("NfaType", nfaType);
        var row = await db.QueryFirstOrDefaultAsync(
            "SELECT TOP(1) S.FK_NMG_CODE, S.FK_NDM_CODE, ISNULL(M.NDM_INITIALS,'') NDM_INITIALS FROM NFA_DOCUMENT_SCREEN S " +
            "LEFT JOIN NFA_DOCTYP_MST M ON M.NDM_CODE = S.FK_NDM_CODE " +
            "WHERE S.NDS_ACTIVE = 1 AND LTRIM(S.NDS_URL) LIKE @Url AND (@NfaType IS NULL OR S.FK_NDM_CODE = @NfaType) ORDER BY S.NDS_CODE",
            r => new Screen(screen, r.Int("FK_NMG_CODE"), r.Int("FK_NDM_CODE"), r.Str("NDM_INITIALS")), p, ct: ct);
        return row ?? throw new NotFoundException("The NFA screen is not configured in NFA_DOCUMENT_SCREEN. Please contact the administrator.");
    }

    /// <summary>
    /// Screen a document belongs to, as a SQL expression: 'custom' | 'capex' | 'opex' | URL of the commercial page. One rule for the
    /// document lists, the notifications and the dashboard: a custom type of CAPEX/OPEX is a Custom NFA and never a General NFA.
    /// </summary>
    public static string ScreenOfDocumentSql(string documentNo) =>
        "(SELECT TOP(1) CASE WHEN SM.FK_NDM_CODE IN (1,2) AND ISNULL(SM.NDT_CUSTOM_NFA,0) > 0 THEN 'custom' WHEN SM.FK_NDM_CODE = 1 THEN 'capex' WHEN SM.FK_NDM_CODE = 2 THEN 'opex' " +
        "ELSE (SELECT TOP(1) LTRIM(SC.NDS_URL) FROM NFA_DOCUMENT_SCREEN SC WHERE SC.FK_NDM_CODE = SM.FK_NDM_CODE AND SC.NDS_ACTIVE = 1 ORDER BY SC.NDS_CODE) END " +
        $"FROM NFA_DOCUMENT_MASTER SD JOIN NFA_DOCUMENT_TYPE SM ON SM.NDT_CODE = SD.NDM_DOCUMENT_TYPE WHERE SD.NDM_DOCUMENT_NO = {documentNo})";

    /// <summary>"packingBag.aspx?fngc=2" → "packingBag"; custom, capex and opex stay as they are.</summary>
    public static string ScreenKey(string? value)
    {
        var v = (value ?? string.Empty).Split('?')[0].Trim().TrimStart('/');
        return v.EndsWith(".aspx", StringComparison.OrdinalIgnoreCase) ? v[..^5] : v;
    }

    /// <summary>NFA type (NFA_DOCTYP_MST code: 1 CAPEX, 2 OPEX, …) of a document type.</summary>
    public async Task<int?> NfaTypeOfDocTypeAsync(int docType, CancellationToken ct)
    {
        if (docType <= 0) return null;
        var v = await db.ExecuteScalarAsync("SELECT TOP(1) FK_NDM_CODE FROM NFA_DOCUMENT_TYPE WHERE NDT_CODE = @D", new { D = docType }, ct: ct);
        return v is null or DBNull ? null : Convert.ToInt32(v);
    }

    /// <summary>Custom NFA types (NDT_CUSTOM_NFA &gt; 0) are opened by their own permission (Rule 8).</summary>
    public async Task<bool> IsCustomDocTypeAsync(int docType, CancellationToken ct) =>
        Convert.ToInt32(await db.ExecuteScalarAsync("SELECT COUNT(1) FROM NFA_DOCUMENT_TYPE WHERE NDT_CUSTOM_NFA > 0 AND NDT_CODE = @D", new { D = docType }, ct: ct) ?? 0) > 0;

    public async Task<bool> IsCustomDocumentAsync(string documentNo, CancellationToken ct) =>
        Convert.ToInt32(await db.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM NFA_DOCUMENT_MASTER M JOIN NFA_DOCUMENT_TYPE T ON T.NDT_CODE = M.NDM_DOCUMENT_TYPE WHERE T.NDT_CUSTOM_NFA > 0 AND M.NDM_DOCUMENT_NO = @No",
            new { No = documentNo }, ct: ct) ?? 0) > 0;

    /// <summary>NFA type of a saved document (its document type).</summary>
    public async Task<int?> NfaTypeOfDocumentAsync(string documentNo, CancellationToken ct)
    {
        var v = await db.ExecuteScalarAsync(
            "SELECT TOP(1) T.FK_NDM_CODE FROM NFA_DOCUMENT_MASTER M JOIN NFA_DOCUMENT_TYPE T ON T.NDT_CODE = M.NDM_DOCUMENT_TYPE WHERE M.NDM_DOCUMENT_NO = @No",
            new { No = documentNo }, ct: ct);
        return v is null or DBNull ? null : Convert.ToInt32(v);
    }
}
