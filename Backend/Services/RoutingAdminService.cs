using System.Data;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>routing.aspx + js_Routing.js – NFA_ROUTING release strategy maintenance and restructure (swap / add / remove approver).</summary>
public sealed class RoutingAdminService(IDbExecutor db, IReleaseStrategyService rules, INotificationService mail, IPushNotificationService push, ILogger<RoutingAdminService> logger) : IRoutingAdminService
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

    public async Task<SwitchOptionsDto> SwitchOptionsAsync(bool administrator, IReadOnlySet<int>? units, CancellationToken ct)
    {
        async Task<List<SwitchFilterDto>> List(string sql) =>
            await db.QueryAsync(sql, r => new SwitchFilterDto(r.Int("C"), r.Str("N").Trim(), r.Int("O"), r.Int("D") > 0), ct: ct);
        bool Mine(int ou) => units is null || units.Contains(ou);
        return new SwitchOptionsDto(administrator,
            (await List("SELECT NOU_CODE C, NOU_OU_DESC N, NOU_CODE O, 0 D FROM NFA_OPERATING_UNITS ORDER BY NOU_OU_DESC")).Where(x => Mine(x.Value)).ToList(),
            await List("SELECT DEP_CODE C, DEP_NAME N, 0 O, 0 D FROM NFA_V_DEPARTMENT ORDER BY DEP_NAME"),
            (await List("SELECT L.NLM_CODE C, CONCAT(L.NLM_DESC, ' (', O.NOU_OU_DESC, ')') N, L.NLM_OU O, 0 D FROM NFA_LINE_MASTER L LEFT JOIN NFA_OPERATING_UNITS O ON O.NOU_CODE = L.NLM_OU ORDER BY O.NOU_OU_DESC, L.NLM_DESC")).Where(x => Mine(x.OuId)).ToList(),
            await List("SELECT NDT_CODE C, NDT_DESC N, 0 O, ISNULL(NDT_DOA_FLAG, 0) D FROM NFA_DOCUMENT_TYPE ORDER BY NDT_DESC"),
            Plans.Select(x => new SwitchFilterDto(x.Key, x.Value)).ToList());
    }

    /// <summary>Active approvers (OU, unit, universal), and everybody who is part of an active release strategy or holds an NFA now, also when he has left.</summary>
    public async Task<IReadOnlyList<SwitchApproverDto>> SwitchApproversAsync(IReadOnlySet<int>? units, CancellationToken ct)
    {
        var held = (await db.QueryAsync("SELECT DISTINCT TRY_CONVERT(bigint, NR_APPROVER_ID) A, TRY_CONVERT(int, NR_OU) O FROM NFA_ROUTING WHERE NR_ACTIVE = 1", r => (Id: r.Long("A"), Ou: r.Int("O")), ct: ct))
            .Where(x => units is null || units.Contains(x.Ou)).ToLookup(x => x.Id, x => x.Ou);
        var users = await db.QueryAsync(
            "SELECT U.NUM_USER_ID, U.NUM_USER_CODE, U.NUM_USER_NAME, ISNULL(U.NUM_USER_MAIL, '') MAIL, ISNULL(TRY_CONVERT(int, U.NUM_USER_OU), 0) OU, ISNULL(O.NOU_OU_DESC, '') OUN, ISNULL(U.NUM_USER_ACTIVE, 2) ACT, " +
            $"ISNULL(U.NUM_UNIVERSAL_APVR, 2) UA, ISNULL(U.NUM_UNIT_UNIVERSAL_APVR, 2) UU, CASE WHEN {ApproverType} THEN 1 ELSE 0 END APV, " +
            "CASE WHEN EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL F WHERE F.NFA_APPROVER_ID = U.NUM_USER_ID AND F.NFA_APPROVER_LEVEL > 0 AND F.NFA_ACTION_FLAG = 1) THEN 1 ELSE 0 END PEND " +
            "FROM NFA_USER_MASTER U LEFT JOIN NFA_OPERATING_UNITS O ON O.NOU_CODE = TRY_CONVERT(int, U.NUM_USER_OU)",
            r => new SwitchApproverDto(r.Long("NUM_USER_ID"), r.Str("NUM_USER_CODE"), r.Str("NUM_USER_NAME").Trim(), r.Str("MAIL").Trim(), r.Int("OU"), r.Str("OUN"),
                r.Int("UA") == 1 ? "Universal approver" : r.Int("UU") == 1 ? "Unit approver" : r.Int("APV") == 1 ? "OU approver" : string.Empty,
                r.Int("ACT") == PermissionRules.Yes, r.Int("PEND") == 1, []), ct: ct);
        bool Mine(int ou) => units is null || units.Contains(ou);
        return users.Select(u => u with { StrategyOus = held[u.Value].Distinct().ToList() })
            .Where(u => u.StrategyOus.Count > 0 || (u.Pending && Mine(u.OuId)) || (u.Active && u.Kind.Length > 0 && (u.Kind == "Universal approver" || Mine(u.OuId))))
            .OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>User U has a user type of approvers.</summary>
    private const string ApproverType = "EXISTS (SELECT 1 FROM NFA_USER_TYPE T WHERE ISNULL(T.NUT_APPROVER_FLAG, 0) > 0 AND LTRIM(RTRIM(CAST(T.NUT_CODE AS NVARCHAR(50)))) = LTRIM(RTRIM(CAST(U.NUM_USER_TYPE AS NVARCHAR(50)))))";

    /// <summary>The same rule as on the Release Strategy screen: approver of the unit of the strategy, or universal approver.</summary>
    private static async Task EnsureEligibleAsync(IDbSession s, long code, long userId, CancellationToken ct)
    {
        var bad = await s.QueryFirstOrDefaultAsync(
            "SELECT TOP(1) LTRIM(RTRIM(U.NUM_USER_NAME)) NM, ISNULL(O.NOU_OU_DESC, '') OUN FROM NFA_ROUTING R JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = @U LEFT JOIN NFA_OPERATING_UNITS O ON O.NOU_CODE = TRY_CONVERT(int, R.NR_OU) " +
            $"WHERE R.NR_CODE = @C AND R.NR_ACTIVE = 1 AND NOT (ISNULL(U.NUM_UNIVERSAL_APVR, 2) = 1 OR (TRY_CONVERT(int, U.NUM_USER_OU) = TRY_CONVERT(int, R.NR_OU) AND (ISNULL(U.NUM_UNIT_UNIVERSAL_APVR, 2) = 1 OR {ApproverType})))",
            r => new { Name = r.Str("NM"), Ou = r.Str("OUN") }, new { U = userId, C = code }, ct: ct);
        if (bad is not null) throw new BusinessRuleException($"{bad.Name} is not an approver of {bad.Ou} and not a universal approver. Please uncheck release strategy {code} and try again.");
    }

    private static readonly IReadOnlyDictionary<int, string> Plans = new Dictionary<int, string> { [1] = "Budgeted", [2] = "Non-Budgeted", [3] = "Not Applied" };

    private const int ActSwap = 1, ActAddAfter = 2, ActAddBefore = 3, ActRemove = 4;

    /// <summary>Anchor = approver whose routing levels / documents are listed; NewApprover = approver that takes over or is added (0 for remove).</summary>
    private readonly record struct Actors(long Anchor, long NewApprover);

    public async Task<RestructurePreviewDto> PreviewRestructureAsync(RestructureRequest r, CancellationToken ct)
    {
        var a = await ResolveActorsAsync(r, ct);

        // SQL-1: routing levels held by the approver.
        var routings = await db.QueryAsync(
            "SELECT DISTINCT A.NR_CODE, A.NR_LEVEL, A.NR_BUSINESS, ISNULL(U.NB_DESC, '') NB_DESC, B.NOU_OU_DESC, C.DEP_CODE, C.DEP_NAME, D.NDT_DESC, A.NR_BUDGET_FLAG, A.NR_AMOUNT, TRY_CONVERT(int, A.NR_OU) OUC, TRY_CONVERT(int, A.NR_DOC_TYPE) DTC, ISNULL(TRY_CONVERT(int, A.NR_LINE), 0) LNC, ISNULL(L.NLM_DESC, '') LND, ISNULL(D.NDT_DOA_FLAG, 0) DOA " +
            "FROM NFA_ROUTING A INNER JOIN NFA_OPERATING_UNITS B ON A.NR_OU = B.NOU_CODE INNER JOIN NFA_V_DEPARTMENT C ON A.NR_PRG = C.DEP_CODE " +
            "INNER JOIN NFA_DOCUMENT_TYPE D ON A.NR_DOC_TYPE = D.NDT_CODE LEFT OUTER JOIN NFA_BUSINESS U ON A.NR_BUSINESS = U.NB_CODE LEFT JOIN NFA_LINE_MASTER L ON TRY_CONVERT(bigint, L.NLM_CODE) = TRY_CONVERT(bigint, A.NR_LINE) " +
            "WHERE A.NR_ACTIVE = 1 AND A.NR_APPROVER_ID = @Apv " +
            "ORDER BY A.NR_BUSINESS, B.NOU_OU_DESC, C.DEP_CODE, C.DEP_NAME, D.NDT_DESC, A.NR_BUDGET_FLAG, A.NR_LEVEL",
            rd => new RestructureRoutingRowDto(rd.Long("NR_CODE"), rd.Int("NR_LEVEL"), rd.Int("NR_BUSINESS"), rd.Str("NB_DESC"), rd.Str("NOU_OU_DESC"),
                rd.Int("DEP_CODE"), rd.Str("DEP_NAME"), rd.Str("NDT_DESC"), rd.Int("NR_BUDGET_FLAG"), Plans.GetValueOrDefault(rd.Int("NR_BUDGET_FLAG"), ""), rd.Dec("NR_AMOUNT"),
                rd.Int("OUC"), rd.Int("DTC"), rd.Int("LNC"), rd.Str("LND"), rd.Int("DOA") > 0),
            new { Apv = a.Anchor }, ct: ct);

        // SQL-2: documents with the approver (not yet reached / pending, depending on the activity).
        var documents = await db.QueryAsync(
            "SELECT F.NFA_ID, F.NFA_DOCUMENT_NO, F.NFA_RECEIVE_DATE, F.NFA_ACTION_FLAG, F.NFA_APPROVER_LEVEL, ISNULL(D.NDM_OU, 0) OUC, ISNULL(O.NOU_OU_DESC, '') OUN, ISNULL(D.NDM_PR_GROUP, 0) PRC, " +
            DepartmentSql.NameOf("D.NDM_PR_GROUP") + " PRN, ISNULL(D.NDM_DOCUMENT_TYPE, 0) DTC, ISNULL(T.NDT_DESC, '') DTN, ISNULL(D.NDM_BUDGET, 0) BDC, ISNULL(L.NLM_CODE, 0) LNC, ISNULL(L.NLM_DESC, '') LND " +
            "FROM NFA_FOR_APPROVAL F LEFT JOIN NFA_DOCUMENT_MASTER D ON D.NDM_DOCUMENT_NO = F.NFA_DOCUMENT_NO LEFT JOIN NFA_OPERATING_UNITS O ON O.NOU_CODE = D.NDM_OU LEFT JOIN NFA_DOCUMENT_TYPE T ON T.NDT_CODE = D.NDM_DOCUMENT_TYPE " +
            // The line is not stored on the document, only on its release strategy.
            "LEFT JOIN NFA_LINE_MASTER L ON L.NLM_CODE = (SELECT MAX(TRY_CONVERT(int, R.NR_LINE)) FROM NFA_ROUTING R WHERE R.NR_CODE = D.NDM_RELSTR_ID AND R.NR_ACTIVE = 1) " +
            "WHERE F.NFA_APPROVER_ID = @Apv AND F.NFA_APPROVER_LEVEL > 0 AND " + DocumentCondition(r.Activity) + " ORDER BY F.NFA_ID",
            rd =>
            {
                var pending = rd.StrOrNull("NFA_ACTION_FLAG") is not null && rd.Int("NFA_ACTION_FLAG") == 1;
                return new RestructureDocumentRowDto(rd.Long("NFA_ID"), rd.Str("NFA_DOCUMENT_NO"), rd.Date("NFA_RECEIVE_DATE"),
                    pending ? "DOCUMENT PENDING WITH THE APPROVER" : "DOCUMENT NOT YET REACHED TO APPROVER", pending, rd.Int("NFA_APPROVER_LEVEL"),
                    rd.Int("OUC"), rd.Str("OUN"), rd.Int("PRC"), rd.Str("PRN"), rd.Int("DTC"), rd.Str("DTN"), rd.Int("BDC"), Plans.GetValueOrDefault(rd.Int("BDC"), ""), rd.Int("LNC"), rd.Str("LND"));
            },
            new { Apv = a.Anchor }, ct: ct);

        var name = Convert.ToString(await db.ExecuteScalarAsync("SELECT TOP(1) NUM_USER_NAME FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Id", new { Id = a.Anchor }, ct: ct))?.Trim() ?? string.Empty;
        return new RestructurePreviewDto(a.Anchor, name, routings, documents);
    }

    public async Task<string> ApplyRestructureAsync(CurrentUser by, RestructureApplyRequest r, CancellationToken ct)
    {
        var a = await ResolveActorsAsync(r, ct);
        var routes = r.Routings.DistinctBy(x => (x.RoutingId, x.Level)).ToList();
        // Remove changes the release strategy only: NFAs that exist already keep the approver.
        var docs = r.Activity == ActRemove ? [] : r.Documents.DistinctBy(x => x.NfaId).ToList();
        if (routes.Any(x => x.RoutingId <= 0 || x.Level <= 0) || docs.Any(x => x.NfaId <= 0 || string.IsNullOrWhiteSpace(x.DocumentNo)))
            throw new BadRequestException("The selected rows are not valid. Please search again and try again.");
        if (r.Activity == ActRemove ? routes.Count == 0 : routes.Count == 0 && docs.Count == 0)
            throw new BadRequestException(r.Activity == ActRemove ? "Please select at least one routing row and try again." : "Please select at least one routing or document row and try again.");

        var pendingNow = new List<string>();
        await db.InTransactionAsync(async s =>
        {
            await s.ExecuteAsync("EXEC sys.sp_set_session_context @key = N'nfa_user', @value = @U", new { U = by.UserName }, ct: ct);
            foreach (var x in routes)
            {
                if (a.NewApprover > 0) await EnsureEligibleAsync(s, x.RoutingId, a.NewApprover, ct);
                switch (r.Activity)
                {
                    case ActSwap: await SwapRoutingLevelAsync(s, by, a, x, ct); break;
                    case ActRemove: await RemoveRoutingLevelAsync(s, by, a, x, ct); break;
                    default: await AddRoutingLevelAsync(s, by, a, x, after: r.Activity == ActAddAfter, r.Amount ?? 0, ct); break;
                }
            }

            var copySql = r.Activity is ActAddAfter or ActAddBefore && docs.Count > 0 ? await BuildApprovalCopySqlAsync(s, ct) : string.Empty;
            foreach (var d in docs)
            {
                if (r.Activity == ActSwap)
                {
                    if (await NfaApproverSwitch.ApplyAsync(s, by, d.DocumentNo.Trim(), d.NfaId, a.Anchor, a.NewApprover, "Switch Approver in Release Strategy", ct)) pendingNow.Add(d.DocumentNo.Trim());
                }
                else await AddDocumentApproverAsync(s, a, d, after: r.Activity == ActAddAfter, copySql, ct);
            }
            return true;
        }, ct: ct);

        logger.LogInformation("Routing restructure activity {Activity} ({Anchor} / {New}): {Routings} routing level(s), {Docs} document(s) by {By}",
            r.Activity, a.Anchor, a.NewApprover, routes.Count, docs.Count, by.UserId);
        foreach (var doc in pendingNow) await InformAsync(by, doc, a.NewApprover, ct);
        return $"{Success} ({routes.Count} routing level(s), {docs.Count} document(s) updated)";
    }

    private async Task<Actors> ResolveActorsAsync(RestructureRequest r, CancellationToken ct)
    {
        if (r.Activity is < ActSwap or > ActRemove) throw new BadRequestException("Please select a action and try again");
        // The present approver may have left already; that is often the reason for the change.
        var present = await UserAsync(r.PresentId, r.PresentEmail, activeOnly: r.Activity is ActAddAfter or ActAddBefore, ct) ?? throw new BusinessRuleException("Please check the approver and try again");
        if (r.Activity == ActRemove) return new Actors(present, 0);
        var other = await UserAsync(r.OtherId, r.OtherEmail, activeOnly: r.Activity == ActSwap, ct) ?? throw new BusinessRuleException(r.Activity == ActSwap ? "Please check the new approver and try again" : "Please check the reference approver and try again");
        if (present == other) throw new BusinessRuleException("Both approvers are the same person, please check and try again");
        // Swap: present approver is replaced by the other one. Add: present e-mail = approver to add, other e-mail = existing reference approver.
        return r.Activity == ActSwap ? new Actors(present, other) : new Actors(other, present);
    }

    /// <summary>
    /// Which NFA_FOR_APPROVAL rows of the approver take part: swap = not yet reached or pending; remove = the same rows, only shown;
    /// add = not yet reached in a document that is not completed (so the new level has not been reached).
    /// </summary>
    private static string DocumentCondition(int activity) => activity switch
    {
        ActSwap or ActRemove => NfaApproverSwitch.Changeable,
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
    private static async Task AddRoutingLevelAsync(IDbSession s, CurrentUser by, Actors a, RestructureRoutingRef x, bool after, decimal amount, CancellationToken ct)
    {
        var stillThere = Convert.ToInt32(await s.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM NFA_ROUTING WHERE NR_CODE = @C AND NR_LEVEL = @L AND NR_APPROVER_ID = @A AND NR_ACTIVE = 1", new { C = x.RoutingId, L = x.Level, A = a.Anchor }, ct: ct) ?? 0);
        if (stillThere == 0) throw Changed(x.RoutingId, x.Level);
        await EnsureNotInRoutingAsync(s, x.RoutingId, a.NewApprover, ct);

        var newLevel = after ? x.Level + 1 : x.Level;
        await s.ExecuteAsync("UPDATE NFA_ROUTING SET NR_LEVEL = NR_LEVEL + 1 WHERE NR_CODE = @C AND NR_ACTIVE = 1 AND NR_LEVEL >= @L", new { C = x.RoutingId, L = newLevel }, ct: ct);
        await s.ExecuteAsync(
            "INSERT INTO NFA_ROUTING (NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, NR_BUDGET_FLAG, NR_LEVEL, NR_AMOUNT, NR_APPROVER_ID, NR_ACTIVE, NR_CR_DATE, NR_CR_LOGIN, NR_MD_DATE, NR_MD_LOGIN, NR_CODE, NR_ROUTE_TYPE, NR_LINE) " +
            // With DoA the new approver has the limit that was entered; without DoA the amount of the neighbour stays, as before.
            "SELECT TOP(1) NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, NR_BUDGET_FLAG, @L, CASE WHEN EXISTS (SELECT 1 FROM NFA_DOCUMENT_TYPE T WHERE T.NDT_CODE = NR_DOC_TYPE AND T.NDT_DOA_FLAG > 0) THEN @Amt ELSE NR_AMOUNT END, " +
            "@New, NR_ACTIVE, GETDATE(), @By, NULL, NULL, NR_CODE, 'A', NR_LINE " +
            "FROM NFA_ROUTING WHERE NR_CODE = @C AND NR_LEVEL = @AL AND NR_APPROVER_ID = @A AND NR_ACTIVE = 1",
            new { L = newLevel, New = a.NewApprover, By = by.UserName, C = x.RoutingId, AL = after ? x.Level : x.Level + 1, A = a.Anchor, Amt = amount }, ct: ct);
        await s.ExecuteScalarAsync("MAINTAIN_RS_LEVEL", new DbParams().Add("NRCODE", x.RoutingId), CommandType.StoredProcedure, ct);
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
        // A trigger on the table can raise the number of rows, so only 0 means "nothing was added".
        if (n == 0) throw new BusinessRuleException($"The approver could not be added to document {d.DocumentNo}.");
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

    public async Task<NfaApproversDto> NfaApproversAsync(string documentNo, CancellationToken ct)
    {
        var no = documentNo.Trim();
        var doc = await db.QueryFirstOrDefaultAsync(
            "SELECT TOP(1) D.NDM_DOCUMENT_NO, D.NDM_PROPOSAL_TEXT, D.NDM_CR_LOGIN, ISNULL(D.NDM_OU, 0) NDM_OU FROM NFA_DOCUMENT_MASTER D WHERE D.NDM_DOCUMENT_NO = @No OR (@Num > 0 AND D.NDM_DOC_NUMBER = @Num) ORDER BY CASE WHEN D.NDM_DOCUMENT_NO = @No THEN 0 ELSE 1 END, D.NDM_CR_DATE DESC",
            r => new { No = r.Str("NDM_DOCUMENT_NO"), Text = r.Text("NDM_PROPOSAL_TEXT"), By = r.Str("NDM_CR_LOGIN"), Ou = r.Int("NDM_OU") },
            new { No = no, Num = long.TryParse(no, out var n) ? n : 0L }, ct: ct) ?? throw new NotFoundException($"NFA# {no} was not found.");
        var rows = await NfaApproverSwitch.RowsAsync(db, doc.No, ct);
        var message = rows.Count == 0 ? "This NFA has not been submitted for approval yet."
            : rows.Any(r => r.CanChange) ? string.Empty
            : rows.Any(r => r.Status == NfaApproverSwitch.Closed) ? "This NFA was rejected; its approvers cannot be changed." : "This NFA has no open approval level; its approvers cannot be changed.";
        return new NfaApproversDto(doc.No, doc.Text, doc.By, doc.Ou, message, rows);
    }

    public async Task<string> SwitchNfaApproverAsync(CurrentUser by, NfaApproverSwitchRequest r, CancellationToken ct)
    {
        var doc = r.DocumentNo.Trim();
        var reason = r.Reason.Trim();
        if (reason.Length == 0) throw new BadRequestException("Please enter the reason.");
        var next = await UserByMailAsync(r.NewApproverEmail, activeOnly: true, ct) ?? throw new BusinessRuleException("No active user has the e-mail address of the new approver. Please check it and try again.");
        if (next == r.PresentApproverId) throw new BusinessRuleException("The new approver is the same as the present one.");
        var pending = await db.InTransactionAsync(s => NfaApproverSwitch.ApplyAsync(s, by, doc, r.NfaId, r.PresentApproverId, next, reason, ct), ct: ct);
        if (pending) await InformAsync(by, doc, next, ct);
        logger.LogInformation("NFA {Doc}: approver {Old} replaced by {New} (pending: {Pending}) by {By}", doc, r.PresentApproverId, next, pending, by.UserId);
        return $"The approver of NFA# {doc} was changed." + (pending ? " The new approver has been informed." : " The NFA goes to the new approver when it reaches this level.");
    }

    /// <summary>Mail and push to the approver who holds the NFA now. A problem here never undoes the change.</summary>
    private async Task InformAsync(CurrentUser by, string doc, long approverId, CancellationToken ct)
    {
        await mail.QueueAsync(doc.StartsWith("CC", StringComparison.OrdinalIgnoreCase) ? "CC SUBMITTED FOR APPROVAL" : "NFA SUBMITTED FOR APPROVAL", doc, await mail.BuildContextAsync(doc, by.UserName, ct), ct);
        if (!push.Enabled) return;
        try { await push.NotifyAsync([approverId], $"NFA# {doc} awaiting your approval", $"{by.UserName} assigned it to you.", "approvals", ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Push for NFA {Doc} failed", doc); }
    }

    private async Task<long?> UserAsync(long id, string? email, bool activeOnly, CancellationToken ct)
    {
        if (id <= 0) return await UserByMailAsync(email, activeOnly, ct);
        var v = await db.ExecuteScalarAsync("SELECT NUM_USER_ID FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Id" + (activeOnly ? " AND NUM_USER_ACTIVE = 1" : string.Empty), new { Id = id }, ct: ct);
        return v is null or DBNull ? null : Convert.ToInt64(v);
    }

    private async Task<long?> UserByMailAsync(string? email, bool activeOnly, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var v = await db.ExecuteScalarAsync("SELECT TOP(1) NUM_USER_ID FROM NFA_USER_MASTER WHERE NUM_USER_MAIL = @Mail" + (activeOnly ? " AND NUM_USER_ACTIVE = 1" : string.Empty) + " ORDER BY CASE WHEN NUM_USER_ACTIVE = 1 THEN 0 ELSE 1 END, NUM_USER_ID",
            new { Mail = email.Trim() }, ct: ct);
        return v is null ? null : Convert.ToInt64(v);
    }

}
