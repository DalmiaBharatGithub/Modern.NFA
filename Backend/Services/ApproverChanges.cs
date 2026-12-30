using System.Data;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// Changes an approver makes in the re-approve window (Proposal, Description and Payback). Only fields that were sent and really differ are
/// written; value, document type, plan, operating units and department never change here because the approval route depends on them.
/// </summary>
internal sealed class ApproverChanges
{
    private static readonly Dictionary<string, string> Labels = new()
    {
        ["mfgTitle"] = "Title", ["mfgSubject"] = "Subject", ["mfgLinkdoc"] = "Linked proposal", ["mfgBudget"] = "Budget details",
        ["mfgObjective"] = "Objective", ["mfgBusinesschal"] = "Business challenge", ["mfgProposal"] = "Proposal", ["mfgReqapproval"] = "Required approval",
        ["mfgConsequences"] = "In-tangible benefits", ["mfgDescription"] = "Description", ["mfgPriceIncrease"] = "Price increase",
        ["mfgTotal_Gain"] = "Gain", ["mfgExpencetype_Gain"] = "Gain type", ["mfgTerm_Gain"] = "Gain term", ["mfgCapexROI_Gain"] = "ROI",
        ["mfgClinker_Gain"] = "Clinker gain", ["mfgCement_Gain"] = "Cement gain",
    };

    private readonly List<(string Field, string Value)> _fields = [];
    private string? _title, _linked;

    /// <summary>Names of the changed fields for the activity log.</summary>
    public IReadOnlyList<string> Names { get; private set; } = [];

    public static ApproverChanges Between(NfaQueries.Master m, IEnumerable<(string Field, string Value)> stored, NfaSaveRequest r)
    {
        var old = new Dictionary<string, string>();
        foreach (var (f, v) in stored) old[f] = v;
        EnsureSame(m, old.GetValueOrDefault("mfgCost"), r.Cost);
        var c = new ApproverChanges();
        foreach (var (field, value) in NfaFieldMap.ToFields(r))
        {
            if (value is null || !Labels.ContainsKey(field)) continue;            // not sent = not changed
            old.TryGetValue(field, out var was);
            if (field is "mfgTitle" or "mfgSubject") was ??= m.ProposalText;
            var now = PlainText.Clean(value).Trim();
            var number = field is "mfgPriceIncrease" || field.EndsWith("_Gain", StringComparison.Ordinal);
            var same = number ? NfaFieldMap.ParseCost(was) == NfaFieldMap.ParseCost(now) : PlainText.Clean(was).Trim() == now;
            if (!same) c._fields.Add((field, now));
        }
        string? Changed(string f) => c._fields.Where(x => x.Field == f).Select(x => x.Value).FirstOrDefault();
        c._title = Changed("mfgTitle") ?? Changed("mfgSubject");
        c._linked = Changed("mfgLinkdoc");
        if (c._title is { Length: 0 or > 150 }) throw new BadRequestException("Please fill the proposal title (150 characters or fewer) and try again.");
        c.Names = c._fields.Select(x => Labels[x.Field]).Where(n => n != "Subject" || !c._fields.Any(f => f.Field == "mfgTitle")).ToList();
        return c;
    }

    /// <summary>
    /// The value of an NFA never changes after submission: the approvers were chosen for it and may have approved it already.
    /// Returns the stored text; a different value in the request is refused instead of being ignored silently.
    /// </summary>
    public static async Task<string> FixedCostAsync(NfaQueries queries, NfaQueries.Master m, string? sent, CancellationToken ct)
    {
        var field = (await queries.FieldsAsync(m.DocumentNo, ct)).Where(f => f.Field == "mfgCost").Select(f => f.Value).LastOrDefault();
        var stored = string.IsNullOrWhiteSpace(field) ? m.Cost.ToString(System.Globalization.CultureInfo.InvariantCulture) : field;
        EnsureSame(m, stored, sent);
        return stored;
    }

    private static void EnsureSame(NfaQueries.Master m, string? stored, string? sent)
    {
        if (string.IsNullOrWhiteSpace(sent)) return;
        var value = NfaFieldMap.ParseCost(sent);
        if (value != m.Cost && value != NfaFieldMap.ParseCost(stored))
            throw new BusinessRuleException($"The NFA value ({m.Cost:0.##} Lacs) cannot be changed after submission. Please create a new NFA for another value.");
    }

    public async Task ApplyAsync(IDbSession s, string doc, CancellationToken ct)
    {
        foreach (var (field, value) in _fields)
        {
            await s.ExecuteAsync("DELETE FROM NFA_DOCUMENT_TRN WHERE NDT_DOCUMENT_NUMBER = @Doc AND NDT_FIELD = @F", new { Doc = doc, F = field }, ct: ct);
            if (value.Length > 0)
                await s.ExecuteAsync("INSERT INTO NFA_DOCUMENT_TRN (NDT_DOCUMENT_NUMBER, NDT_FIELD, NDT_FIELD_VALUE) VALUES (@Doc, @F, @V)",
                    new DbParams().Add("Doc", doc).Add("F", field).Add("V", value, DbType.AnsiString, -1), ct: ct);
        }
        if (_title is null && _linked is null) return;
        await s.ExecuteAsync(
            "UPDATE NFA_DOCUMENT_MASTER SET NDM_PROPOSAL_TEXT = ISNULL(@Title, NDM_PROPOSAL_TEXT), " +
            "NDM_REF_PRPOPOSAL = ISNULL(@Linked, NDM_REF_PRPOPOSAL), NDM_CH_DATE = GETDATE() WHERE NDM_DOCUMENT_NO = @Doc",
            new DbParams().Add("Title", _title, DbType.AnsiString, 150).Add("Linked", _linked, DbType.AnsiString, 200).Add("Doc", doc), ct: ct);
    }
}
