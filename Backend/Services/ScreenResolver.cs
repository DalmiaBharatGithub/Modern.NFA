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

    /// <summary>NFA type (NFA_DOCTYP_MST code: 1 CAPEX, 2 OPEX, …) of a document type.</summary>
    public async Task<int?> NfaTypeOfDocTypeAsync(int docType, CancellationToken ct)
    {
        if (docType <= 0) return null;
        var v = await db.ExecuteScalarAsync("SELECT TOP(1) FK_NDM_CODE FROM NFA_DOCUMENT_TYPE WHERE NDT_CODE = @D", new { D = docType }, ct: ct);
        return v is null or DBNull ? null : Convert.ToInt32(v);
    }

    /// <summary>NFA type of a saved document (its document type).</summary>
    public async Task<int?> NfaTypeOfDocumentAsync(string documentNo, CancellationToken ct)
    {
        var v = await db.ExecuteScalarAsync(
            "SELECT TOP(1) T.FK_NDM_CODE FROM NFA_DOCUMENT_MASTER M JOIN NFA_DOCUMENT_TYPE T ON T.NDT_CODE = M.NDM_DOCUMENT_TYPE WHERE M.NDM_DOCUMENT_NO = @No",
            new { No = documentNo }, ct: ct);
        return v is null or DBNull ? null : Convert.ToInt32(v);
    }
}
