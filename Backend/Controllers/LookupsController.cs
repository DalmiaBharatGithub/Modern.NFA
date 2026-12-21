using Microsoft.AspNetCore.Mvc;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Controllers;

/// <summary>Drop-down data. One endpoint per list.</summary>
[Route("api/lookups")]
[ProducesResponseType(typeof(ApiResponse<IReadOnlyList<OptionDto>>), StatusCodes.Status200OK)]
public sealed class LookupsController(ILookupService lookups, IMasterDataService masters) : BaseApiController
{
    /// <summary>Document types for a screen (screen = legacy page id) or, without screen, all active types (optionally of one NFA type).</summary>
    [HttpGet("document-types")]
    public async Task<IActionResult> DocumentTypes([FromQuery] string? screen, [FromQuery] int? groupCode, [FromQuery] int? categoryCode, [FromQuery] int? nfaType, CancellationToken ct) =>
        Envelope(await lookups.DocumentTypesAsync(screen, groupCode, categoryCode ?? nfaType, ct));

    [HttpGet("budget-plans")]
    public IActionResult BudgetPlans() => Envelope(lookups.BudgetPlans());

    [HttpGet("budget-types")]
    public async Task<IActionResult> BudgetTypes(CancellationToken ct) => Envelope(await lookups.BudgetTypesAsync(ct));

    [HttpGet("operating-units")]
    public async Task<IActionResult> OperatingUnits([FromQuery] int? businessId, CancellationToken ct) => Envelope(await lookups.OperatingUnitsAsync(businessId, ct));

    /// <summary>OUs that have a release strategy for the document type / budget / department (mstrSQL.getOU_BYVAL).</summary>
    [HttpGet("operating-units/by-release-strategy")]
    public async Task<IActionResult> OperatingUnitsByRule([FromQuery] int docType, [FromQuery] int budget, [FromQuery] int department, CancellationToken ct) =>
        Envelope(await lookups.OperatingUnitsByRuleAsync(docType, budget, department, ct));

    [HttpGet("departments")]
    public async Task<IActionResult> Departments(CancellationToken ct) => Envelope(await lookups.DepartmentsAsync(ct));

    [HttpGet("financial-years")]
    public async Task<IActionResult> FinancialYears(CancellationToken ct) => Envelope(await lookups.FinancialYearsAsync(ct));

    [HttpGet("nfa-types")]
    public async Task<IActionResult> NfaTypes(CancellationToken ct) => Envelope(await lookups.NfaTypesAsync(ct));

    [HttpGet("document-statuses")]
    public async Task<IActionResult> Statuses(CancellationToken ct) => Envelope(await lookups.StatusesAsync(ct));

    /// <summary>Approved NFAs for the given OU in the current + previous financial year, for the Linked Proposal picker.</summary>
    [HttpGet("approved-proposals")]
    public async Task<IActionResult> ApprovedProposals([FromQuery] int ou, CancellationToken ct) => Envelope(await lookups.ApprovedProposalsAsync(ou, ct));

    /// <summary>Users (kind: CRT creators, APV approvers, CBI collaboration initiators, CBR reviewers).</summary>
    [HttpGet("users")]
    public async Task<IActionResult> Users([FromQuery] string? search, [FromQuery] string? kind, CancellationToken ct) =>
        Envelope(await lookups.UsersAsync(search, kind, ct));

    [HttpGet("businesses")]
    public async Task<IActionResult> Businesses(CancellationToken ct) => Envelope(await lookups.BusinessesAsync(ct));

    [HttpGet("user-types")]
    public async Task<IActionResult> UserTypes(CancellationToken ct) => Envelope(await lookups.UserTypesAsync(ct));

    /// <summary>Designations with their status (active 1 / inactive 2). New assignments may only use active ones.</summary>
    [HttpGet("designations")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<MasterOptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Designations(CancellationToken ct) => Envelope(await masters.DesignationOptionsAsync(ct));

    /// <summary>Lines of an operating unit with their status (active 1 / inactive 2).</summary>
    [HttpGet("lines")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<MasterOptionDto>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Lines([FromQuery] int? ouId, CancellationToken ct) => Envelope(await masters.LineOptionsAsync(ouId, ct));
}
