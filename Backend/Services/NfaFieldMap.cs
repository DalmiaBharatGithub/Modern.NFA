using System.Globalization;
using NFA.Api.DTOs;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>React form keys ⇄ legacy NFA_DOCUMENT_TRN.NDT_FIELD names (unchanged so existing reports keep working).</summary>
public static class NfaFieldMap
{
    public static IEnumerable<(string Field, string? Value)> ToFields(NfaSaveRequest r)
    {
        yield return ("mfgTitle", r.Title);
        yield return ("mfgCost", NormaliseNumber(r.Cost));
        yield return ("mfgLinkdoc", r.LinkedProposal);
        yield return ("mfgBudget", r.BudgetDetails);
        yield return ("mfgObjective", r.Objective);
        yield return ("mfgBusinesschal", r.BusinessChallenge);
        yield return ("mfgProposal", r.Proposal);
        yield return ("mfgReqapproval", r.RequiredApproval);
        yield return ("mfgConsequences", r.Consequences);
        yield return ("mfgTotal_Gain", r.TotalGain);
        yield return ("mfgExpencetype_Gain", r.GainType);
        yield return ("mfgTerm_Gain", r.GainTerm);
        yield return ("mfgClinker_Gain", r.ClinkerGain);
        yield return ("mfgCement_Gain", r.CementGain);
        yield return ("mfgCapexROI_Gain", r.CapexRoiGain);
        yield return ("mfgTotal_Loss", r.TotalLoss);
        yield return ("mfgExpancetype_Loss", r.LossType);
        yield return ("mfgTerm_Loss", r.LossTerm);
        yield return ("mfgClinker_Loss", r.ClinkerLoss);
        yield return ("mfgCement_Loss", r.CementLoss);
        yield return ("mfgCostreversable_Loss", r.LossReversible);
        yield return ("mfgYTimeline_Loss", r.TimelineYear);
        yield return ("mfgMTimeline_Loss", r.TimelineMonth);
        yield return ("mfgDTimeline_Loss", r.TimelineDays);
        yield return ("mfgCapexROI_Loss", r.CapexRoiLoss);
        yield return ("mfgAttachment_Desc", r.AttachmentDescription);
        yield return ("mfgDescription", r.Description);
        yield return ("mfgSubject", r.Subject);
        yield return ("mfgPriceIncrease", r.PriceIncrease);
        yield return ("selectedOU", r.SelectedOUs.Count > 0 ? string.Join(",", r.SelectedOUs.Distinct()) : null);
        yield return ("selectedPRG", r.Department is > 0 ? r.Department.Value.ToString(CultureInfo.InvariantCulture) : null);
    }

    public static NfaFormDto ToForm(IEnumerable<(string Field, string Value)> rows, string proposalText, decimal cost, int docType, int budget, string linked)
    {
        var f = new NfaFormDto { Subject = proposalText, Title = proposalText, Cost = cost.ToString(CultureInfo.InvariantCulture), DocType = docType.ToString(CultureInfo.InvariantCulture), Budget = budget.ToString(CultureInfo.InvariantCulture), LinkedProposal = linked };
        foreach (var (field, value) in rows)
        {
            switch (field)
            {
                case "mfgTitle": f.Title = value; break;
                case "mfgCost": f.Cost = value; break;
                case "mfgLinkdoc": f.LinkedProposal = value; break;
                case "mfgBudget": f.BudgetDetails = value; break;
                case "mfgObjective": f.Objective = value; break;
                case "mfgBusinesschal": f.BusinessChallenge = value; break;
                case "mfgProposal": f.Proposal = value; break;
                case "mfgReqapproval": f.RequiredApproval = value; break;
                case "mfgConsequences": f.Consequences = value; break;
                case "mfgTotal_Gain": f.TotalGain = value; break;
                case "mfgExpencetype_Gain": f.GainType = value; break;
                case "mfgTerm_Gain": f.GainTerm = value; break;
                case "mfgClinker_Gain": f.ClinkerGain = value; break;
                case "mfgCement_Gain": f.CementGain = value; break;
                case "mfgCapexROI_Gain": f.CapexRoiGain = value; break;
                case "mfgTotal_Loss": f.TotalLoss = value; break;
                case "mfgExpancetype_Loss": f.LossType = value; break;
                case "mfgTerm_Loss": f.LossTerm = value; break;
                case "mfgClinker_Loss": f.ClinkerLoss = value; break;
                case "mfgCement_Loss": f.CementLoss = value; break;
                case "mfgCostreversable_Loss": f.LossReversible = value; break;
                case "mfgYTimeline_Loss": f.TimelineYear = value; break;
                case "mfgMTimeline_Loss": f.TimelineMonth = value; break;
                case "mfgDTimeline_Loss": f.TimelineDays = value; break;
                case "mfgCapexROI_Loss": f.CapexRoiLoss = value; break;
                case "mfgDescription": f.Description = value; break;
                case "mfgSubject": f.Subject = value; break;
                case "mfgPriceIncrease": f.PriceIncrease = value; break;
                case "selectedOU":
                    f.SelectedOUs = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(v => int.TryParse(v, out var i) ? i : 0).Where(i => i > 0).ToList();
                    break;
                case "selectedPRG":
                    f.Department = int.TryParse(value.Split(',')[0], out var d) ? d : null;
                    break;
            }
        }
        return f;
    }

    public static decimal ParseCost(string? cost) =>
        decimal.TryParse((cost ?? string.Empty).Replace(",", string.Empty).Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;

    private static string? NormaliseNumber(string? v) =>
        string.IsNullOrWhiteSpace(v) ? null : ParseCost(v).ToString(CultureInfo.InvariantCulture);
}
