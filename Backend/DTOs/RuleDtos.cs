namespace NFA.Api.DTOs;

/// <summary>One submenu, or button of NFA Approval, of a rule. Parent = entry that includes this one; Protected = only an ADMIN user can select it.</summary>
public sealed record RuleItemDto(string Component, string Target, string Label, string? Parent = null, bool Button = false, bool Protected = false);

/// <summary>Rule of NFA_RULE_MASTER. Type SYSTEM = rules 1-11; Locked = security rule that only an ADMIN user can change; ItemsEditable = its menus can be changed;
/// Selectable = the only entries that have an effect in this rule (null = all).</summary>
/// <param name="Assignable">Rules 1-4 and custom rules are given to user types and users; rules 5-11 apply to everybody.</param>
/// <param name="UserTypes">NFA_USER_TYPE codes the rule is given to.</param>
/// <param name="Users">Number of users the rule is given to directly.</param>
public sealed record RuleDto(int Id, string Code, string Name, string Description, string Type, bool Locked, int Active, bool ItemsEditable, int Users, IReadOnlyList<RuleItemDto> Items, IReadOnlyList<string>? Selectable = null,
    bool Assignable = true, IReadOnlyList<int>? UserTypes = null);

/// <summary>A rule on the card "Applied rules" of one user.</summary>
/// <param name="Applied">The rule applies to the user now.</param>
/// <param name="Source">Where it comes from: "User type Approver", "This user", "Release strategy or NFA", "SME Initiator = Yes", "All users"; empty when it does not apply.</param>
/// <param name="CanChange">It can be added or removed here; Note explains why not.</param>
public sealed record UserRuleDto(int Id, string Code, string Name, string Description, string Type, bool Applied, string Source, bool CanChange, string Note);

/// <summary>All menus of the website with their submenus and the buttons of NFA Approval.</summary>
public sealed record RuleMenuDto(string Target, string Label, IReadOnlyList<RuleItemDto> Submenus);
public sealed record RuleCatalogDto(IReadOnlyList<RuleMenuDto> Menus);

/// <summary>ACCESS_MGMT_TABLE entry. Flags 1 = yes, 2 = no. Scope 1 = the user's own documents of the unit, 2 = all documents of the unit.</summary>
public sealed record AccessEntryDto(int OuId, string OuName, int Scope, int Dashboard, int FindNfa, int Report, int ActivityLog, int AdminAccess, int Active);

/// <param name="AllUnits">ADMIN / universal approver: sees every unit whatever the entries say (Rule 6).</param>
/// <param name="Mdm">Member of the MDM group – only then Administration access has an effect (Rule 11).</param>
public sealed record UserAccessDto(long UserId, string Name, string UnitName, bool AllUnits, bool Mdm, IReadOnlyList<AccessEntryDto> Entries);

/// <summary>Saved template. Shared = published by an ADMIN for all users; CanEdit = the signed-in user may overwrite or delete it.</summary>
public sealed record TemplateDto(long Id, string Screen, string Name, string Content, bool Shared, bool CanEdit, string Owner);

/// <summary>One value of NFA_USER_MASTER that is not in its master table.</summary>
/// <param name="Field">business | lines | ou | prg | designation</param>
/// <param name="Blocking">false = only a difference to the reference key; the user can still sign in and be routed.</param>
public sealed record UserMasterMismatchDto(string Field, string Column, string Reference, string Value, bool Blocking, string Problem, string? Hr4uValue = null, int Suggested = 0);
public sealed record UserMasterReviewRowDto(long UserId, long UserCode, string Name, string Email, bool Active, int OuId, IReadOnlyList<UserMasterMismatchDto> Mismatches);
public sealed record UserMasterReviewDto(int Checked, IReadOnlyList<UserMasterReviewRowDto> Rows);

/// <summary>Users with their rules. Rule 0 = user type Admin or Super User (everything).</summary>
public sealed record RuleAllocationsDto(IReadOnlyList<RuleOptionsDto> Rules, IReadOnlyList<RuleAllocationDto> Rows);
/// <param name="Options">Menus, submenus and buttons of the rule as text.</param>
public sealed record RuleOptionsDto(int Id, string Name, string Options);
/// <param name="ByAdmin">true = given to this user by an administrator; false = by default (user type, role or flag).</param>
public sealed record RuleAllocationDto(long UserId, long UserCode, string Name, string Email, string OuName, string Department, string UserType, int RuleId, bool ByAdmin, string Detail);
