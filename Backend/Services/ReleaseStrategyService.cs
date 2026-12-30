using System.Data.Common;
using System.Globalization;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// Release strategy rules shared by search, create, edit, copy and the Excel upload (Modules 4, 5, 6, 7):
///  - combination = business, OU, department, document type, budget (+ line when <see cref="ReleaseStrategyOptions.LineSpecificRouting"/>);
///    blank line = no line; an existing active combination is never created twice (also re-checked inside the transaction)
///  - line must belong to the OU and be active (an already assigned inactive line is kept on edit)
///  - approvers: OU approvers (approver user type) and unit approvers of the OU, plus universal approvers of any OU; active users only;
///    an approver appears only once per strategy; approvers already in a strategy are kept on edit even if no longer eligible
///  - levels unique positive numbers (Excel: 1, 2, 3 … without gaps); DoA limit not negative
///  - every change runs in one transaction and is written to NFA_ROUTING_LOGS by TR_NFA_ROUTING_AUDIT (user via SESSION_CONTEXT)
/// </summary>
public sealed class ReleaseStrategyService(IDbExecutor db, IOptions<ReleaseStrategyOptions> options, INotificationService notify, ILogger<ReleaseStrategyService> logger) : IReleaseStrategyService
{
    private bool LineSpecific => options.Value.LineSpecificRouting;

    private static readonly IReadOnlyDictionary<int, string> BudgetNames = new Dictionary<int, string> { [1] = "Budgeted", [2] = "Non-Budgeted", [3] = "Not Applied" };

    // ============================================================ reference data

    private sealed record Ou(string Name, long Business);
    private sealed record Line(string Name, long Ou, int Active);
    private sealed record DocType(string Name, bool Active);
    private sealed record Approver(long Id, string Code, string Name, string Email, long Ou, bool OuApprover, bool Unit, bool Universal);
    private readonly record struct Combo(long B, long O, long P, long D, long L, long Bd);

    private sealed class Ref
    {
        public Dictionary<long, string> Businesses = new();
        public Dictionary<long, Ou> Ous = new();
        public Dictionary<long, string> PrGroups = new();
        public Dictionary<long, DocType> DocTypes = new();
        public Dictionary<long, Line> Lines = new();
        public Dictionary<long, Approver> Approvers = new();
        /// <summary>Active strategies: combination key → routing code.</summary>
        public Dictionary<Combo, long> Existing = new();
        /// <summary>Active strategies: routing code → its combination (line as saved).</summary>
        public Dictionary<long, Combo> ByCode = new();
    }

    private async Task<Ref> LoadRefAsync(CancellationToken ct)
    {
        var r = new Ref();
        foreach (var x in await db.QueryAsync("SELECT NB_CODE, NB_DESC FROM NFA_BUSINESS", rd => (C: rd.Long("NB_CODE"), N: rd.Str("NB_DESC")), ct: ct)) r.Businesses[x.C] = x.N;
        foreach (var x in await db.QueryAsync("SELECT NOU_CODE, NOU_OU_DESC, ISNULL(NOU_BUSINESS, 0) NOU_BUSINESS FROM NFA_OPERATING_UNITS",
                     rd => (C: rd.Long("NOU_CODE"), N: rd.Str("NOU_OU_DESC"), B: rd.Long("NOU_BUSINESS")), ct: ct)) r.Ous[x.C] = new Ou(x.N, x.B);
        foreach (var x in await db.QueryAsync("SELECT DEP_CODE, DEP_NAME FROM NFA_V_DEPARTMENT",
                     rd => (C: rd.Long("DEP_CODE"), N: rd.Str("DEP_NAME")), ct: ct)) r.PrGroups[x.C] = x.N;
        foreach (var x in await db.QueryAsync("SELECT NDT_CODE, NDT_DESC, ISNULL(NDT_ACTIVE, 0) NDT_ACTIVE FROM NFA_DOCUMENT_TYPE",
                     rd => (C: rd.Long("NDT_CODE"), N: rd.Str("NDT_DESC"), A: rd.Int("NDT_ACTIVE")), ct: ct)) r.DocTypes[x.C] = new DocType(x.N, x.A > 0);
        foreach (var x in await db.QueryAsync("SELECT NLM_CODE, NLM_DESC, NLM_OU, NLM_ACTIVE FROM NFA_LINE_MASTER",
                     rd => (C: rd.Long("NLM_CODE"), N: rd.Str("NLM_DESC"), O: rd.Long("NLM_OU"), A: rd.Int("NLM_ACTIVE")), ct: ct)) r.Lines[x.C] = new Line(x.N, x.O, x.A);
        foreach (var x in await db.QueryAsync(
                     "SELECT U.NUM_USER_ID, U.NUM_USER_CODE, U.NUM_USER_NAME, ISNULL(U.NUM_USER_MAIL, '') NUM_USER_MAIL, U.NUM_USER_OU, " +
                     "IIF(ISNULL(T.NUT_APPROVER_FLAG, 0) > 0, 1, 0) APV, IIF(U.NUM_UNIT_UNIVERSAL_APVR = 1, 1, 0) UU, IIF(U.NUM_UNIVERSAL_APVR = 1, 1, 0) UA " +
                     // NUM_USER_TYPE / NUT_CODE may be numeric or text (legacy schemas differ). Comparing a varchar
                     // user-type code to a numeric one makes SQL convert and throw "varchar to numeric". Match on the
                     // numeric value when both convert, else on the trimmed text, so the join never throws either way.
                     "FROM NFA_USER_MASTER U JOIN NFA_USER_TYPE T ON (TRY_CONVERT(bigint, T.NUT_CODE) = TRY_CONVERT(bigint, U.NUM_USER_TYPE) " +
                     "OR LTRIM(RTRIM(CAST(T.NUT_CODE AS NVARCHAR(50)))) = LTRIM(RTRIM(CAST(U.NUM_USER_TYPE AS NVARCHAR(50))))) " +
                     "WHERE U.NUM_USER_ACTIVE = 1 AND (ISNULL(T.NUT_APPROVER_FLAG, 0) > 0 OR U.NUM_UNIT_UNIVERSAL_APVR = 1 OR U.NUM_UNIVERSAL_APVR = 1)",
                     rd => new Approver(rd.Long("NUM_USER_ID"), rd.Str("NUM_USER_CODE"), rd.Str("NUM_USER_NAME"), rd.Str("NUM_USER_MAIL"), rd.Long("NUM_USER_OU"),
                         rd.Int("APV") == 1, rd.Int("UU") == 1, rd.Int("UA") == 1), ct: ct))
            r.Approvers[x.Id] = x;
        foreach (var x in await db.QueryAsync(
                     "SELECT DISTINCT NR_CODE, NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, ISNULL(NR_LINE, 0) NR_LINE, NR_BUDGET_FLAG FROM NFA_ROUTING WHERE NR_ACTIVE = 1",
                     rd => (Code: rd.Long("NR_CODE"), K: new Combo(rd.Long("NR_BUSINESS"), rd.Long("NR_OU"), rd.Long("NR_PRG"), rd.Long("NR_DOC_TYPE"), rd.Long("NR_LINE"), rd.Long("NR_BUDGET_FLAG"))), ct: ct))
        {
            r.Existing.TryAdd(KeyOf(x.K), x.Code);
            r.ByCode.TryAdd(x.Code, x.K);
        }
        return r;
    }

    private Combo KeyOf(Combo c) => LineSpecific ? c : c with { L = 0 };
    private Combo KeyOf(RoutingKey k) => KeyOf(new Combo(k.BusinessId, k.OuId, k.PrgId, k.DocType, k.LineId ?? 0, k.Budget));

    private static bool Eligible(Approver a, long ou) => a.Universal || (a.Ou == ou && (a.OuApprover || a.Unit));
    private static string KindOf(Approver a, long ou) => a.Universal ? "Universal approver" : a.Ou == ou && a.Unit ? "Unit approver" : "OU approver";

    // ============================================================ validation

    private List<(string Column, string Message)> CheckHeader(Ref r, RoutingKey k, int? keepLine)
    {
        var e = new List<(string, string)>();
        if (!r.Businesses.ContainsKey(k.BusinessId)) e.Add(("Business", "Business not found."));
        if (!r.Ous.TryGetValue(k.OuId, out var ou)) e.Add(("Operating Unit", "Operating unit not found."));
        else if (ou.Business > 0 && ou.Business != k.BusinessId) e.Add(("Operating Unit", $"Operating unit '{ou.Name}' does not belong to the selected business."));
        if (!r.PrGroups.ContainsKey(k.PrgId)) e.Add(("Department", "Department not found."));
        if (!r.DocTypes.TryGetValue(k.DocType, out var dt)) e.Add(("Document Type", "Document type not found."));
        else if (!dt.Active) e.Add(("Document Type", $"Document type '{dt.Name}' is inactive."));
        if (!BudgetNames.ContainsKey(k.Budget)) e.Add(("Budgeted / Unbudgeted", "Select Budgeted, Non-Budgeted or Not Applied."));
        if (k.LineId is > 0)
        {
            if (!r.Lines.TryGetValue(k.LineId.Value, out var line)) e.Add(("Line", "Line not found."));
            else
            {
                if (line.Ou != k.OuId) e.Add(("Line", $"Line '{line.Name}' does not belong to the selected operating unit."));
                if (line.Active != PermissionRules.Yes && keepLine != k.LineId) e.Add(("Line", $"Line '{line.Name}' is inactive."));
            }
        }
        return e;
    }

    /// <summary>Errors per level index. keep = approvers already in the strategy (not re-checked for eligibility).</summary>
    private static List<(int Index, string Column, string Message)> CheckLevels(Ref r, long ou, IReadOnlyList<RoutingLevelItem> levels, IReadOnlySet<long> keep, bool contiguous)
    {
        var e = new List<(int, string, string)>();
        if (levels.Count == 0) { e.Add((-1, "Level", "Please add at least one approval level.")); return e; }
        for (var i = 0; i < levels.Count; i++)
        {
            var l = levels[i];
            if (l.Level <= 0) e.Add((i, "Level", "Level must be a positive number."));
            else if (levels.Take(i).Any(x => x.Level == l.Level)) e.Add((i, "Level", $"Level {l.Level} is used more than once."));
            if (l.Amount < 0) e.Add((i, "DoA Limit", "DoA limit cannot be negative."));
            if (l.ApproverId <= 0) { e.Add((i, "Approver", "Please select an approver.")); continue; }
            if (levels.Take(i).Any(x => x.ApproverId == l.ApproverId)) e.Add((i, "Approver", "The same approver is assigned more than once in this release strategy."));
            if (keep.Contains(l.ApproverId)) continue;
            if (!r.Approvers.TryGetValue(l.ApproverId, out var a)) e.Add((i, "Approver", "Approver not found, inactive or not marked as an approver."));
            else if (!Eligible(a, ou)) e.Add((i, "Approver", $"{a.Name} is not an approver of this operating unit (OU / unit approver of the OU or universal approver required)."));
        }
        if (contiguous && e.Count == 0)
        {
            var ordered = levels.Select(l => l.Level).OrderBy(x => x).ToList();
            if (ordered.Where((v, i) => v != i + 1).Any()) e.Add((-1, "Level", "Levels must be 1, 2, 3 … without gaps."));
        }
        return e;
    }

    private static BadRequestException Problem(IEnumerable<(string Column, string Message)> errors)
    {
        var list = errors.ToList();
        return new BadRequestException(list[0].Message, list.GroupBy(x => x.Column).ToDictionary(g => g.Key, g => g.Select(x => x.Message).ToArray()));
    }

    // ============================================================ search / approvers

    public async Task<RoutingDto?> SearchAsync(RoutingKey k, CancellationToken ct)
    {
        var code = await db.ExecuteScalarAsync(
            "SELECT TOP(1) NR_CODE FROM NFA_ROUTING WHERE NR_ACTIVE = 1 AND TRY_CONVERT(bigint, NR_BUSINESS) = @B AND TRY_CONVERT(bigint, NR_OU) = @O AND TRY_CONVERT(bigint, NR_PRG) = @P AND TRY_CONVERT(bigint, NR_DOC_TYPE) = @D AND TRY_CONVERT(int, NR_BUDGET_FLAG) = @Bd " +
            "AND (@LS = 0 OR TRY_CONVERT(bigint, ISNULL(NR_LINE, 0)) = @L) ORDER BY NR_CODE DESC",
            new DbParams().Add("B", k.BusinessId).Add("O", k.OuId).Add("P", k.PrgId).Add("D", k.DocType).Add("Bd", k.Budget)
                .Add("LS", LineSpecific ? 1 : 0).Add("L", k.LineId ?? 0), ct: ct);
        if (code is null or DBNull) return null;
        var rows = await PresentAsync(Convert.ToInt64(code), ct);
        if (rows.Count == 0) return null;
        return new RoutingDto(rows[0].RoutingId,
            rows.Select(x => new RoutingLevelDto(x.Level, x.ApproverId, x.Approver, x.Amount, x.Business, x.Ou, x.PrGroup, x.DocTypeName, x.BudgetName, x.ApproverActive)).ToList(),
            rows[0].LineId, rows[0].Line);
    }

    /// <summary>Search by Routing ID, or Business + OU search: every active strategy of the OU (department, document type, budget, line narrow it when given), one row per level.</summary>
    public async Task<IReadOnlyList<RoutingListRowDto>> ListAsync(RoutingListQuery q, CancellationToken ct)
    {
        var byId = q.RoutingId is > 0;
        if (!byId && q.BusinessId <= 0) throw new BadRequestException("Please select the business.");
        if (!byId && q.OuId <= 0) throw new BadRequestException("Please select the operating unit.");
        // NUM_USER_CODE is a numeric column; ISNULL(numeric, '') makes SQL convert '' to numeric and throw
        // "Error converting data type varchar to numeric". Convert the code to text first, then default to ''.
        var sql = "SELECT TOP (@Max) ISNULL(CONVERT(NVARCHAR(50), F.NUM_USER_CODE), '') APV_CODE, ISNULL(F.NUM_USER_ACTIVE, 0) APV_ACTIVE, " + SnapshotSelect["SELECT ".Length..] +
                  (byId ? "WHERE A.NR_ACTIVE = 1 AND A.NR_CODE = @Rid " : "WHERE A.NR_ACTIVE = 1 AND TRY_CONVERT(bigint, A.NR_BUSINESS) = @B AND TRY_CONVERT(bigint, A.NR_OU) = @O " +
                  "AND (@P IS NULL OR TRY_CONVERT(bigint, A.NR_PRG) = @P) AND (@D IS NULL OR TRY_CONVERT(bigint, A.NR_DOC_TYPE) = @D) " +
                  "AND (@Bd IS NULL OR TRY_CONVERT(int, A.NR_BUDGET_FLAG) = @Bd) AND (@L IS NULL OR TRY_CONVERT(bigint, ISNULL(A.NR_LINE, 0)) = @L) ") +
                  "ORDER BY D.DEP_NAME, E.NDT_DESC, A.NR_BUDGET_FLAG, L.NLM_DESC, A.NR_CODE, A.NR_LEVEL";
        Func<int?, object?> opt = v => v is > 0 ? v.Value : null;
        return await db.QueryAsync(sql,
            rd => new RoutingListRowDto(rd.Long("NR_CODE"), rd.Int("NR_LEVEL"), rd.Long("NR_APPROVER_ID"), rd.Str("APV_CODE"), rd.Str("APPROVER"), rd.Dec("NR_AMOUNT"),
                rd.Int("NR_BUSINESS"), rd.Str("NB_DESC"), rd.Int("NR_OU"), rd.Str("NOU_OU_DESC"), rd.Int("NR_PRG"), rd.Str("DEP_NAME"),
                rd.Int("NR_DOC_TYPE"), rd.Str("NDT_DESC"), rd["NR_LINE"] is DBNull ? null : Convert.ToInt32(rd["NR_LINE"]), rd.Str("NLM_DESC"),
                rd.Int("NR_BUDGET_FLAG"), BudgetNames.GetValueOrDefault(rd.Int("NR_BUDGET_FLAG"), rd.Str("NR_BUDGET_FLAG")), rd.Int("APV_ACTIVE") == 1),
            byId ? new DbParams().Add("Max", options.Value.MaxListRows).Add("Rid", q.RoutingId!.Value) : new DbParams().Add("Max", options.Value.MaxListRows).Add("B", q.BusinessId).Add("O", q.OuId).Add("P", opt(q.PrgId)).Add("D", opt(q.DocType))
                .Add("Bd", opt(q.Budget)).Add("L", q.LineId is >= 0 ? q.LineId.Value : null), ct: ct);
    }

    public async Task<IReadOnlyList<RoutingApproverDto>> ApproversAsync(int ouId, CancellationToken ct)
    {
        var r = await LoadRefAsync(ct);
        return r.Approvers.Values.Where(a => Eligible(a, ouId))
            .OrderBy(a => a.Universal).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Select(a => new RoutingApproverDto(a.Id, $"{a.Name.Trim()} ({a.Code}) · {KindOf(a, ouId)}", a.Code, a.Name, a.Email, (int)a.Ou, KindOf(a, ouId)))
            .ToList();
    }

    // ============================================================ create / edit / copy

    public Task<long> CreateAsync(CurrentUser by, RoutingKey k, IReadOnlyList<RoutingLevelItem> levels, string? note, CancellationToken ct)
        => CreateCoreAsync(by, k, levels, note, considerLine: false, ct);

    /// <param name="considerLine">
    /// When true, the duplicate check treats the Line as part of the combination even though the base project is
    /// line-agnostic (LineSpecificRouting = false). Used by Copy so a copy to a different Line is allowed; normal Create
    /// passes false and behaves exactly as before.
    /// </param>
    private async Task<long> CreateCoreAsync(CurrentUser by, RoutingKey k, IReadOnlyList<RoutingLevelItem> levels, string? note, bool considerLine, CancellationToken ct, bool assignMaxCode = false)
    {
        var r = await LoadRefAsync(ct);
        var head = CheckHeader(r, k, keepLine: null);
        if (head.Count > 0) throw Problem(head);
        var lv = CheckLevels(r, k.OuId, levels, new HashSet<long>(), contiguous: false);
        if (lv.Count > 0) throw Problem(lv.Select(x => (x.Column, x.Index >= 0 ? $"Level {levels[x.Index].Level}: {x.Message}" : x.Message)));

        if (considerLine && !LineSpecific)
        {
            // Copy on a line-agnostic base: the combination INCLUDES the line, so a different line is a different strategy.
            var dup = Convert.ToInt64(await db.ExecuteScalarAsync(
                "SELECT ISNULL(MIN(NR_CODE), 0) FROM NFA_ROUTING WHERE NR_ACTIVE = 1 AND TRY_CONVERT(bigint, NR_BUSINESS) = @B AND TRY_CONVERT(bigint, NR_OU) = @O " +
                "AND TRY_CONVERT(bigint, NR_PRG) = @P AND TRY_CONVERT(bigint, NR_DOC_TYPE) = @D AND TRY_CONVERT(int, NR_BUDGET_FLAG) = @Bd AND TRY_CONVERT(bigint, ISNULL(NR_LINE, 0)) = @L",
                KeyParams(k, considerLine: true), ct: ct) ?? 0L);
            if (dup > 0) throw new ConflictException($"A release strategy already exists for this combination (Routing ID {dup}). Search it to view or edit it.");
        }
        else if (r.Existing.TryGetValue(KeyOf(k), out var existing))
            throw new ConflictException($"A release strategy already exists for this combination (Routing ID {existing}). Search it to view or edit it.");

        var code = await db.InTransactionAsync(async s =>
        {
            await AuditUserAsync(s, by, ct);
            return await InsertStrategyAsync(s, by, k, levels, considerLine, ct, assignMaxCode);
        }, ct: ct);
        logger.LogInformation("Release strategy {Code} created by {By}{Note}", code, by.UserId, note is null ? "" : $" ({note})");
        await QueueStrategyMailAsync("CREATING OF NEW RELEASE STRATEGY", code, k, levels, r, by, changeSummary: null, ct);
        return code;
    }

    /// <summary>Realtime mail to the strategy's approvers (and the creator) on create / change of a release strategy. Never fails the business op.</summary>
    private async Task QueueStrategyMailAsync(string action, long code, RoutingKey k, IReadOnlyList<RoutingLevelItem> levels, Ref r, CurrentUser by, string? changeSummary, CancellationToken ct)
    {
        try
        {
            var ids = levels.Select(l => l.ApproverId).Distinct().ToList();
            var recips = ids.Where(id => r.Approvers.ContainsKey(id))
                .Select(id => (Name: r.Approvers[id].Name, Mail: r.Approvers[id].Email))
                .Where(x => x.Mail is { Length: > 0 }).ToList();
            if (by.Email is { Length: > 0 }) recips.Add((by.UserName, by.Email));   // the creator / editor
            if (recips.Count == 0) return;

            var approverNames = string.Join(", ", ids.Where(id => r.Approvers.ContainsKey(id)).Select(id => r.Approvers[id].Name));
            var today = DateTime.Now.ToString("dd-MM-yyyy");
            var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["StrategyId"] = code.ToString(),
                ["Business"] = k.BusinessId.ToString(),
                ["OU"] = k.OuId.ToString(),
                ["LinePart"] = k.LineId > 0 ? $" / Line {k.LineId}" : string.Empty,
                ["ApproverList"] = approverNames,
                ["CreatedBy"] = by.UserName, ["CreatedOn"] = today,
                ["ChangedBy"] = by.UserName, ["ChangedOn"] = today,
                ["ChangeSummary"] = changeSummary ?? "The approver levels of this release strategy were updated.",
            };
            await notify.QueueDirectAsync(action, $"RS-{code}", recips, [], tokens, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Release strategy mail {Action} for {Code} failed", action, code);
        }
    }

    /// <summary>Edit the levels of an active strategy. The old rows are deactivated (written to the log) and the new levels saved with the same routing ID.</summary>
    public async Task<string> UpdateAsync(CurrentUser by, long code, IReadOnlyList<RoutingLevelItem> levels, bool changeDocuments, CancellationToken ct)
    {
        var current = await PresentAsync(code, ct);
        if (current.Count == 0) throw new NotFoundException("Release strategy not found or not active.");
        var r = await LoadRefAsync(ct);
        var keep = current.Select(x => x.ApproverId).ToHashSet();
        var lv = CheckLevels(r, current[0].OuId, levels, keep, contiguous: false);
        if (lv.Count > 0) throw Problem(lv.Select(x => (x.Column, x.Index >= 0 ? $"Level {levels[x.Index].Level}: {x.Message}" : x.Message)));

        if (Signature(current.Select(x => (x.Level, x.ApproverId, x.Amount))) == Signature(levels.Select(x => (x.Level, x.ApproverId, x.Amount))))
            return "No changes to save.";

        var k = new RoutingKey { BusinessId = current[0].BusinessId, OuId = current[0].OuId, PrgId = current[0].PrgId, DocType = current[0].DocType, Budget = current[0].Budget, LineId = current[0].LineId };
        var informed = new List<string>();
        var effect = await db.InTransactionAsync(async s =>
        {
            await AuditUserAsync(s, by, ct);
            await ReplaceLevelsAsync(s, by, k, code, current, levels, ct);
            if (!changeDocuments || !options.Value.PropagateApproverChangesToDocuments) return new DocEffect(0, 0, 0);
            // An in-place approver replacement is a swap (re-point the id); a genuine add / remove goes to the structural engine.
            var swap = await PropagateApproverSwapsAsync(s, by, code, k, current, levels, informed, ct);
            if (swap.Handled) return new DocEffect(swap.Moved, 0, 0, swap.Skipped);
            var (ins, rem) = await PropagateStructuralAsync(s, code, k, current, levels, ct);
            return new DocEffect(0, ins, rem);
        }, ct: ct);
        logger.LogInformation("Release strategy {Code} edited by {By}: {Old} → {New} level(s); docs: {Moved} moved, {Ins} inserted, {Rem} removed",
            code, by.UserId, current.Count, levels.Count, effect.Moved, effect.Inserted, effect.Removed);
        await QueueStrategyMailAsync("CHANGE IN RELEASE STRATEGY", code, k, levels, r, by,
            changeSummary: $"Approver levels changed from {current.Count} to {levels.Count}.", ct);
        foreach (var doc in informed)
            try { await notify.QueueAsync("NFA SUBMITTED FOR APPROVAL", doc, await notify.BuildContextAsync(doc, by.UserName, ct), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Mail to the new approver of {Doc} failed", doc); }
        var parts = new List<string>();
        if (effect.Moved > 0) parts.Add($"{effect.Moved} pending approval(s) moved to the new approver");
        if (effect.Inserted > 0) parts.Add($"{effect.Inserted} in-flight document(s) had the approver inserted");
        if (effect.Removed > 0) parts.Add($"{effect.Removed} in-flight document(s) had the approver removed");
        if (effect.Skipped > 0) parts.Add($"{effect.Skipped} NFA(s) keep the old approver, because the new one is already part of them");
        if (!changeDocuments) parts.Add("NFAs that exist already keep their approvers; only an administrator can change them");
        return parts.Count > 0
            ? $"Release strategy {code} updated ({levels.Count} level(s)). " + string.Join("; ", parts) + "."
            : $"Release strategy {code} updated ({levels.Count} level(s)).";
    }

    /// <summary>Deactivates the current levels (the audit trigger writes them to NFA_ROUTING_LOGS) and inserts the new levels with the same routing code.</summary>
    private async Task ReplaceLevelsAsync(IDbSession s, CurrentUser by, RoutingKey k, long code, IReadOnlyList<RoutingSnapshotRowDto> expected, IReadOnlyList<RoutingLevelItem> levels, CancellationToken ct)
    {
        // The rows themselves are compared. The number of changed rows cannot be used: a trigger on NFA_ROUTING that writes a log raises it.
        var now = await SavedLevelsAsync(s, code, ct);
        if (Signature(now) != Signature(expected.Select(x => (x.Level, x.ApproverId, x.Amount))))
            throw new ConflictException($"Release strategy {code} was changed by someone else in the meantime. Please search again.");
        await s.ExecuteAsync("UPDATE NFA_ROUTING SET NR_ACTIVE = 2, NR_MD_DATE = GETDATE(), NR_MD_LOGIN = @By WHERE NR_CODE = @C AND NR_ACTIVE = 1",
            new { By = by.UserName, C = code }, ct: ct);
        foreach (var l in levels.OrderBy(l => l.Level))
            await InsertLevelAsync(s, by, k, l, code, ct);
        // Without the amounts, because the column may store fewer decimals.
        if (Signature((await SavedLevelsAsync(s, code, ct)).Select(x => (x.L, x.A, 0m))) != Signature(levels.Select(x => (x.Level, x.ApproverId, 0m))))
            throw new BusinessRuleException($"Release strategy {code} was not saved: the database stored other levels than entered. Please inform the administrator (triggers of table NFA_ROUTING).");
    }

    private static async Task<List<(int L, long A, decimal M)>> SavedLevelsAsync(IDbSession s, long code, CancellationToken ct) =>
        await s.QueryAsync("SELECT NR_LEVEL, NR_APPROVER_ID, ISNULL(NR_AMOUNT, 0) NR_AMOUNT FROM NFA_ROUTING WITH (UPDLOCK, HOLDLOCK) WHERE NR_CODE = @C AND NR_ACTIVE = 1",
            r => (r.Int("NR_LEVEL"), r.Long("NR_APPROVER_ID"), r.Dec("NR_AMOUNT")), new { C = code }, ct: ct);

    /// <summary>Distinct, because a master with a duplicate code shows a level twice.</summary>
    private static string Signature(IEnumerable<(int L, long A, decimal M)> x) => string.Join(";", x.Select(v => (v.L, v.A, M: Math.Round(v.M, 2))).Distinct().OrderBy(v => v.L).ThenBy(v => v.A).Select(v => $"{v.L}|{v.A}|{v.M:0.####}"));

    private readonly record struct DocEffect(int Moved, int Inserted, int Removed, int Skipped = 0);

    /// <summary>Documents F of this release strategy. Older documents without a stored strategy: same combination, when only one strategy exists for it.</summary>
    private const string OfStrategy =
        "EXISTS (SELECT 1 FROM NFA_DOCUMENT_MASTER DM WHERE DM.NDM_DOCUMENT_NO = F.NFA_DOCUMENT_NO AND (DM.NDM_RELSTR_ID = @RsCode OR (ISNULL(DM.NDM_RELSTR_ID, 0) = 0 " +
        "AND DM.NDM_BUSINESS = @RsB AND DM.NDM_OU = @RsO AND DM.NDM_PR_GROUP = @RsP AND DM.NDM_DOCUMENT_TYPE = @RsD AND DM.NDM_BUDGET = @RsBd " +
        "AND NOT EXISTS (SELECT 1 FROM NFA_ROUTING RX WHERE RX.NR_ACTIVE = 1 AND RX.NR_CODE <> @RsCode AND TRY_CONVERT(bigint, RX.NR_BUSINESS) = @RsB AND TRY_CONVERT(bigint, RX.NR_OU) = @RsO " +
        "AND TRY_CONVERT(bigint, RX.NR_PRG) = @RsP AND TRY_CONVERT(bigint, RX.NR_DOC_TYPE) = @RsD AND TRY_CONVERT(int, RX.NR_BUDGET_FLAG) = @RsBd))))";
    private static DbParams StrategyParams(long code, RoutingKey k) =>
        new DbParams().Add("RsCode", code).Add("RsB", k.BusinessId).Add("RsO", k.OuId).Add("RsP", k.PrgId).Add("RsD", k.DocType).Add("RsBd", k.Budget);

    /// <summary>
    /// In-place approver swap: the pending / not-yet-reached levels of the old approver go to the new one, in the documents of this
    /// strategy only, with the same checks and activity log as Switch Approver. A document that has the new approver already is skipped.
    /// Handled = true when the edit is a pure in-place replacement (same level numbers, no surviving approver moved level),
    /// so the caller skips the structural engine. When Handled = false the edit is a genuine add / remove / reorder.
    /// </summary>
    private static async Task<(int Moved, int Skipped, bool Handled)> PropagateApproverSwapsAsync(IDbSession s, CurrentUser by, long code, RoutingKey k, IReadOnlyList<RoutingSnapshotRowDto> old, IReadOnlyList<RoutingLevelItem> @new, List<string> pendingNow, CancellationToken ct)
    {
        var oldByLevel = old.GroupBy(x => x.Level).ToDictionary(g => g.Key, g => g.First().ApproverId);
        var newByLevel = @new.GroupBy(x => x.Level).ToDictionary(g => g.Key, g => g.First().ApproverId);
        if (!oldByLevel.Keys.ToHashSet().SetEquals(newByLevel.Keys)) return (0, 0, false);     // level count/numbers changed = structural
        var oldPos = old.GroupBy(x => x.ApproverId).ToDictionary(g => g.Key, g => g.First().Level);
        foreach (var l in @new)
            if (oldPos.TryGetValue(l.ApproverId, out var lv) && lv != l.Level) return (0, 0, false); // a surviving approver moved level = reorder

        int moved = 0, skipped = 0;
        foreach (var level in oldByLevel.Keys)
        {
            var oldId = oldByLevel[level];
            var newId = newByLevel[level];
            if (oldId == newId) continue;
            var docs = await s.QueryAsync(
                "SELECT F.NFA_ID, F.NFA_DOCUMENT_NO, CASE WHEN EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL N WHERE N.NFA_DOCUMENT_NO = F.NFA_DOCUMENT_NO AND N.NFA_APPROVER_ID = @New) THEN 1 ELSE 0 END HAS_NEW " +
                $"FROM NFA_FOR_APPROVAL F WHERE F.NFA_APPROVER_ID = @Old AND {NfaApproverSwitch.Changeable} AND {OfStrategy}",
                r => (Id: r.Long("NFA_ID"), Doc: r.Str("NFA_DOCUMENT_NO"), HasNew: r.Int("HAS_NEW") == 1), StrategyParams(code, k).Add("New", newId).Add("Old", oldId), ct: ct);
            foreach (var d in docs)
            {
                if (d.HasNew) { skipped++; continue; }
                if (await NfaApproverSwitch.ApplyAsync(s, by, d.Doc, d.Id, oldId, newId, $"Release strategy {code} changed", ct)) pendingNow.Add(d.Doc);
                moved++;
            }
        }
        return (moved, skipped, true);
    }

    /// Only touch documents that have NOT yet reached the level and are not completed (NFA_ACTION_FLAG = 9), mirroring the
    /// Switch Approver "add" condition. Structural changes never disturb a row the document is actively sitting on.
    private const string NotYetReached =
        "(F.NFA_ACTION_FLAG IS NULL OR F.NFA_ACTION_FLAG = 0) AND NOT EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL X WHERE X.NFA_DOCUMENT_NO = F.NFA_DOCUMENT_NO AND X.NFA_ACTION_FLAG = 9)";

    /// <summary>
    /// Structural add / remove of approvers in a saved strategy, carried into in-flight documents using the same mechanics as
    /// the Switch Approver engine: a removed approver's not-yet-reached rows are deleted and the tail shifted down; an added
    /// approver is inserted next to its neighbour (catalog-driven row clone) and the tail shifted up. Removal is refused when
    /// the approver is actively pending (NFA_ACTION_FLAG = 1) on any document. Everything runs in the caller's transaction.
    /// </summary>
    private async Task<(int Inserted, int Removed)> PropagateStructuralAsync(IDbSession s, long code, RoutingKey k, IReadOnlyList<RoutingSnapshotRowDto> old, IReadOnlyList<RoutingLevelItem> @new, CancellationToken ct)
    {
        var oldSeq = old.OrderBy(x => x.Level).Select(x => x.ApproverId).ToList();
        var newSeq = @new.OrderBy(x => x.Level).Select(x => x.ApproverId).ToList();
        var oldSet = oldSeq.ToHashSet();
        var newSet = newSeq.ToHashSet();
        var removedIds = oldSeq.Where(id => !newSet.Contains(id)).ToList();
        var addedIds = newSeq.Where(id => !oldSet.Contains(id)).ToList();
        if (removedIds.Count == 0 && addedIds.Count == 0) return (0, 0);     // reorder-only or nothing structural

        var removed = 0;
        foreach (var oid in removedIds)
        {
            var pending = Convert.ToInt32(await s.ExecuteScalarAsync(
                "SELECT COUNT(1) FROM NFA_FOR_APPROVAL F WHERE F.NFA_APPROVER_ID = @O AND F.NFA_APPROVER_LEVEL > 0 AND F.NFA_ACTION_FLAG = 1 AND " + OfStrategy,
                StrategyParams(code, k).Add("O", oid), ct: ct) ?? 0);
            if (pending > 0)
                throw new BusinessRuleException($"Approver is currently pending on {pending} document(s), so they cannot be removed from in-flight documents. Use Switch Approver to reassign those document(s) first, then remove the approver here.");

            var docs = await s.QueryAsync(
                "SELECT F.NFA_DOCUMENT_NO, F.NFA_APPROVER_LEVEL FROM NFA_FOR_APPROVAL F WHERE F.NFA_APPROVER_ID = @O AND F.NFA_APPROVER_LEVEL > 0 AND " + NotYetReached + " AND " + OfStrategy,
                rd => (Doc: rd.Str("NFA_DOCUMENT_NO"), Level: rd.Int("NFA_APPROVER_LEVEL")), StrategyParams(code, k).Add("O", oid), ct: ct);
            foreach (var d in docs)
            {
                var n = await s.ExecuteAsync("DELETE FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_ID = @O AND NFA_APPROVER_LEVEL = @L",
                    new { Doc = d.Doc, O = oid, L = d.Level }, ct: ct);
                if (n <= 0) continue;
                await s.ExecuteAsync("UPDATE NFA_FOR_APPROVAL SET NFA_APPROVER_LEVEL = NFA_APPROVER_LEVEL - 1 WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_LEVEL > @L",
                    new { Doc = d.Doc, L = d.Level }, ct: ct);
                removed += n;
            }
        }

        var inserted = 0;
        if (addedIds.Count > 0)
        {
            var copySql = await BuildApprovalCopySqlAsync(s, ct);
            // Left to right so that when two new approvers are adjacent, the earlier one is already on the document
            // and becomes the anchor for the next (order preserved).
            foreach (var nid in newSeq.Where(id => addedIds.Contains(id)))
            {
                var pos = newSeq.IndexOf(nid);
                var after = pos > 0;
                var anchor = after ? newSeq[pos - 1] : (pos + 1 < newSeq.Count ? newSeq[pos + 1] : 0);
                if (anchor == 0) continue;   // single-level strategy with the only approver new: nothing to anchor to

                var docs = await s.QueryAsync(
                    "SELECT F.NFA_ID, F.NFA_DOCUMENT_NO, F.NFA_APPROVER_LEVEL FROM NFA_FOR_APPROVAL F WHERE F.NFA_APPROVER_ID = @A AND F.NFA_APPROVER_LEVEL > 0 AND " + NotYetReached + " AND " + OfStrategy,
                    rd => (Id: rd.Long("NFA_ID"), Doc: rd.Str("NFA_DOCUMENT_NO"), Level: rd.Int("NFA_APPROVER_LEVEL")), StrategyParams(code, k).Add("A", anchor), ct: ct);
                foreach (var d in docs)
                {
                    var exists = Convert.ToInt32(await s.ExecuteScalarAsync(
                        "SELECT COUNT(1) FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_ID = @New AND NFA_APPROVER_LEVEL > 0",
                        new { Doc = d.Doc, New = nid }, ct: ct) ?? 0);
                    if (exists > 0) continue;
                    var newLevel = after ? d.Level + 1 : d.Level;
                    await s.ExecuteAsync("UPDATE NFA_FOR_APPROVAL SET NFA_APPROVER_LEVEL = NFA_APPROVER_LEVEL + 1 WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_LEVEL >= @L",
                        new { Doc = d.Doc, L = newLevel }, ct: ct);
                    var m = await s.ExecuteAsync(copySql, new { New = nid, Lvl = newLevel, Id = d.Id, Doc = d.Doc }, ct: ct);
                    if (m != 0) inserted += 1;
                }
            }
        }
        return (inserted, removed);
    }

    /// <summary>Catalog-driven INSERT ... SELECT that clones a document's NFA_FOR_APPROVAL row for the new approver at a new
    /// level (not yet reached). Column names come from sys.columns, never from input. Same shape as the Switch Approver engine.</summary>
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

    /// <summary>Popup validation (change approver by e-mail): returns the eligible approver for the OU, or null when the e-mail is not an approver of this OU.</summary>
    public async Task<RoutingApproverDto?> ResolveApproverByEmailAsync(int ouId, string email, CancellationToken ct)
    {
        var mail = (email ?? string.Empty).Trim();
        if (mail.Length == 0) return null;
        var r = await LoadRefAsync(ct);
        var a = r.Approvers.Values.FirstOrDefault(x => x.Email.Trim().Length > 0
            && string.Equals(x.Email.Trim(), mail, StringComparison.OrdinalIgnoreCase) && Eligible(x, ouId));
        return a is null ? null
            : new RoutingApproverDto(a.Id, $"{a.Name.Trim()} ({a.Code}) · {KindOf(a, ouId)}", a.Code, a.Name, a.Email, (int)a.Ou, KindOf(a, ouId));
    }

    /// <summary>Copy: the source is only read; a new strategy (new routing ID) is created for the target combination.</summary>
    public async Task<long> CopyAsync(CurrentUser by, RoutingCopyRequest request, CancellationToken ct)
    {
        var source = await PresentAsync(request.SourceRoutingId, ct);
        if (source.Count == 0) throw new NotFoundException("The release strategy to copy was not found or is not active.");
        // Copy validates the combination including the Line (a different line is a different strategy), without changing base routing.
        // The new routing ID is MAX(NR_CODE) + 1 and is allocated to every approver level of the copy.
        return await CreateCoreAsync(by, request, request.Levels, $"copied from {request.SourceRoutingId}", considerLine: true, ct, assignMaxCode: true);
    }

    private static async Task AuditUserAsync(IDbSession s, CurrentUser by, CancellationToken ct) =>
        await s.ExecuteAsync("EXEC sys.sp_set_session_context @key = N'nfa_user', @value = @U", new { U = by.UserName }, ct: ct);

    /// <summary>Inserts the levels with NR_CODE = 0 (the database assigns the routing code, as legacy saveRouting) and returns the new code.</summary>
    private async Task<long> InsertStrategyAsync(IDbSession s, CurrentUser by, RoutingKey k, IReadOnlyList<RoutingLevelItem> levels, bool considerLine, CancellationToken ct, bool assignMaxCode = false)
    {
        // race-safe duplicate check inside the transaction (considerLine forces the Line into the combination for Copy)
        var exists = Convert.ToInt32(await s.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM NFA_ROUTING WITH (UPDLOCK, HOLDLOCK) WHERE NR_ACTIVE = 1 AND TRY_CONVERT(bigint, NR_BUSINESS) = @B AND TRY_CONVERT(bigint, NR_OU) = @O AND TRY_CONVERT(bigint, NR_PRG) = @P AND TRY_CONVERT(bigint, NR_DOC_TYPE) = @D " +
            "AND TRY_CONVERT(int, NR_BUDGET_FLAG) = @Bd AND (@LS = 0 OR TRY_CONVERT(bigint, ISNULL(NR_LINE, 0)) = @L)", KeyParams(k, considerLine), ct: ct) ?? 0);
        if (exists > 0) throw new ConflictException("A release strategy already exists for this combination.");

        if (assignMaxCode)
        {
            // Copy: the routing ID is MAX(NR_CODE) + 1 across NFA_ROUTING, allocated to every level of the new strategy.
            var newCode = Convert.ToInt64(await s.ExecuteScalarAsync(
                "SELECT ISNULL(MAX(NR_CODE), 0) + 1 FROM NFA_ROUTING WITH (UPDLOCK, HOLDLOCK)", null, ct: ct) ?? 1L);
            foreach (var l in levels.OrderBy(l => l.Level))
                await InsertLevelAsync(s, by, k, l, newCode, ct);
            return newCode;
        }

        foreach (var l in levels.OrderBy(l => l.Level))
            await InsertLevelAsync(s, by, k, l, 0, ct);

        var codes = await s.QueryAsync(
            "SELECT NR_CODE FROM NFA_ROUTING WHERE NR_ACTIVE = 1 AND TRY_CONVERT(bigint, NR_BUSINESS) = @B AND TRY_CONVERT(bigint, NR_OU) = @O AND TRY_CONVERT(bigint, NR_PRG) = @P AND TRY_CONVERT(bigint, NR_DOC_TYPE) = @D AND TRY_CONVERT(int, NR_BUDGET_FLAG) = @Bd " +
            "AND TRY_CONVERT(bigint, ISNULL(NR_LINE, 0)) = @L", rd => rd.Long("NR_CODE"), KeyParams(k), ct: ct);
        if (codes.Count != levels.Count || codes.Distinct().Count() != 1 || codes[0] <= 0)
            throw new BusinessRuleException("We have some discripancy found in saving the routing. Connection Rollback");
        return codes[0];
    }

    private Task<int> InsertLevelAsync(IDbSession s, CurrentUser by, RoutingKey k, RoutingLevelItem l, long code, CancellationToken ct) =>
        s.ExecuteAsync(
            "INSERT INTO NFA_ROUTING (NR_BUSINESS, NR_OU, NR_PRG, NR_DOC_TYPE, NR_BUDGET_FLAG, NR_LEVEL, NR_AMOUNT, NR_APPROVER_ID, NR_ACTIVE, NR_CR_DATE, NR_CR_LOGIN, " +
            "NR_MD_DATE, NR_MD_LOGIN, NR_CODE, NR_ROUTE_TYPE, NR_LINE) VALUES (@B, @O, @P, @D, @Bd, @Lvl, @Amt, @Apv, 1, GETDATE(), @By, NULL, NULL, @Code, 'H', @Line)",
            KeyParams(k).Add("Lvl", l.Level).Add("Amt", l.Amount).Add("Apv", l.ApproverId).Add("By", by.UserName).Add("Code", code)
                .Add("Line", k.LineId is > 0 ? k.LineId.Value : DBNull.Value), ct: ct);

    private DbParams KeyParams(RoutingKey k, bool considerLine = false) =>
        new DbParams().Add("B", k.BusinessId).Add("O", k.OuId).Add("P", k.PrgId).Add("D", k.DocType).Add("Bd", k.Budget)
            .Add("LS", (LineSpecific || considerLine) ? 1 : 0).Add("L", k.LineId ?? 0);

    // ============================================================ present / logs

    private const string SnapshotSelect =
        "SELECT A.NR_CODE, A.NR_LEVEL, A.NR_APPROVER_ID, ISNULL(F.NUM_USER_NAME, '') APPROVER, ISNULL(A.NR_AMOUNT, 0) NR_AMOUNT, A.NR_BUSINESS, ISNULL(B.NB_DESC, '') NB_DESC, " +
        "A.NR_OU, ISNULL(C.NOU_OU_DESC, '') NOU_OU_DESC, A.NR_PRG, ISNULL(D.DEP_NAME, '') DEP_NAME, A.NR_DOC_TYPE, ISNULL(E.NDT_DESC, '') NDT_DESC, " +
        "A.NR_LINE, ISNULL(L.NLM_DESC, '') NLM_DESC, A.NR_BUDGET_FLAG, A.NR_ACTIVE, ISNULL(F.NUM_USER_ACTIVE, 0) NUM_USER_ACTIVE " +
        // Legacy master tables sometimes store the *_CODE / id columns as varchar while NFA_ROUTING keeps them numeric
        // (or vice versa). Comparing the two directly makes SQL implicitly convert and throw
        // "Error converting data type varchar to numeric" when any row holds non-numeric text. TRY_CONVERT on both
        // sides never throws: a stray non-numeric code becomes NULL (no match) instead of killing the whole query.
        "FROM NFA_ROUTING A LEFT JOIN NFA_BUSINESS B ON TRY_CONVERT(bigint, B.NB_CODE) = TRY_CONVERT(bigint, A.NR_BUSINESS) " +
        "LEFT JOIN NFA_OPERATING_UNITS C ON TRY_CONVERT(bigint, C.NOU_CODE) = TRY_CONVERT(bigint, A.NR_OU) " +
        "LEFT JOIN NFA_V_DEPARTMENT D ON D.DEP_CODE = TRY_CONVERT(bigint, A.NR_PRG) " +
        "LEFT JOIN NFA_DOCUMENT_TYPE E ON TRY_CONVERT(bigint, E.NDT_CODE) = TRY_CONVERT(bigint, A.NR_DOC_TYPE) " +
        "LEFT JOIN NFA_LINE_MASTER L ON TRY_CONVERT(bigint, L.NLM_CODE) = TRY_CONVERT(bigint, A.NR_LINE) " +
        "LEFT JOIN NFA_USER_MASTER F ON TRY_CONVERT(bigint, F.NUM_USER_ID) = TRY_CONVERT(bigint, A.NR_APPROVER_ID) ";

    private async Task<IReadOnlyList<RoutingSnapshotRowDto>> PresentAsync(long code, CancellationToken ct) =>
        await db.QueryAsync(SnapshotSelect + "WHERE TRY_CONVERT(bigint, A.NR_CODE) = @C AND A.NR_ACTIVE = 1 ORDER BY A.NR_LEVEL",
            rd => new RoutingSnapshotRowDto(rd.Long("NR_CODE"), rd.Int("NR_LEVEL"), rd.Long("NR_APPROVER_ID"), rd.Str("APPROVER"), rd.Dec("NR_AMOUNT"),
                rd.Int("NR_BUSINESS"), rd.Str("NB_DESC"), rd.Int("NR_OU"), rd.Str("NOU_OU_DESC"), rd.Int("NR_PRG"), rd.Str("DEP_NAME"),
                rd.Int("NR_DOC_TYPE"), rd.Str("NDT_DESC"), rd["NR_LINE"] is DBNull ? null : Convert.ToInt32(rd["NR_LINE"]), rd.Str("NLM_DESC"),
                rd.Int("NR_BUDGET_FLAG"), BudgetNames.GetValueOrDefault(rd.Int("NR_BUDGET_FLAG"), rd.Str("NR_BUDGET_FLAG")), rd.Int("NR_ACTIVE"), rd.Int("NUM_USER_ACTIVE") == 1),
            new { C = code }, ct: ct);

    /// <summary>
    /// Present (NFA_ROUTING, active rows) and Logs (NFA_ROUTING_LOGS rows of the routing ID). The log table is read as it is:
    /// rows are grouped by NRL_BATCH when present, otherwise by log date (+ user / action) of the row. Nothing is changed.
    /// </summary>
    public async Task<RoutingHistoryDto> HistoryAsync(long code, CancellationToken ct)
    {
        var present = await PresentAsync(code, ct);
        var logCols = (await db.QueryAsync(
            "SELECT c.name, TYPE_NAME(c.system_type_id) T, IIF(EXISTS (SELECT 1 FROM sys.columns r WHERE r.object_id = OBJECT_ID('dbo.NFA_ROUTING') AND r.name = c.name), 1, 0) IN_ROUTING " +
            "FROM sys.columns c WHERE c.object_id = OBJECT_ID('dbo.NFA_ROUTING_LOGS') ORDER BY c.column_id",
            rd => (Name: rd.Str("name"), Type: rd.Str("T"), InRouting: rd.Int("IN_ROUTING") == 1), ct: ct)).ToList();
        if (logCols.Count == 0) return new RoutingHistoryDto(code, present, [], "NFA_ROUTING_LOGS does not exist. Run 14_Routing_Audit_Logs.sql.");
        if (!logCols.Any(c => c.Name.Equals("NR_CODE", StringComparison.OrdinalIgnoreCase)))
            return new RoutingHistoryDto(code, present, [], "NFA_ROUTING_LOGS has no NR_CODE column, so logs cannot be matched to the routing ID.");

        var raw = await db.QueryAsync("SELECT TOP (3000) * FROM dbo.NFA_ROUTING_LOGS WHERE NR_CODE = @C", ReadRow, new { C = code }, ct: ct);
        if (raw.Count == 0) return new RoutingHistoryDto(code, present, [], present.Count == 0 ? "Release strategy not found." : null);

        bool IsDate(string t) => t is "datetime" or "datetime2" or "smalldatetime" or "date" or "datetimeoffset";
        // log-specific columns first (NRL_LOG_DATE / legacy log date), then the routing's own change dates
        var dateCols = logCols.Where(c => IsDate(c.Type) && !c.InRouting).OrderByDescending(c => c.Name.Equals("NRL_LOG_DATE", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Name).Concat(["NR_MD_DATE", "NR_CR_DATE"]).ToList();
        var userCols = logCols.Where(c => !c.InRouting && (c.Name.Contains("USER", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("LOGIN", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(c => c.Name.Equals("NRL_LOG_USER", StringComparison.OrdinalIgnoreCase)).Select(c => c.Name).Concat(["NR_MD_LOGIN", "NR_CR_LOGIN"]).ToList();
        var actionCols = logCols.Where(c => !c.InRouting && (c.Name.Contains("ACTION", StringComparison.OrdinalIgnoreCase) || c.Name.Contains("MODE", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(c => c.Name.Equals("NRL_ACTION", StringComparison.OrdinalIgnoreCase)).Select(c => c.Name).ToList();

        static object? First(IReadOnlyDictionary<string, object?> row, IEnumerable<string> cols) =>
            cols.Select(c => row.TryGetValue(c, out var v) ? v : null).FirstOrDefault(v => v is not null and not DBNull && !(v is string s && s.Trim().Length == 0));

        var r = await LoadRefAsync(ct);
        var approverIds = raw.Select(x => ToLong(x.GetValueOrDefault("NR_APPROVER_ID"))).Where(i => i > 0).Distinct().ToList();
        var names = new Dictionary<long, string>();
        if (approverIds.Count > 0)
        {
            var p = new DbParams();
            var inList = p.AddList("U", approverIds);
            foreach (var x in await db.QueryAsync($"SELECT NUM_USER_ID, NUM_USER_NAME FROM NFA_USER_MASTER WHERE NUM_USER_ID IN ({inList})",
                         rd => (Id: rd.Long("NUM_USER_ID"), N: rd.Str("NUM_USER_NAME")), p, ct: ct)) names[x.Id] = x.N;
        }

        RoutingSnapshotRowDto Snap(IReadOnlyDictionary<string, object?> x)
        {
            long V(string c) => ToLong(x.GetValueOrDefault(c));
            var line = V("NR_LINE");
            var budget = (int)V("NR_BUDGET_FLAG");
            return new RoutingSnapshotRowDto(V("NR_CODE"), (int)V("NR_LEVEL"), V("NR_APPROVER_ID"), names.GetValueOrDefault(V("NR_APPROVER_ID"), $"User {V("NR_APPROVER_ID")}"),
                ToDec(x.GetValueOrDefault("NR_AMOUNT")), (int)V("NR_BUSINESS"), r.Businesses.GetValueOrDefault(V("NR_BUSINESS"), ""), (int)V("NR_OU"),
                r.Ous.TryGetValue(V("NR_OU"), out var o) ? o.Name : "", (int)V("NR_PRG"), r.PrGroups.GetValueOrDefault(V("NR_PRG"), ""),
                (int)V("NR_DOC_TYPE"), r.DocTypes.TryGetValue(V("NR_DOC_TYPE"), out var d) ? d.Name : "",
                line > 0 ? (int)line : null, line > 0 && r.Lines.TryGetValue(line, out var l) ? l.Name : "", budget, BudgetNames.GetValueOrDefault(budget, budget.ToString(CultureInfo.InvariantCulture)),
                (int)V("NR_ACTIVE"));
        }

        var entries = raw
            .Select(x =>
            {
                var when = First(x, dateCols) is { } w ? Convert.ToDateTime(w, CultureInfo.InvariantCulture) : (DateTime?)null;
                var user = Convert.ToString(First(x, userCols), CultureInfo.InvariantCulture)?.Trim() ?? "";
                var action = Convert.ToString(First(x, actionCols), CultureInfo.InvariantCulture)?.Trim() ?? "";
                var batch = x.GetValueOrDefault("NRL_BATCH") is Guid g ? g.ToString() : null;
                var key = batch ?? $"{when:yyyyMMddHHmmss}|{user}|{action}";
                return (Key: key, When: when, User: user, Action: action, Row: x);
            })
            .GroupBy(x => x.Key)
            .Select(g => new RoutingLogEntryDto(g.Key, g.Max(x => x.When), g.First().User, g.First().Action,
                g.Select(x => Snap(x.Row)).OrderBy(x => x.Level).ToList()))
            .OrderByDescending(e => e.When ?? DateTime.MinValue)
            .ToList();
        return new RoutingHistoryDto(code, present, entries, raw.Count >= 3000 ? "Only the latest 3000 log rows are shown." : null);
    }

    private static IReadOnlyDictionary<string, object?> ReadRow(DbDataReader rd)
    {
        var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rd.FieldCount; i++) d[rd.GetName(i)] = rd.IsDBNull(i) ? null : rd.GetValue(i);
        return d;
    }

    private static long ToLong(object? v)
    {
        if (v is null or DBNull) return 0;
        try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException) { return 0; }
    }

    private static decimal ToDec(object? v)
    {
        if (v is null or DBNull) return 0;
        try { return Convert.ToDecimal(v, CultureInfo.InvariantCulture); }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException) { return 0; }
    }

    // ============================================================ Excel template / upload

    public async Task<RoutingTemplateDataDto> TemplateDataAsync(CancellationToken ct)
    {
        var r = await LoadRefAsync(ct);
        return new RoutingTemplateDataDto(
            r.Businesses.OrderBy(x => x.Value).Select(x => new CodeNameDto(x.Key, x.Value)).ToList(),
            r.Ous.OrderBy(x => x.Value.Name).Select(x => new OuRefDto(x.Key, x.Value.Name, x.Value.Business)).ToList(),
            r.PrGroups.OrderBy(x => x.Value).Select(x => new CodeNameDto(x.Key, x.Value)).ToList(),
            r.DocTypes.Where(x => x.Value.Active).OrderBy(x => x.Value.Name).Select(x => new CodeNameDto(x.Key, x.Value.Name)).ToList(),
            r.Lines.Where(x => x.Value.Active == PermissionRules.Yes).OrderBy(x => x.Value.Name).Select(x => new LineRefDto(x.Key, x.Value.Name, x.Value.Ou, x.Value.Active)).ToList(),
            BudgetNames.Select(x => new CodeNameDto(x.Key, x.Value)).ToList(),
            r.Approvers.Values.OrderBy(a => a.Name).Select(a => new ApproverRefDto(a.Id, a.Code, a.Name, a.Email, a.Ou, a.OuApprover, a.Unit, a.Universal)).ToList(),
            LineSpecific, options.Value.MaxUploadRows);
    }

    public async Task<RoutingUploadResultDto> ValidateUploadAsync(IReadOnlyList<RoutingUploadRow> rows, CancellationToken ct)
    {
        var (result, _) = await CheckUploadAsync(rows, ct);
        return result;
    }

    /// <summary>All or nothing: the whole file is validated again; if anything is wrong nothing is saved.</summary>
    public async Task<RoutingUploadResultDto> CommitUploadAsync(CurrentUser by, IReadOnlyList<RoutingUploadRow> rows, CancellationToken ct)
    {
        var (result, plans) = await CheckUploadAsync(rows, ct);
        if (result.Errors.Count > 0 || plans.Count == 0)
            throw new BusinessRuleException($"The file has {result.Errors.Count} error(s). Nothing was saved – correct the file and upload it again.", result.Errors);

        var work = plans.Where(p => !p.NoChange).ToList();
        if (work.Count == 0) return result with { CreatedRoutingIds = [], UpdatedRoutingIds = [] };
        var (created, updated) = await db.InTransactionAsync(async s =>
        {
            await AuditUserAsync(s, by, ct);
            var c = new List<long>();
            var u = new List<long>();
            foreach (var p in work)
            {
                if (p.UpdateCode is { } code) { await ReplaceLevelsAsync(s, by, p.Key, code, p.Current!, p.Levels, ct); u.Add(code); }
                else c.Add(await InsertStrategyAsync(s, by, p.Key, p.Levels, considerLine: false, ct));
            }
            return (c, u);
        }, ct: ct);
        logger.LogInformation("Release strategy upload by {By}: created {Created}; updated {Updated}", by.UserId, string.Join(",", created), string.Join(",", updated));
        return result with { CreatedRoutingIds = created, UpdatedRoutingIds = updated };
    }

    /// <summary>UpdateCode: routing ID whose levels are replaced (null = new strategy). NoChange: same levels as saved, nothing to do.</summary>
    private sealed record Plan(RoutingKey Key, List<RoutingLevelItem> Levels, long? UpdateCode = null, IReadOnlyList<RoutingSnapshotRowDto>? Current = null, bool NoChange = false);

    private async Task<(RoutingUploadResultDto Result, List<Plan> Plans)> CheckUploadAsync(IReadOnlyList<RoutingUploadRow> rows, CancellationToken ct)
    {
        if (rows.Count == 0) throw new BadRequestException("The file has no data rows.");
        if (rows.Count > options.Value.MaxUploadRows) throw new BadRequestException($"At most {options.Value.MaxUploadRows} rows can be uploaded at a time.");
        var r = await LoadRefAsync(ct);
        var errors = new List<UploadErrorDto>();
        void Err(int row, string col, string msg) { if (errors.Count < 2000) errors.Add(new UploadErrorDto(row, col, msg)); }

        // Approvers of the saved strategies in the file: they stay valid there, also when they are inactive or no longer approvers.
        var members = new Dictionary<long, Dictionary<long, Approver>>();
        if (rows.Any(x => !string.IsNullOrWhiteSpace(x.RoutingId)))
            foreach (var x in await db.QueryAsync(
                         "SELECT DISTINCT R.NR_CODE, U.NUM_USER_ID, U.NUM_USER_CODE, U.NUM_USER_NAME, ISNULL(U.NUM_USER_MAIL, '') NUM_USER_MAIL FROM NFA_ROUTING R JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = TRY_CONVERT(bigint, R.NR_APPROVER_ID) WHERE R.NR_ACTIVE = 1",
                         rd => (Code: rd.Long("NR_CODE"), A: new Approver(rd.Long("NUM_USER_ID"), rd.Str("NUM_USER_CODE"), rd.Str("NUM_USER_NAME"), rd.Str("NUM_USER_MAIL"), 0, false, false, false)), ct: ct))
                (members.TryGetValue(x.Code, out var m) ? m : members[x.Code] = [])[x.A.Id] = x.A;
        static Combo Full(RoutingKey k) => new(k.BusinessId, k.OuId, k.PrgId, k.DocType, k.LineId ?? 0, k.Budget);

        // ---- 1. each row on its own
        var parsed = new List<(RoutingUploadRow Row, RoutingKey Key, RoutingLevelItem Level, bool HeaderOk, long? Rid)>();
        foreach (var row in rows)
        {
            var n = row.RowNumber;
            long? rid = null;
            var ridText = (row.RoutingId ?? string.Empty).Trim();
            if (ridText.Length > 0)
            {
                if (long.TryParse(ridText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0) rid = v;
                else Err(n, "Routing ID", $"'{ridText}' is not a valid routing ID. Leave it empty for a new release strategy.");
            }
            var errCount = errors.Count;
            var b = Resolve(row.Business, r.Businesses, "Business", n, Err, mandatory: true);
            var o = Resolve(row.OperatingUnit, r.Ous.ToDictionary(x => x.Key, x => x.Value.Name), "Operating Unit", n, Err, mandatory: true);
            var p = Resolve(row.PrGroup, r.PrGroups, "Department", n, Err, mandatory: true);
            var d = Resolve(row.DocumentType, r.DocTypes.ToDictionary(x => x.Key, x => x.Value.Name), "Document Type", n, Err, mandatory: true);
            var lineMap = r.Lines.Where(x => o is null || x.Value.Ou == o).ToDictionary(x => x.Key, x => x.Value.Name);
            var l = Resolve(row.Line, lineMap, "Line", n, Err, mandatory: false,
                notFound: o is null ? "Line not found." : $"Line not found for operating unit '{r.Ous[o.Value].Name}'.");
            var bd = ResolveBudget(row.Budget, n, Err);
            var headerOk = errors.Count == errCount;
            var key = new RoutingKey { BusinessId = (int)(b ?? 0), OuId = (int)(o ?? 0), PrgId = (int)(p ?? 0), DocType = (int)(d ?? 0), Budget = bd ?? 0, LineId = l is > 0 ? (int)l : null };
            int? keepLine = rid is { } kr && r.ByCode.TryGetValue(kr, out var saved) && saved.L > 0 ? (int)saved.L : null;
            // The combination of a saved strategy is not checked again: a document type may have been switched off since.
            if (headerOk && !(rid is { } sr && r.ByCode.TryGetValue(sr, out var same) && same == Full(key)))
                foreach (var e in CheckHeader(r, key, keepLine)) { Err(n, e.Column, e.Message); headerOk = false; }

            var level = 0;
            if (string.IsNullOrWhiteSpace(row.Level)) Err(n, "Level", "Level is mandatory.");
            else if (!int.TryParse(row.Level.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out level) || level <= 0) Err(n, "Level", $"'{row.Level}' is not a positive whole number.");

            var approver = ResolveApprover(row.Approver, r, rid is { } mr ? members.GetValueOrDefault(mr) : null, n, Err);
            decimal amount = 0;
            if (!string.IsNullOrWhiteSpace(row.DoaLimit) &&
                (!decimal.TryParse(row.DoaLimit.Replace(",", "").Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out amount) || amount < 0))
                Err(n, "DoA Limit (Rs. Lacs)", $"'{row.DoaLimit}' is not a valid amount (0 or more).");
            if (approver is { } a && headerOk && key.OuId > 0 && rid is null && !Eligible(r.Approvers[a], key.OuId))
                Err(n, "Approver", $"{r.Approvers[a].Name} is not an approver of operating unit '{r.Ous[key.OuId].Name}' (OU / unit approver of the OU or universal approver required).");

            parsed.Add((row, key, new RoutingLevelItem { Level = level, ApproverId = approver ?? 0, Amount = amount }, headerOk, rid));
        }

        // ---- 2. rows of one combination = one strategy
        var plans = new List<Plan>();
        var strategies = new List<UploadStrategyDto>();
        // Rows with a Routing ID belong to that strategy (several can exist for one combination, one per line); the others are grouped by combination.
        foreach (var g in parsed.Where(x => x.HeaderOk).GroupBy(x => (Rid: x.Rid ?? 0, Key: x.Rid is null ? KeyOf(x.Key) : default)))
        {
            var list = g.OrderBy(x => x.Row.RowNumber).ToList();
            var first = list[0];
            var groupErrorsBefore = errors.Count;
            if (first.Rid is null && !LineSpecific && list.Select(x => x.Key.LineId ?? 0).Distinct().Count() > 1)
                foreach (var x in list) Err(x.Row.RowNumber, "Line", "New rows of one combination must use the same line. Use Copy Release Strategy for another line.");
            long? updateCode = null;
            IReadOnlyList<RoutingSnapshotRowDto> current = [];
            var keep = new HashSet<long>();
            if (first.Rid is { } rid)
            {
                if (!r.ByCode.TryGetValue(rid, out var savedCombo))
                    foreach (var x in list) Err(x.Row.RowNumber, "Routing ID", $"Routing ID {rid} was not found or is no longer active. Leave it empty to create a new release strategy.");
                else if (list.Any(x => Full(x.Key) with { L = 0 } != savedCombo with { L = 0 }))
                    foreach (var x in list.Where(x => Full(x.Key) with { L = 0 } != savedCombo with { L = 0 })) Err(x.Row.RowNumber, "Routing ID",
                        $"Routing ID {rid} belongs to another combination. Business, OU, Department, Document Type, Line and Budget of a saved strategy cannot be changed by upload – clear the Routing ID to create a new strategy.");
                else if (list.Any(x => (x.Key.LineId ?? 0) != savedCombo.L))
                    foreach (var x in list.Where(x => (x.Key.LineId ?? 0) != savedCombo.L))
                        Err(x.Row.RowNumber, "Line", $"The line of saved release strategy {rid} cannot be changed by upload. Use Copy Release Strategy for another line.");
                else
                {
                    updateCode = rid;
                    current = await PresentAsync(rid, ct);
                    // approvers already in the saved strategy are kept as they are; new ones are checked by CheckLevels
                    keep = current.Select(x => x.ApproverId).ToHashSet();
                }
            }
            else if (parsed.FirstOrDefault(x => x.HeaderOk && x.Rid is not null && Full(x.Key) == Full(first.Key)).Rid is { } partner)
                foreach (var x in list) Err(x.Row.RowNumber, "Routing ID", $"Other rows of this combination have the Routing ID {partner}. Enter it here too, or leave it empty in all rows.");
            else if (r.Existing.TryGetValue(g.Key.Key, out var existingCode))
                foreach (var x in list) Err(x.Row.RowNumber, "Combination",
                    $"A release strategy already exists for this combination (Routing ID {existingCode}). To change it, enter {existingCode} in the Routing ID column (or use Download Excel from the search list).");
            var levels = list.Select(x => x.Level).ToList();
            var unchanged = updateCode is not null && Signature(current.Select(x => (x.Level, x.ApproverId, x.Amount))) == Signature(levels.Select(x => (x.Level, x.ApproverId, x.Amount)));
            // What is saved already is not an error of the file.
            foreach (var e in unchanged ? [] : CheckLevels(r, first.Key.OuId, levels, keep, contiguous: true))
                if (e.Index >= 0)
                {
                    // a missing / unreadable approver or level was already reported on the row
                    if ((e.Column == "Approver" && levels[e.Index].ApproverId <= 0) || (e.Column == "Level" && levels[e.Index].Level <= 0)) continue;
                    Err(list[e.Index].Row.RowNumber, e.Column, e.Message);
                }
                else Err(first.Row.RowNumber, e.Column, e.Message);

            var rowNos = list.Select(x => x.Row.RowNumber).ToList();
            var valid = errors.Count == groupErrorsBefore && !errors.Any(e => rowNos.Contains(e.Row));
            strategies.Add(new UploadStrategyDto(
                r.Businesses[first.Key.BusinessId], r.Ous[first.Key.OuId].Name, r.PrGroups[first.Key.PrgId], r.DocTypes[first.Key.DocType].Name,
                first.Key.LineId is > 0 ? r.Lines[first.Key.LineId.Value].Name : "", BudgetNames[first.Key.Budget], rowNos,
                levels.OrderBy(x => x.Level).Select(x => new UploadLevelDto(x.Level, (r.Approvers.GetValueOrDefault(x.ApproverId) ?? (updateCode is { } mc ? members.GetValueOrDefault(mc)?.GetValueOrDefault(x.ApproverId) : null)) is { } ap ? $"{ap.Name} ({ap.Code})" : "", x.Amount)).ToList(),
                valid, updateCode, Action: "New"));
            if (!valid) continue;
            var ordered = levels.OrderBy(x => x.Level).ToList();
            if (updateCode is { } uc)
            {
                strategies[^1] = strategies[^1] with { Action = unchanged ? "No change" : "Update" };
                // keep the saved line (and combination) of the strategy
                var savedKey = new RoutingKey { BusinessId = current[0].BusinessId, OuId = current[0].OuId, PrgId = current[0].PrgId, DocType = current[0].DocType, Budget = current[0].Budget, LineId = current[0].LineId };
                plans.Add(new Plan(savedKey, ordered, uc, current, unchanged));
            }
            else plans.Add(new Plan(first.Key, ordered));
        }

        var result = new RoutingUploadResultDto(rows.Count, plans.Count, strategies.Count(x => !x.Valid),
            strategies, errors.OrderBy(e => e.Row).ThenBy(e => e.Column).ToList(), []);
        return (result, plans);
    }

    /// <summary>Accepts a code, "code - name" (template format) or the exact name.</summary>
    private static long? Resolve(string? text, IReadOnlyDictionary<long, string> map, string column, int row, Action<int, string, string> err,
        bool mandatory, string? notFound = null)
    {
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0) { if (mandatory) err(row, column, $"{column} is mandatory."); return null; }
        var dash = t.IndexOf(" - ", StringComparison.Ordinal);
        var head = dash > 0 ? t[..dash].Trim() : t;
        if (long.TryParse(head, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) && map.ContainsKey(code)) return code;
        var byName = map.Where(x => string.Equals(x.Value.Trim(), t, StringComparison.OrdinalIgnoreCase)).Select(x => x.Key).ToList();
        if (byName.Count == 1) return byName[0];
        err(row, column, byName.Count > 1 ? $"'{t}' matches more than one {column.ToLowerInvariant()} – use the code from the template list." : notFound ?? $"{column} '{t}' not found.");
        return null;
    }

    private static int? ResolveBudget(string? text, int row, Action<int, string, string> err)
    {
        const string col = "Budgeted / Unbudgeted";
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0) { err(row, col, "Budgeted / Unbudgeted is mandatory."); return null; }
        var dash = t.IndexOf(" - ", StringComparison.Ordinal);
        var head = (dash > 0 ? t[..dash] : t).Trim();
        if (int.TryParse(head, out var v) && BudgetNames.ContainsKey(v)) return v;
        var key = new string(t.ToLowerInvariant().Where(char.IsLetter).ToArray());
        int? r = key switch { "budgeted" => 1, "nonbudgeted" or "unbudgeted" => 2, "notapplied" or "na" => 3, _ => null };
        if (r is null) err(row, col, $"'{t}' – use Budgeted, Non-Budgeted or Not Applied.");
        return r;
    }

    /// <summary>Employee code, e-mail or "code - name".</summary>
    private static long? ResolveApprover(string? text, Ref r, IReadOnlyDictionary<long, Approver>? saved, int row, Action<int, string, string> err)
    {
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0) { err(row, "Approver", "Approver is mandatory."); return null; }
        var dash = t.IndexOf(" - ", StringComparison.Ordinal);
        var head = (dash > 0 ? t[..dash] : t).Trim();
        var all = saved is null ? r.Approvers.Values.ToList() : r.Approvers.Values.Concat(saved.Values).DistinctBy(a => a.Id).ToList();
        var hit = all.Where(a => string.Equals(a.Code.Trim(), head, StringComparison.OrdinalIgnoreCase)
                                             || (head.Contains('@') && string.Equals(a.Email.Trim(), head, StringComparison.OrdinalIgnoreCase))).ToList();
        // The same code twice, or a code that Excel has changed: the name decides, and first of all the saved strategy.
        var name = dash > 0 ? t[(dash + 3)..].Trim() : string.Empty;
        if (hit.Count != 1 && name.Length > 0)
        {
            var named = (hit.Count == 0 ? all : hit).Where(a => string.Equals(a.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count > 0) hit = named;
        }
        if (hit.Count > 1 && saved is not null && hit.Where(a => saved.ContainsKey(a.Id)).ToList() is { Count: 1 } own) hit = own;
        if (hit.Count == 1) return hit[0].Id;
        err(row, "Approver", hit.Count > 1 ? $"'{t}' matches more than one user." : $"Approver '{t}' not found, inactive or not marked as an approver.");
        return null;
    }
}
