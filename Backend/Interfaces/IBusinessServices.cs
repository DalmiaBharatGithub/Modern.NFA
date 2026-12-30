using NFA.Api.DTOs;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Interfaces;

public interface IUserDirectory
{
    Task<UserProfileDto?> FindByLoginOrEmailAsync(string loginOrEmail, CancellationToken ct);
    /// <summary>Adds the job of the employee (dbo.employee_master.job).</summary>
    Task<UserProfileDto> WithJobAsync(UserProfileDto user, CancellationToken ct) => Task.FromResult(user);
    Task<UserProfileDto?> FindByIdAsync(long userId, CancellationToken ct);
    Task<PermissionDto> GetPermissionsAsync(long userId, string formId, CancellationToken ct);
    Task<bool> HasAccessAsync(CurrentUser user, string formId, CancellationToken ct);
    Task<IReadOnlyList<string>> AccessibleFormsAsync(long userId, IEnumerable<string> formIds, CancellationToken ct);
    Task<NFA.Api.Services.AccessFacts> AccessFactsAsync(long userId, CancellationToken ct);
}

public interface ILookupService
{
    Task<IReadOnlyList<OptionDto>> DocumentTypesAsync(string? screen, int? groupCode, int? nfaType, CancellationToken ct);
    IReadOnlyList<OptionDto> BudgetPlans();
    Task<IReadOnlyList<OptionDto>> BudgetTypesAsync(CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> OperatingUnitsAsync(int? businessId, CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> OperatingUnitsByRuleAsync(int docType, int budget, int department, CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> DepartmentsAsync(CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> FinancialYearsAsync(CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> NfaTypesAsync(CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> StatusesAsync(CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> UsersAsync(string? search, string? kind, CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> BusinessesAsync(CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> UserTypesAsync(CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> DesignationsAsync(CancellationToken ct);
    Task<IReadOnlyList<LinkedProposalDto>> ApprovedProposalsAsync(int ou, CancellationToken ct);
}

public interface IMenuService
{
    Task<IReadOnlyList<MenuGroupDto>> GetMenuAsync(CurrentUser user, CancellationToken ct);
}

public interface IDashboardService
{
    Task<DashboardSummaryDto> SummaryAsync(CurrentUser user, CancellationToken ct);
    Task<IReadOnlyList<PendingByTypeDto>> PendingByTypeAsync(CurrentUser user, CancellationToken ct);
    Task<IReadOnlyList<PendingTaskDto>> PendingTasksAsync(CurrentUser user, CancellationToken ct);
    Task<IReadOnlyList<NfaListItemDto>> RecentAsync(CurrentUser user, CancellationToken ct);
    Task<IReadOnlyList<TrendPointDto>> TrendAsync(CurrentUser user, CancellationToken ct);
}

public interface INfaDocumentService
{
    Task<IReadOnlyList<NfaListItemDto>> MyDocumentsAsync(CurrentUser user, string screen, int? nfaType, bool custom, CancellationToken ct);
    /// <summary>Open returns of a document: the question addressed to the user and the approvers it can be sent back to.</summary>
    Task<ReturnChainDto> ReturnChainAsync(CurrentUser user, string documentNo, CancellationToken ct);
    Task<NfaDetailDto> DetailsAsync(CurrentUser user, string documentNo, CancellationToken ct);
    Task<SaveResultDto> SaveDraftAsync(CurrentUser user, NfaSaveRequest request, CancellationToken ct);
    Task<SaveResultDto> SubmitAsync(CurrentUser user, string documentNo, NfaSaveRequest request, CancellationToken ct);
    Task<SaveResultDto> ResubmitAsync(CurrentUser user, string documentNo, NfaResubmitRequest request, CancellationToken ct);
    Task<string> RemoveAsync(CurrentUser user, string documentNo, CancellationToken ct);
    Task<IReadOnlyList<ApprovalLevelDto>> ApprovalsAsync(string documentNo, CancellationToken ct);
    Task<IReadOnlyList<ApprovalLevelDto>> RoutingPreviewAsync(CurrentUser user, RoutingPreviewQuery query, CancellationToken ct);
    Task<RoutingInfoDto> RoutingInfoAsync(CurrentUser user, RoutingPreviewQuery query, CancellationToken ct);

    /// <summary>Envelope action for "release strategy present, however not allocated": mail the MDM team / admins to allocate it.</summary>
    Task<string> RequestAllocationAsync(CurrentUser user, long strategyId, int docType, int budget, CancellationToken ct);
    Task<IReadOnlyList<ThreadDto>> ClarificationsAsync(string documentNo, CancellationToken ct);
    Task<IReadOnlyList<ThreadDto>> CollaborationsAsync(string documentNo, CancellationToken ct);
    /// <summary>Return Log of a document in the order it happened (Clarification tab).</summary>
    Task<IReadOnlyList<ReturnLogDto>> ReturnLogAsync(string documentNo, CancellationToken ct);
    /// <summary>Workflow audit events + return-entry history for the Activity Log tab.</summary>
    Task<DocumentActivityDto> ActivityAsync(string documentNo, CancellationToken ct);
    /// <summary>Send a reminder e-mail to the approver currently holding the document and record it in the activity log.</summary>
    Task RemindAsync(CurrentUser user, string documentNo, long approverId, CancellationToken ct);
    Task<IReadOnlyList<CandidateDto>> CustomApproverCandidatesAsync(CurrentUser user, CancellationToken ct);
    Task SaveCustomApproversAsync(CurrentUser user, string? documentNo, IReadOnlyList<CustomApproverItem> approvers, CancellationToken ct);
    Task<ReportDto> ReportAsync(string documentNo, CancellationToken ct);
    Task<bool> CanReadAsync(CurrentUser user, string documentNo, CancellationToken ct);
}

public interface IAttachmentService
{
    Task<IReadOnlyList<AttachmentDto>> ListAsync(CurrentUser user, string? documentNo, CancellationToken ct);
    Task<AttachmentDto> UploadAsync(CurrentUser user, IFormFile file, string description, string? documentNo, int kind, CancellationToken ct);
    Task<(byte[] Content, string ContentType, string FileName)> DownloadAsync(CurrentUser user, long id, CancellationToken ct);
    Task DeleteAsync(CurrentUser user, long id, CancellationToken ct);
    Task DiscardPendingAsync(CurrentUser user, CancellationToken ct);
}

public interface IApprovalService
{
    Task<IReadOnlyList<ApprovalItemDto>> SearchAsync(CurrentUser user, ApprovalSearchQuery query, CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> ReturnUsersAsync(CurrentUser user, long nfaId, CancellationToken ct);
    Task<string> ApproveAsync(CurrentUser user, long nfaId, ApprovalActionRequest request, CancellationToken ct);
    /// <summary>Answer of an approver to whom the document was returned: optional changes, reply text and the receiver in the return chain.</summary>
    Task<string> ReApproveAsync(CurrentUser user, long nfaId, ReApproveRequest request, CancellationToken ct);
    Task<string> ReturnAsync(CurrentUser user, long nfaId, ApprovalActionRequest request, CancellationToken ct);
    Task<string> RejectAsync(CurrentUser user, long nfaId, ApprovalActionRequest request, CancellationToken ct);
    Task<IReadOnlyList<CandidateDto>> ForwardCandidatesAsync(CurrentUser user, string? documentNo, CancellationToken ct);
    Task<string> ForwardAsync(CurrentUser user, long nfaId, ForwardRequest request, CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> CollaboratorsAsync(CurrentUser user, int? business, int? ou, string kind, CancellationToken ct);
    Task<string> CollaborateAsync(CurrentUser user, CollaborationRequest request, CancellationToken ct);
    Task<VendorAddressDto> GetVendorAddressAsync(string documentNo, CancellationToken ct);
    Task<string> UpdateVendorAddressAsync(CurrentUser user, string documentNo, VendorAddressPayload payload, CancellationToken ct);
}

public interface IPeerReviewService
{
    Task<IReadOnlyList<PeerReviewDto>> MineAsync(CurrentUser user, PeerReviewQuery query, CancellationToken ct);
    Task<CanReplyDto> CanReplyAsync(CurrentUser user, string documentNo, int questionId, CancellationToken ct);
    Task<string> ReplyAsync(CurrentUser user, string documentNo, int questionId, string comment, CancellationToken ct);
}

public interface INfaLogService
{
    Task<LogUserContextDto> UserContextAsync(CurrentUser user, CancellationToken ct);
    Task<IReadOnlyList<LogRowDto>> SearchAsync(CurrentUser user, LogSearchRequest request, CancellationToken ct);
    Task<IReadOnlyList<OptionDto>> MyUnitsAsync(CurrentUser user, NFA.Api.Services.AccessArea area, CancellationToken ct);
    Task<IReadOnlyList<ReportStageDto>> StagesAsync(CurrentUser user, IReadOnlyList<long> documentNos, CancellationToken ct);
    Task<IReadOnlyList<ActivityLogRowDto>> ActivityLogAsync(CurrentUser user, ActivityLogFilter filter, CancellationToken ct);
}

public interface IUserAdminService
{
    Task<IReadOnlyList<UserMasterDto>> ListAsync(CancellationToken ct);
    Task<UserMasterDto> GetAsync(long userId, CancellationToken ct);
    Task<UserMasterDto> CreateAsync(CurrentUser by, UserMasterRequest request, CancellationToken ct);
    Task<UserMasterDto> UpdateAsync(CurrentUser by, long userId, UserMasterRequest request, CancellationToken ct);
    Task<IReadOnlyList<UserAuthorisationDto>> AuthorisationsAsync(long userId, CancellationToken ct);
    Task<IReadOnlyList<UserAuthorisationDto>> SaveAuthorisationsAsync(CurrentUser by, long userId, IReadOnlyList<UserAuthorisationItem> items, CancellationToken ct);
    Task<ApproverFlagsDto> GetApproverFlagsAsync(long userId, CancellationToken ct);
    Task<ApproverFlagsDto> SaveApproverFlagsAsync(CurrentUser by, long userId, ApproverFlagsDto flags, CancellationToken ct);
    Task SetCredentialAsync(CurrentUser by, long userId, SetCredentialRequest request, CancellationToken ct);
}

/// <summary>Master Maintenance – designations (enable / disable) and lines per OU.</summary>
public interface IMasterDataService
{
    Task<IReadOnlyList<DesignationDto>> DesignationsAsync(CancellationToken ct);
    Task SetDesignationActiveAsync(CurrentUser by, int code, int active, CancellationToken ct);
    Task<IReadOnlyList<LineDto>> LinesAsync(int? ouId, CancellationToken ct);
    Task<LineDto> CreateLineAsync(CurrentUser by, LineRequest request, CancellationToken ct);
    Task<LineDto> UpdateLineAsync(CurrentUser by, int code, LineRequest request, CancellationToken ct);
    Task<IReadOnlyList<MasterOptionDto>> DesignationOptionsAsync(CancellationToken ct);
    Task<IReadOnlyList<MasterOptionDto>> LineOptionsAsync(int? ouId, CancellationToken ct);
}

/// <summary>Rule Management: built-in rules 1-11 and custom rules (menus, submenus, SME button → users).</summary>
public interface IRuleAdminService
{
    /// <summary>Active users with their rules, by default or allocated by an administrator, and the options of each rule.</summary>
    Task<RuleAllocationsDto> AllocationsAsync(CancellationToken ct);
    Task<IReadOnlyList<RuleDto>> ListAsync(CancellationToken ct);
    Task<RuleCatalogDto> CatalogAsync(CancellationToken ct);
    Task<RuleDto> CreateAsync(CurrentUser by, RuleRequest request, CancellationToken ct);
    Task<RuleDto> UpdateAsync(CurrentUser by, int id, RuleRequest request, CancellationToken ct);
    Task DeleteAsync(CurrentUser by, int id, CancellationToken ct);
    Task<IReadOnlyList<GroupMemberDto>> UsersAsync(int id, CancellationToken ct);
    /// <summary>All rules with the ones that apply to the user (card "Applied rules").</summary>
    Task<IReadOnlyList<UserRuleDto>> UserRulesAsync(long userId, CancellationToken ct);
    Task<IReadOnlyList<UserRuleDto>> SetUserRuleAsync(CurrentUser by, long userId, int ruleId, bool applied, CancellationToken ct);
    /// <summary>Replaces the users of rule 1-4 or a custom rule; returns the names of users whose individual "Deny" still wins over the rule.</summary>
    Task<IReadOnlyList<string>> SetUsersAsync(CurrentUser by, int id, IReadOnlyCollection<long> userIds, CancellationToken ct);
}

/// <summary>ACCESS_MGMT_TABLE: Operating Unit access per user.</summary>
public interface IAccessAdminService
{
    Task<UserAccessDto> GetAsync(long userId, CancellationToken ct);
    Task<UserAccessDto> SaveAsync(CurrentUser by, long userId, IReadOnlyList<AccessEntryItem> entries, CancellationToken ct);
}

/// <summary>Saved templates: personal, or published by an ADMIN for all users (read-only for them).</summary>
public interface ITemplateService
{
    Task<IReadOnlyList<TemplateDto>> ListAsync(CurrentUser user, string screen, CancellationToken ct);
    Task<TemplateDto> SaveAsync(CurrentUser user, TemplateRequest request, CancellationToken ct);
    Task DeleteAsync(CurrentUser user, long id, CancellationToken ct);
}

/// <summary>Compares NFA_USER_MASTER with its master tables (after an HR4U sync) and saves corrections.</summary>
public interface IUserMasterReviewService
{
    Task<UserMasterReviewDto> ReviewAsync(CancellationToken ct);
    Task CorrectAsync(CurrentUser by, long userId, UserMasterCorrectionRequest request, CancellationToken ct);
}

/// <summary>User groups, members and group form allocation.</summary>
public interface IGroupAdminService
{
    Task<IReadOnlyList<GroupDto>> ListAsync(CancellationToken ct);
    Task<GroupDto> CreateAsync(CurrentUser by, GroupRequest request, CancellationToken ct);
    Task<GroupDto> UpdateAsync(CurrentUser by, int code, GroupRequest request, CancellationToken ct);
    Task<IReadOnlyList<GroupMemberDto>> MembersAsync(int code, CancellationToken ct);
    Task SetMembersAsync(CurrentUser by, int code, IReadOnlyCollection<long> userIds, CancellationToken ct);
    Task<IReadOnlyList<GroupFormDto>> FormsAsync(int code, CancellationToken ct);
    Task SetFormsAsync(CurrentUser by, int code, IReadOnlyCollection<string> forms, CancellationToken ct);
}

/// <summary>Release strategy rules: search, create, edit, copy, logs, Excel template / upload.</summary>
public interface IReleaseStrategyService
{
    Task<RoutingDto?> SearchAsync(RoutingKey key, CancellationToken ct);
    /// <summary>All active strategies of a business + OU (optionally narrowed), one row per level.</summary>
    Task<IReadOnlyList<RoutingListRowDto>> ListAsync(RoutingListQuery query, CancellationToken ct);
    Task<IReadOnlyList<RoutingApproverDto>> ApproversAsync(int ouId, CancellationToken ct);
    /// <summary>Change-approver popup: validate an e-mail and return the eligible approver for the OU (null when not an approver of this OU).</summary>
    Task<RoutingApproverDto?> ResolveApproverByEmailAsync(int ouId, string email, CancellationToken ct);
    Task<long> CreateAsync(CurrentUser by, RoutingKey key, IReadOnlyList<RoutingLevelItem> levels, string? note, CancellationToken ct);
    /// <param name="changeDocuments">Administrator: the change of approvers is carried into running NFAs of this strategy.</param>
    Task<string> UpdateAsync(CurrentUser by, long routingId, IReadOnlyList<RoutingLevelItem> levels, bool changeDocuments, CancellationToken ct);
    Task<long> CopyAsync(CurrentUser by, RoutingCopyRequest request, CancellationToken ct);
    Task<RoutingHistoryDto> HistoryAsync(long routingId, CancellationToken ct);
    Task<RoutingTemplateDataDto> TemplateDataAsync(CancellationToken ct);
    Task<RoutingUploadResultDto> ValidateUploadAsync(IReadOnlyList<RoutingUploadRow> rows, CancellationToken ct);
    Task<RoutingUploadResultDto> CommitUploadAsync(CurrentUser by, IReadOnlyList<RoutingUploadRow> rows, CancellationToken ct);
}

public interface IRoutingAdminService
{
    Task<RoutingDto?> SearchAsync(RoutingKey key, CancellationToken ct);
    Task<RoutingCreatedDto> CreateAsync(CurrentUser by, RoutingCreateRequest request, CancellationToken ct);
    Task DeleteAsync(CurrentUser by, long routingId, CancellationToken ct);
    /// <param name="units">null = all operating units.</param>
    Task<IReadOnlyList<SwitchApproverDto>> SwitchApproversAsync(IReadOnlySet<int>? units, CancellationToken ct);
    /// <param name="units">null = all operating units.</param>
    Task<SwitchOptionsDto> SwitchOptionsAsync(bool administrator, IReadOnlySet<int>? units, CancellationToken ct);
    /// <summary>Switch approver step 1: routing levels (SQL-1) and documents (SQL-2) of the approver, for row selection.</summary>
    Task<RestructurePreviewDto> PreviewRestructureAsync(RestructureRequest request, CancellationToken ct);
    /// <summary>Switch approver step 2: applies swap / add after / add before / remove to the selected routing levels and documents.</summary>
    Task<string> ApplyRestructureAsync(CurrentUser by, RestructureApplyRequest request, CancellationToken ct);
    /// <summary>Approver levels of one submitted NFA (number, or running number).</summary>
    Task<NfaApproversDto> NfaApproversAsync(string documentNo, CancellationToken ct);
    /// <summary>Changes the approver of one level that is pending or not reached yet.</summary>
    Task<string> SwitchNfaApproverAsync(CurrentUser by, NfaApproverSwitchRequest request, CancellationToken ct);
}

/// <summary>Mail queue (NFA_MAIL_TEMPLATES + CREATE_MAIL_TASK → NFA_COMMUNICATION), same as legacy mailClass.createTask.</summary>
/// <summary>Approvers about to separate (employee_master.last_working_date) with documents still pending with them.</summary>
public interface ISeparationService
{
    Task<IReadOnlyList<SeparatingApproverDto>> ListAsync(CancellationToken ct);
    /// <summary>Queue "SEPARATION OF APPROVER" mails for approvers separating within the next 7 days. Returns how many were queued.</summary>
    Task<int> NotifyAsync(CancellationToken ct);
    /// <summary>Find documents stuck on a de-activated approver (NUM_USER_ACTIVE = 0) and alert the plant + central MDM teams. Returns how many documents were alerted.</summary>
    Task<int> NotifyStuckByInactiveApproverAsync(CancellationToken ct);
}

/// <summary>Requirement 4 — advisory validation of a clarification response before submission.</summary>
public interface IClarificationValidationService
{
    Task<ClarificationValidationDto> ValidateAsync(ClarificationValidationRequest request, CancellationToken ct);
}

/// <summary>Requirement 5 — notification bell feed (per-user read/unread over the workflow audit).</summary>
public interface INotificationFeedService
{
    Task<IReadOnlyList<NotificationDto>> FeedAsync(CurrentUser user, int take, bool unreadOnly, CancellationToken ct);
    Task<int> UnreadCountAsync(CurrentUser user, CancellationToken ct);
    Task MarkReadAsync(CurrentUser user, MarkReadRequest request, CancellationToken ct);
}

public interface INotificationService
{
    Task QueueAsync(string action, string documentNo, MailContext context, CancellationToken ct);

    /// <summary>Legacy mstrSQL.createMail_IO – document facts used in mail templates.</summary>
    Task<MailContext> BuildContextAsync(string documentNo, string loginUser, CancellationToken ct);

    /// <summary>
    /// Ad-hoc mail not tied to an NFA document (release strategy, separation). Loads the NMT_ACTION template body,
    /// substitutes {tokens} (and {Recipient}) per recipient, and queues one NFA_COMMUNICATION row each. The Dummy/Actual
    /// recipient override is applied later at dispatch.
    /// </summary>
    Task QueueDirectAsync(string action, string refNo, IReadOnlyList<(string Name, string Mail)> to,
        IReadOnlyList<(string Name, string Mail)> cc, IReadOnlyDictionary<string, string> tokens, CancellationToken ct);

    /// <summary>Mail communication log (NFA_COMMUNICATION) for one NFA document — for the compose "Comm" tab.</summary>
    Task<IReadOnlyList<MailCommunicationDto>> CommunicationsAsync(string documentNo, CancellationToken ct);
}

/// <summary>One queued / sent mail row (NFA_COMMUNICATION) shown in the compose "Comm" tab.</summary>
public sealed record MailCommunicationDto(
    long Code, string Action, string Recipient, string ToCcBcc, string Subject, string Body, string Media, bool Sent);

public sealed record MailContext(
    string ProposalText = "", string NfaDate = "", string Status = "", string Creator = "",
    string PreviousApprovers = "", string ApproveDate = "", string UserComments = "", string ReturnReply = "",
    string PeerComments = "", string LoginUser = "");
