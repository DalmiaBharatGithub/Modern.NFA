namespace NFA.Api.Models;

/// <summary>Release strategy behaviour (appsettings.json → "ReleaseStrategy").</summary>
public sealed class ReleaseStrategyOptions
{
    public const string Section = "ReleaseStrategy";

    /// <summary>
    /// false (default): one release strategy per business / OU / department / document type / budget; the line is stored with it.
    /// true: the line is part of the combination, so the same five values may have one strategy per line.
    /// Switch on only after the database procedure ADD_RELEASE_STRATEGY (document submission) chooses the strategy by line,
    /// otherwise a submitted NFA would receive the approvers of every line.
    /// </summary>
    public bool LineSpecificRouting { get; set; }

    /// <summary>Maximum rows accepted by the Excel upload.</summary>
    public int MaxUploadRows { get; set; } = 5000;

    /// <summary>Most level rows returned by the Business + OU search list (and its Excel download).</summary>
    public int MaxListRows { get; set; } = 5000;

    /// <summary>
    /// true (default): when an administrator edits a saved strategy, approver changes are carried into in-flight documents of this strategy
    /// (NFA_FOR_APPROVAL): an in-place swap re-points pending/not-yet-reached rows to the new approver, and a structural
    /// add / remove inserts / deletes the approver on documents that have not yet reached that level (removal is refused
    /// when the approver is actively pending). Set false to update the matrix only and leave in-flight documents untouched.
    /// </summary>
    public bool PropagateApproverChangesToDocuments { get; set; } = true;
}
