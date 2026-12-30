namespace NFA.Api.DTOs;

/// <summary>
/// DTOs for Release Strategy Allocation (Administration): allocate a release strategy (NFA_ROUTING.NR_CODE) to a
/// user in NFA_USER_RELEASE_PLANS. Part 1 of the release-strategy validation. The allocation is keyed by
/// (document type, budget, user); the stored NURP_CODE equals the chosen strategy's NR_CODE (direct match).
/// </summary>

/// <summary>Search filter for release strategies (NFA_ROUTING), one row per strategy code.</summary>
public sealed record ReleasePlanStrategyQuery(int BusinessId, int OuId, int? PrgId, int? DocType, int? Budget);

/// <summary>One release strategy (grouped by NR_CODE) with its combination and approver-level count.</summary>
public sealed record ReleasePlanStrategyRow(
    long Code, int BusinessId, string Business, int OuId, string Ou, int PrgId, string Prg,
    int DocType, string DocTypeName, int Budget, string BudgetName, int Levels);

/// <summary>An approver level inside a strategy (for the "View Approvers" cross-check button).</summary>
public sealed record ReleasePlanApproverRow(int Level, long ApproverId, string Code, string Name, string Email, decimal? DoaAmount);

/// <summary>A user found by name / e-mail / code, for allocation.</summary>
public sealed record ReleasePlanUserRow(long UserId, string Code, string Name, string Email, string Business, string Ou, string Prg);

/// <summary>An existing active allocation in NFA_USER_RELEASE_PLANS. Problem: why an NFA does not use it. Note: it is for another department, which is allowed.</summary>
public sealed record ReleasePlanAllocationRow(
    long Id, long Code, int DocType, string DocTypeName, int Budget, string BudgetName,
    long UserId, string UserName, string UserCode, string CreatedOn, string CreatedBy, string? Problem = null, string? Note = null);

/// <summary>A user who has the strategy. FromAllocation: allocated on the Release Allocation screen; FromUserMaster: Release Strategy ID in User Maintenance. Problem and Note as in <see cref="ReleasePlanAllocationRow"/>.</summary>
public sealed record ReleasePlanMemberRow(
    long UserId, string Code, string Name, string Email, string Ou, string Prg, bool Active, bool FromAllocation, bool FromUserMaster,
    string AllocatedOn, string AllocatedBy, string? Problem = null, string? Note = null);

/// <summary>An active user of the strategy's operating unit without this strategy. OwnUnit: false = another unit, the strategy's unit is given by Operating unit access.
/// PresentCode: strategy the user has now for the same document type and budget; an allocation replaces it.</summary>
public sealed record ReleasePlanCandidateRow(long UserId, string Code, string Name, string Email, string Ou, string Prg, bool OwnUnit, long? PresentCode);

/// <summary>Allocate a strategy to a user. Document type and budget are taken from the strategy (NR_CODE) itself.</summary>
public sealed record ReleasePlanAllocateRequest(long Code, long UserId);
