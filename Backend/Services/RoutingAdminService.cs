using System.Data;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>routing.aspx + js_Routing.js – NFA_ROUTING release strategy maintenance and restructure (swap / add / remove approver).</summary>
public sealed class RoutingAdminService(IDbExecutor db, IReleaseStrategyService rules, ILogger<RoutingAdminService> logger) : IRoutingAdminService
{
    private const string Success = "All routing successfully restructured";

    /// <summary>Search by combination (line included when line-specific routing is on) – see <see cref="ReleaseStrategyService"/>.</summary>
    public Task<RoutingDto?> SearchAsync(RoutingKey k, CancellationToken ct) => rules.SearchAsync(k, ct);

    /// <summary>Create with the shared validation (masters, line of the OU, eligible and unique approvers, no duplicate combination).</summary>
    public async Task<RoutingCreatedDto> CreateAsync(CurrentUser by, RoutingCreateRequest r, CancellationToken ct) =>
        new(await rules.CreateAsync(by, r, r.Levels, null, ct));

    public async Task DeleteAsync(CurrentUser by, long routingId, CancellationToken ct)
    {
        var n = await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync("EXEC sys.sp_set_session_context @key = N'nfa_user', @value = @U", new { U = by.UserName }, ct: ct);
            return await s.ExecuteAsync("UPDATE NFA_ROUTING SET NR_ACTIVE = 2, NR_MD_DATE = GETDATE(), NR_MD_LOGIN = @By WHERE NR_CODE = @Id AND NR_ACTIVE = 1",
                new { By = by.UserName, Id = routingId }, ct: ct);
        }, ct: ct);
        if (n == 0) throw new NotFoundException("Release strategy not found.");
        logger.LogInformation("Routing {Code} deactivated by {By}", routingId, by.UserId);
    }

    /// <summary>Module 4.2: OU approvers and unit approvers of the OU plus all universal approvers (no duplicates).</summary>
    public async Task<IReadOnlyList<OptionDto>> ApproverCandidatesAsync(int businessId, int ouId, int prgId, int docType, CancellationToken ct) =>
        (await rules.ApproversAsync(ouId, ct)).Select(a => new OptionDto(a.Value, a.Label)).ToList();

    private const int ActSwap = 1, ActAddAfter = 2, ActAddBefore = 3, ActRemove = 4;

    /// <summary>Anchor = approver whose routing levels / documents are listed; NewApprover = approver that takes over or is added (0 for remove).</summary>
    private readonly record struct Actors(long Anchor, long NewApprover);

    public async Task<RestructurePreviewDto> PreviewRestructureAsync(RestructureRequest r, CancellationToken ct)
    {
        var a = await ResolveActorsAsync(r, ct);

        // SQL-1: routing levels held by the approver.
        var routings = await db.QueryAsync(
            "SELECT DISTINCT A.NR_CODE, A.NR_LEVEL, A.NR_BUSINESS, ISNULL(U.NB_DESC, '') NB_DESC, B.NOU_OU_DESC, C.NPG_CODE, C.NPG_DESC2, D.NDT_DESC, A.NR_BUDGET_FLAG, A.NR_AMOUNT " +
            "FROM NFA_ROUTING A INNER JOIN NFA_OPERATING_UNITS B ON A.NR_OU = B.NOU_CODE INNER JOIN NFA_PR_GROUP C ON A.NR_PRG = C.NPG_CODE " +
            "INNER JOIN NFA_DOCUMENT_TYPE D ON A.NR_DOC_TYPE = D.NDT_CODE LEFT OUTER JOIN NFA_BUSINESS U ON A.NR_BUSINESS = U.NB_CODE " +
            "WHERE A.NR_ACTIVE = 1 AND A.NR_APPROVER_ID = @Apv " +
            "ORDER BY A.NR_BUSINESS, B.NOU_OU_DESC, C.NPG_CODE, C.NPG_DESC2, D.NDT_DESC, A.NR_BUDGET_FLAG, A.NR_LEVEL",
            rd => new RestructureRoutingRowDto(rd.Long("NR_CODE"), rd.Int("NR_LEVEL"), rd.Int("NR_BUSINESS"), rd.Str("NB_DESC"), rd.Str("NOU_OU_DESC"),
                rd.Int("NPG_CODE"), rd.Str("NPG_DESC2"), rd.Str("NDT_DESC"), rd.Int("NR_BUDGET_FLAG"), rd.Int("NR_BUDGET_FLAG") == 1 ? "Budgeted" : "Unbudgeted", rd.Dec("NR_AMOUNT")),
            new { Apv = a.Anchor }, ct: ct);

        // SQL-2: documents with the approver (not yet reached / pending, depending on the activity).
        var documents = await db.QueryAsync(
            "SELECT F.NFA_ID, F.NFA_DOCUMENT_NO, F.NFA_RECEIVE_DATE, F.NFA_ACTION_FLAG FROM NFA_FOR_APPROVAL F " +
            "WHERE F.NFA_APPROVER_ID = @Apv AND F.NFA_APPROVER_LEVEL > 0 AND " + DocumentCondition(r.Activity) + " ORDER BY F.NFA_ID",
            rd => new RestructureDocumentRowDto(rd.Long("NFA_ID"), rd.Str("NFA_DOCUMENT_NO"), rd.Date("NFA_RECEIVE_DATE"),
                rd.StrOrNull("NFA_ACTION_FLAG") is not null && rd.Int("NFA_ACTION_FLAG") == 1 ? "DOCUMENT PENDING WITH THE APPROVER" : "DOCUMENT NOT YET REACHED TO APPROVER"),
            new { Apv = a.Anchor }, ct: ct);

        var name = Convert.ToString(await db.ExecuteScalarAsync("SELECT TOP(1) NUM_USER_NAME FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Id", new { Id = a.Anchor }, ct: ct))?.Trim() ?? string.Empty;
        return new RestructurePreviewDto(a.Anchor, name, routings, documents);
    }

    public async Task<string> ApplyRestructureAsync(CurrentUser by, RestructureApplyRequest r, CancellationToken ct)
    {
        var a = await ResolveActorsAsync(r, ct);
        var routes = r.Routings.DistinctBy(x => (x.RoutingId, x.Level)).ToList();
        // Remove is allowed only when nothing is pending with the approver, so there are never documents to change.
        var docs = r.Activity == ActRemove ? [] : r.Documents.DistinctBy(x => x.NfaId).ToList();
        if (routes.Any(x => x.RoutingId <= 0 || x.Level <= 0) || docs.Any(x => x.NfaId <= 0 || string.IsNullOrWhiteSpace(x.DocumentNo)))
            throw new BadRequestException("The selected rows are not valid. Please search again and try again.");
        if (r.Activity == ActRemove ? routes.Count == 0 : routes.Count == 0 && docs.Count == 0)
            throw new BadRequestException(r.Activity == ActRemove ? "Please select at least one routing row and try again." : "Please select at least one routing or document row and try again.");

        await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync("EXEC sys.sp_set_session_context @key = N'nfa_user', @value = @U", new { U = by.UserName }, ct: ct);
            if (r.Activity == ActRemove)
            {
                var pending = Convert.ToInt32(await s.ExecuteScalarAsync(
                    "SELECT COUNT(1) FROM NFA_FOR_APPROVAL F WHERE F.NFA_APPROVER_ID = @Apv AND F.NFA_APPROVER_LEVEL > 0 AND " + DocumentCondition(ActRemove),
                    new { Apv = a.Anchor }, ct: ct) ?? 0);
                if (pending > 0) throw new BusinessRuleException($"The approver still has {pending} document(s) pending. The approver can be removed only when no document is pending with them.");
            }

            foreach (var x in routes)
            {
                switch (r.Activity)
                {
                    case ActSwap: await SwapRoutingLevelAsync(s, by, a, x, ct); break;
                    case ActRemove: await RemoveRoutingLevelAsync(s, by, a, x, ct); break;
                    default: await AddRoutingLevelAsync(s, by, a, x, after: r.Activity == ActAddAfter, ct); break;
                }
            }

            var copySql = r.Activity is ActAddAfter or ActAddBefore && docs.Count > 0 ? await BuildApprovalCopySqlAsync(s, ct) : string.Empty;
            foreach (var d in docs)
            {
                if (r.Activity == ActSwap) await SwapDocumentAsync(s, a, d, ct);
                else await AddDocumentApproverAsync(s, a, d, after: r.Activity == ActAddAfter, copySql, ct);
            }
            return true;
        }, ct: ct);

        logger.LogInformation("Routing restructure activity {Activity} ({Anchor} / {New}): {Routings} routing level(s), {Docs} document(s) by {By}",
            r.Activity, a.Anchor, a.NewApprover, routes.Count, docs.Count, by.UserId);
        return $"{Success} ({routes.Count} routing level(s), {docs.Count} document(s) updated)";
    }

    private async Task<Actors> ResolveActorsAsync(RestructureRequest r, CancellationToken ct)
    {
        if (r.Activity is < ActSwap or > ActRemove) throw new BadRequestException("Please select a action and try again");
        var present = await ActiveUserByMailAsync(r.PresentEmail, ct) ?? throw new BusinessRuleException("Please check present user e-mail address and try again");
        if (r.Activity == ActRemove) return new Actors(present, 0);
        var other = await ActiveUserByMailAsync(r.OtherEmail, ct) ?? throw new BusinessRuleException("Please check new user e-mail address and try again");
        if (present == other) throw new BusinessRuleException("Both e-mail addresses are the same, please check and try again");
        // Swap: present approver is replaced by the other one. Add: present e-mail = approver to add, other e-mail = existing reference approver.
        return r.Activity == ActSwap ? new Actors(present, other) : new Actors(other, present);
    }

    /// <summary>
    /// Which NFA_FOR_APPROVAL rows of the approver take part: swap = not yet reached or pending; remove = pending only (must be none);
    /// add = not yet reached in a document that is not completed (so the new level has not been reached).
    /// </summary>
    private static string DocumentCondition(int activity) => activity switch
    {
        ActSwap => "(F.NFA_ACTION_FLAG IS NULL OR F.NFA_ACTION_FLAG = 1)",
        ActRemove => "F.NFA_ACTION_FLAG = 1",
        _ => "(F.NFA_ACTION_FLAG IS NULL OR F.NFA_ACTION_FLAG = 0) AND NOT EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL X WHERE X.NFA_DOCUMENT_NO = F.NFA_DOCUMENT_NO AND X.NFA_ACTION_FLAG = 9)",
    };

    private static async Task EnsureNotInRoutingAsync(IDbSession s, long code, long userId, CancellationToken ct)
    {
        var n = Convert.ToInt32(await s.ExecuteScalarAsync("SELECT COUNT(1) FROM NFA_ROUTING WHERE NR_CODE = @C AND NR_APPROVER_ID = @U AND NR_ACTIVE = 1", new { C = code, U = userId }, ct: ct) ?? 0);
        if (n > 0) throw new BusinessRuleException($"The new approver is already part of routing {code}. Please remove that row from the selection and try again.");
    }

    private static ConflictException Changed(long code, int level) => new($"Routing {code} level {level} has changed in the meantime. Please search again and try again.");

    private static async Task SwapRoutingLevelAsync(IDbSession s, CurrentUser by, Actors a, RestructureRoutingRef x, CancellationToken ct)
    {
        await EnsureNotInRoutingAsync(s, x.RoutingId, a.NewApprover, ct);
        var n = await s.ExecuteAsync(
            "UPDATE NFA_ROUTING SET NR_APPROVER_ID = @New, NR_MD_DATE = GETDATE(), NR_MD_LOGIN = @By WHERE NR_CODE = @C AND NR_LEVEL = @L AND NR_APPROVER_ID = @Old AND NR_ACTIVE = 1",
            new { New = a.NewApprover, By = by.UserName, C = x.RoutingId, L = x.Level, Old = a.Anchor }, ct: ct);
        if (n == 0) throw Changed(x.RoutingId, x.Level);
    }

    private static async Task RemoveRoutingLevelAsync(IDbSession s, CurrentUser by, Actors a, RestructureRoutingRef x, CancellationToken ct)
    {
        var n = await s.ExecuteAsync(
            "UPDATE NFA_ROUTING SET NR_ACTIVE = 2, NR_MD_DATE = GETDATE(), NR_MD_LOGIN = @By WHERE NR_CODE = @C AND NR_LEVEL = @L AND NR_APPROVER_ID = @A AND NR_ACTIVE = 1",
            new { By = by.UserName, C = x.RoutingId, L = x.Level, A = a.Anchor }, ct: ct);
        if (n == 0) throw Changed(x.RoutingId, x.Level);
        await s.ExecuteScalarAsync("MAINTAIN_RS_LEVEL", new DbParams().Add("NRCODE", x.RoutingId), CommandType.StoredProcedure, ct);
    }

    /// <summary>appService.addApprover (abrFlag 2 / 3): the new level is inserted next to the reference approver, later levels move down, MAINTAIN_RS_LEVEL renumbers.</summary>
    private static async Task AddRoutingLevelAsync(IDbSession s, CurrentUser by, Actors a, RestructureRoutingRef x, bool after, CancellationToken ct)
    {
        var stillThere = Convert.ToInt32(await s.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM NFA_ROUTING WHERE NR_CODE = @C AND NR_LEVEL = @L AND NR_APPROVER_ID = @A AND NR_ACTIVE = 1", new { C = x.RoutingId, L = x.Level, A = a.Anchor }, ct: ct) ?? 0);
        if (stillThere == 0) throw Changed(x.RoutingId, x.Level);
        await EnsureNotInRoutingAsync(s, x.RoutingId, a.NewApprover, ct);

        var newLevel = after ? x.Level + 1 : x.Level;
        await s.ExecuteAsync("UPDATE NFA_ROUTING SET NR_LEVEL = NR_LEVEL + 1 WHERE NR_CODE = @C AND NR_ACTIVE = 1 AND NR_LEVEL >= @L", new { C = x.RoutingId, L = newLevel }, ct: ct);
        await s.ExecuteAsync(
            "INSERT INTO NFA_ROUTING (NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, NR_BUDGET_FLAG, NR_LEVEL, NR_AMOUNT, NR_APPROVER_ID, NR_ACTIVE, NR_CR_DATE, NR_CR_LOGIN, NR_MD_DATE, NR_MD_LOGIN, NR_CODE, NR_ROUTE_TYPE) " +
            "SELECT TOP(1) NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, NR_BUDGET_FLAG, @L, NR_AMOUNT, @New, NR_ACTIVE, GETDATE(), @By, NULL, NULL, NR_CODE, 'A' " +
            "FROM NFA_ROUTING WHERE NR_CODE = @C AND NR_LEVEL = @AL AND NR_APPROVER_ID = @A AND NR_ACTIVE = 1",
            new { L = newLevel, New = a.NewApprover, By = by.UserName, C = x.RoutingId, AL = after ? x.Level : x.Level + 1, A = a.Anchor }, ct: ct);
        await s.ExecuteScalarAsync("MAINTAIN_RS_LEVEL", new DbParams().Add("NRCODE", x.RoutingId), CommandType.StoredProcedure, ct);
    }

    /// <summary>updatePendingApprovals_With_New_user: documents not yet reached or pending move to the new approver.</summary>
    private static async Task SwapDocumentAsync(IDbSession s, Actors a, RestructureDocumentRef d, CancellationToken ct)
    {
        var n = await s.ExecuteAsync(
            "UPDATE F SET NFA_APPROVER_ID = @New FROM NFA_FOR_APPROVAL F WHERE F.NFA_ID = @Id AND F.NFA_DOCUMENT_NO = @Doc AND F.NFA_APPROVER_ID = @Old AND F.NFA_APPROVER_LEVEL > 0 AND " + DocumentCondition(ActSwap),
            new { New = a.NewApprover, Id = d.NfaId, Doc = d.DocumentNo, Old = a.Anchor }, ct: ct);
        if (n == 0) throw new ConflictException($"Document {d.DocumentNo} has changed in the meantime. Please search again and try again.");
    }

    private static async Task AddDocumentApproverAsync(IDbSession s, Actors a, RestructureDocumentRef d, bool after, string copySql, CancellationToken ct)
    {
        var level = await s.QueryFirstOrDefaultAsync(
            "SELECT F.NFA_APPROVER_LEVEL FROM NFA_FOR_APPROVAL F WITH (UPDLOCK, ROWLOCK) WHERE F.NFA_ID = @Id AND F.NFA_DOCUMENT_NO = @Doc AND F.NFA_APPROVER_ID = @A AND F.NFA_APPROVER_LEVEL > 0 AND " + DocumentCondition(ActAddAfter),
            rd => rd.Int("NFA_APPROVER_LEVEL"), new { Id = d.NfaId, Doc = d.DocumentNo, A = a.Anchor }, ct: ct);
        if (level <= 0) throw new ConflictException($"Document {d.DocumentNo} has changed in the meantime (completed or already reached the approver). Please search again and try again.");

        var newLevel = after ? level + 1 : level;
        await s.ExecuteAsync("UPDATE NFA_FOR_APPROVAL SET NFA_APPROVER_LEVEL = NFA_APPROVER_LEVEL + 1 WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_LEVEL >= @L", new { Doc = d.DocumentNo, L = newLevel }, ct: ct);
        var n = await s.ExecuteAsync(copySql, new { New = a.NewApprover, Lvl = newLevel, Id = d.NfaId, Doc = d.DocumentNo }, ct: ct);
        if (n != 1) throw new BusinessRuleException($"The approver could not be added to document {d.DocumentNo}.");
    }

    /// <summary>
    /// INSERT ... SELECT that clones the reference approver's NFA_FOR_APPROVAL row for the new approver (new level, not yet reached).
    /// The column list is read from the catalog so no column of the legacy table can be missed; names come from sys.columns, never from input.
    /// </summary>
    private static async Task<string> BuildApprovalCopySqlAsync(IDbSession s, CancellationToken ct)
    {
        var cols = await s.QueryAsync(
            "SELECT name, CAST(is_identity AS int) IDENT FROM sys.columns WHERE object_id = OBJECT_ID('dbo.NFA_FOR_APPROVAL') AND is_computed = 0 AND system_type_id <> 189 ORDER BY column_id",
            rd => (Name: rd.Str("name"), Identity: rd.Int("IDENT") == 1), ct: ct);
        if (cols.Count == 0) throw new ServiceUnavailableException("The approval table could not be read. Please contact the administrator.");

        static string Q(string n) => n.All(c => char.IsLetterOrDigit(c) || c == '_') ? $"[{n}]" : throw new InvalidOperationException("Unexpected column name.");
        var insert = cols.Where(c => !c.Identity).ToList();
        var values = insert.Select(c => c.Name.ToUpperInvariant() switch
        {
            "NFA_APPROVER_ID" => "@New",
            "NFA_APPROVER_LEVEL" => "@Lvl",
            "NFA_ACTION_FLAG" or "NFA_ACTION_DATE" or "NFA_RECEIVE_DATE" => "NULL",
            "NFA_ID" => "(SELECT ISNULL(MAX(NFA_ID), 0) + 1 FROM dbo.NFA_FOR_APPROVAL WITH (UPDLOCK, HOLDLOCK))",
            _ => "src." + Q(c.Name),
        });
        return $"INSERT INTO dbo.NFA_FOR_APPROVAL ({string.Join(", ", insert.Select(c => Q(c.Name)))}) SELECT {string.Join(", ", values)} FROM dbo.NFA_FOR_APPROVAL src WHERE src.NFA_ID = @Id AND src.NFA_DOCUMENT_NO = @Doc";
    }

    private async Task<long?> ActiveUserByMailAsync(string? email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var v = await db.ExecuteScalarAsync("SELECT TOP(1) NUM_USER_ID FROM NFA_USER_MASTER WHERE NUM_USER_ACTIVE = 1 AND NUM_USER_MAIL = @Mail",
            new { Mail = email.Trim() }, ct: ct);
        return v is null ? null : Convert.ToInt64(v);
    }

}
