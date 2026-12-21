namespace NFA.Api.DTOs;

/// <summary>Drop-down option. Value is a number for codes or a string for financial years.</summary>
public sealed record OptionDto(object Value, string Label, bool? IsCustom = null);

/// <summary>An approved NFA offered as a linked/reference proposal (current + previous financial year, same OU).</summary>
public sealed record LinkedProposalDto(string DocumentNo, string ProposalText, string Year);

public sealed record MenuItemDto(int Code, string Label, string? Icon, string? Url, string? FormId = null);
public sealed record MenuGroupDto(int Code, string Label, string? Icon, IReadOnlyList<MenuItemDto> Items);

public sealed record MessageDto(string Message);
