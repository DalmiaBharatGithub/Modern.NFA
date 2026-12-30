using NFA.Api.DTOs;
using NFA.Api.Models;

namespace NFA.Api.Interfaces;

/// <summary>
/// Release Strategy Allocation administration (NFA_USER_RELEASE_PLANS). Lets an administrator allocate a
/// release strategy (NFA_ROUTING.NR_CODE) to a user for a (document type, budget) combination. Part 1 of the
/// mandatory release-strategy validation.
/// </summary>
public interface IReleasePlanAdminService
{
    /// <summary>Release strategies (NFA_ROUTING) matching the filter, one row per strategy code.</summary>
    Task<IReadOnlyList<ReleasePlanStrategyRow>> SearchStrategiesAsync(ReleasePlanStrategyQuery query, CancellationToken ct);

    /// <summary>Approver levels of one strategy (NR_CODE) — for the "View Approvers" cross-check.</summary>
    Task<IReadOnlyList<ReleasePlanApproverRow>> StrategyApproversAsync(long code, CancellationToken ct);

    /// <summary>Active users matching the search text (name / e-mail / code).</summary>
    Task<IReadOnlyList<ReleasePlanUserRow>> SearchUsersAsync(string? text, CancellationToken ct, int? onlyOu = null);

    /// <summary>Active allocations; when userId &gt; 0, only that user's.</summary>
    Task<IReadOnlyList<ReleasePlanAllocationRow>> AllocationsAsync(long userId, CancellationToken ct);

    /// <summary>
    /// Allocate a strategy to a user. The document type and budget come from the strategy itself, so the stored
    /// NURP_CODE always resolves back to a real NR_CODE. Any previous active allocation for the same
    /// (document type, budget, user) is superseded (no duplicate active rows). Returns a status message.
    /// </summary>
    Task<string> AllocateAsync(CurrentUser by, long code, long userId, CancellationToken ct);

    /// <summary>Users who have the strategy, one row per user.</summary>
    Task<IReadOnlyList<ReleasePlanMemberRow>> MembersAsync(long code, CancellationToken ct);

    /// <summary>Active users of the strategy's operating unit (own unit or Operating unit access) who do not have the strategy.</summary>
    Task<IReadOnlyList<ReleasePlanCandidateRow>> CandidatesAsync(long code, CancellationToken ct);

    /// <summary>Take the strategy away from a user: the allocation, and the Release Strategy ID in User Maintenance when it is this strategy.</summary>
    Task<string> RemoveMemberAsync(CurrentUser by, long code, long userId, CancellationToken ct);

    /// <summary>Deactivate an allocation (NURP_ACTIVE = 2). Returns a status message.</summary>
    Task<string> DeallocateAsync(CurrentUser by, long id, CancellationToken ct);
}
