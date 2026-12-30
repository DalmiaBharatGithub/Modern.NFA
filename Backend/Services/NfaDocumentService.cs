using System.Data;
using System.Text;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services;

/// <summary>
/// Compose + commercial NFA (F1311461518131, packingBag, fuelproc, commercialService, CommercialRawMaterial).
/// Save/submit mirrors appService.createNFA_Master / F1311461518131.executeSave, using the unchanged procedures
/// CREATE_NFA_MASTER, UPDATE_NFA_MASTER, CREATE_NFA_FOR_APPROVAL(_DOA/_CS/_FUEL), CREATE_CUSTOM_NFA_FOR_APPROVAL and REMOVE_NFA.
/// All writes of one save run in one SQL transaction (the legacy code had none).
/// </summary>
public sealed class NfaDocumentService(
    IDbExecutor db, NfaQueries queries, ScreenResolver screens, INotificationService mail, IPushNotificationService push,
    IOptions<ApplicationOptions> app, ILogger<NfaDocumentService> logger) : INfaDocumentService
{
    private static readonly string[] CommercialInitialsCs = ["CS", "PB", "CRM"];

    public async Task<IReadOnlyList<NfaListItemDto>> MyDocumentsAsync(CurrentUser user, string screen, int? nfaType, bool custom, CancellationToken ct)
    {
        var s = await screens.ResolveAsync(screen, nfaType, ct);
        // General NFA and Custom NFA share the compose screen but never each other's documents.
        var compose = screen.Equals(Forms.Compose, StringComparison.OrdinalIgnoreCase);
        return await queries.MyDocumentsAsync(user.UserId, s.NfaType, null, ct, custom: compose ? custom : null);
    }

    public async Task<NfaDetailDto> DetailsAsync(CurrentUser user, string documentNo, CancellationToken ct)
    {
        var m = await queries.MasterAsync(documentNo, ct) ?? throw new NotFoundException($"NFA# {documentNo} was not found.");
        if (!await CanReadAsync(user, documentNo, ct)) throw new ForbiddenException("You are not authorised to view this NFA.");
        var fields = await queries.FieldsAsync(documentNo, ct);
        var form = NfaFieldMap.ToForm(fields, m.ProposalText, m.Cost, m.DocType, m.Budget, m.LinkedProposal);
        return new NfaDetailDto(m.DocumentNo, m.Status, m.ReturnFlag, m.DocType, m.DocTypeName, m.CreatedOn, m.CreatedBy,
            m.InitiatorText, m.FinalDeleteDate, form);
    }

    public Task<SaveResultDto> SaveDraftAsync(CurrentUser user, NfaSaveRequest request, CancellationToken ct) =>
        SaveAsync(user, request.DocumentNo, request, submit: false, ct);

    public Task<SaveResultDto> SubmitAsync(CurrentUser user, string documentNo, NfaSaveRequest request, CancellationToken ct) =>
        SaveAsync(user, IsNew(documentNo) ? null : documentNo, request, submit: true, ct);

    private async Task<SaveResultDto> SaveAsync(CurrentUser user, string? documentNo, NfaSaveRequest r, bool submit, CancellationToken ct)
    {
        var screen = await screens.ResolveAsync(r.Screen, null, ct);
        var isCompose = r.Screen.Equals(Forms.Compose, StringComparison.OrdinalIgnoreCase);
        var initials = isCompose || string.IsNullOrWhiteSpace(screen.Initials) ? "NFA" : screen.Initials.Trim();
        var subject = (string.IsNullOrWhiteSpace(r.Subject) ? r.Title : r.Subject)?.Trim() ?? string.Empty;
        var cost = NfaFieldMap.ParseCost(r.Cost);
        Validate(user, r, subject, cost);

        var isCustom = await IsCustomAsync(r.DocType, ct);
        var isDoa = !isCustom && await IsDoaAsync(r.DocType, ct);
        IReadOnlyList<ApprovalLevelDto> expected = [];
        if (submit && !isCustom)
        {
            var preview = await RoutingPreviewAsync(user, new RoutingPreviewQuery
            {
                DocType = r.DocType, Budget = r.Budget, Cost = r.Cost, Screen = r.Screen,
                Ou = r.SelectedOUs.Count > 0 ? string.Join(",", r.SelectedOUs) : null, Prg = r.Department,
            }, ct);
            if (preview.Count == 0) throw new BusinessRuleException("Release strategy not present. " + (await WhyNotUsedAsync(user.UserId, r.DocType, r.Budget, ct) ?? "No release strategy is allocated to you for this document type and budget.") + " Please contact the administrator.");
            expected = preview;

            // The form blocks this as well; the server decides, because the approvers are chosen by their limits.
            if (isDoa && await ResolveStrategyCodeAsync(user.UserId, r.DocType, r.Budget, ct) is { } doaCode
                && await MaxAmountAsync(doaCode, ct) is > 0 and var max && cost > max)
                throw new BusinessRuleException($"The cost is above the highest DoA limit ({max:0.##} Lacs) of this release strategy. The NFA cannot be submitted.");

            // A release strategy that contains any inactive approver is itself unusable for submission; the MDM member
            // must replace the inactive approver in the Release Strategy form first. (Read-only check; TRY_CONVERT-guarded.)
            var gateOus = (r.SelectedOUs.Count > 0 ? r.SelectedOUs : [user.OuId]).Where(i => i > 0).Distinct().Select(i => (long)i).ToList();
            if (gateOus.Count > 0)
            {
                // Only the strategy that is used: another strategy of the same combination does not matter.
                var ip = new DbParams().Add("C", await ResolveStrategyCodeAsync(user.UserId, r.DocType, r.Budget, ct) ?? 0);
                var inactive = await db.QueryAsync(
                    "SELECT TOP(1) LTRIM(RTRIM(U.NUM_USER_NAME)) NM FROM NFA_ROUTING A JOIN NFA_USER_MASTER U ON TRY_CONVERT(bigint, U.NUM_USER_ID) = TRY_CONVERT(bigint, A.NR_APPROVER_ID) " +
                    "WHERE A.NR_ACTIVE = 1 AND A.NR_CODE = @C AND ISNULL(U.NUM_USER_ACTIVE, 0) <> 1 ORDER BY A.NR_LEVEL",
                    rd => rd.Str("NM"), ip, ct: ct);
                if (inactive.Count > 0)
                {
                    // Separated-approver case: the submit is blocked (a new document is not created; an existing
                    // draft is not submitted) and the MDM teams for this OU are alerted to fix the release strategy.
                    await MdmNotify.AlertAsync(db, mail, documentNo ?? "NEW", gateOus[0], inactive[0],
                        documentNo is null ? "Creation" : "Submit",
                        documentNo is null ? "not created (approver separated)" : "not submitted (approver separated)", ct);
                    throw new BusinessRuleException($"This release strategy cannot be used because approver '{inactive[0]}' is inactive. The MDM team has been notified to update the release strategy.");
                }
            }
        }

        // Possible for users that came from HR4U with values that are not in the master tables yet.
        if (user.BusinessId <= 0 || user.OuId <= 0 || user.PrgId <= 0)
            throw new BusinessRuleException("Your business, operating unit or department is not set yet. Please ask the administrator to complete your user in User Maintenance.");

        if (documentNo is not null)
        {
            var existing = await queries.MasterAsync(documentNo, ct) ?? throw new NotFoundException($"NFA# {documentNo} was not found.");
            if (existing.UserId != user.UserId) throw new ForbiddenException("Only the initiator can modify this NFA.");
            if (existing.Status != DocStatus.Draft) throw new ConflictException("This NFA is already in the approval workflow and cannot be modified.");
            // The value is fixed with the first submission, also when a document has the status of a draft again.
            if (cost != existing.Cost && Convert.ToInt32(await db.ExecuteScalarAsync(
                    "SELECT CASE WHEN EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_ACTION_DATE IS NOT NULL) " +
                    "OR EXISTS (SELECT 1 FROM NFA_ACTION_APPROVERS WHERE NAA_DOCUMENT_NO = @Doc) THEN 1 ELSE 0 END", new { Doc = documentNo }, ct: ct) ?? 0) == 1)
                throw new BusinessRuleException($"The NFA value ({existing.Cost:0.##} Lacs) cannot be changed after submission. Please create a new NFA for another value.");
        }

        var docStatus = documentNo is null ? (submit ? SaveMode.NewSubmit : SaveMode.NewDraft) : (submit ? SaveMode.UpdateSubmit : SaveMode.UpdateDraft);
        var savedNo = await db.InTransactionAsync(async s =>
        {
            string no;
            if (documentNo is null)
            {
                var result = Convert.ToString(await s.ExecuteScalarAsync("CREATE_NFA_MASTER", new DbParams()
                    .Add("INITIAL", initials).Add("NDM_PROPOSAL_TEXT", subject).Add("NDM_USER_ID", user.UserId)
                    .Add("NDM_BUSINESS", user.BusinessId).Add("NDM_OU", user.OuId).Add("NDM_PR_GROUP", user.PrgId)
                    .Add("NDM_BUDGET", r.Budget).Add("NDM_DOCUMENT_TYPE", r.DocType).Add("NDM_PROPOSAL_COST", cost)
                    .Add("NDM_DOC_STATUS", docStatus).Add("NDM_REF_PRPOPOSAL", r.LinkedProposal ?? string.Empty)
                    .Add("NDM_CR_LOGIN", user.UserName).Add("NDM_SOU", user.OuName).Add("NDM_SPR_GROUP", user.PrgName)
                    .Add("NDM_GL_FLAG", r.GainFlag), CommandType.StoredProcedure, ct))?.Trim() ?? string.Empty;
                // Legacy: success when the returned value starts with the initials.
                if (!result.StartsWith(initials, StringComparison.OrdinalIgnoreCase))
                    throw new BusinessRuleException("Error encountered creating NFA, try again by changing the subject text or check NFA DB ERROR LOGS for more info.");
                no = result;
            }
            else
            {
                no = documentNo;
                await s.ExecuteAsync("UPDATE_NFA_MASTER", new DbParams()
                    .Add("NDM_DOCUMENT_NO", no).Add("NDM_PROPOSAL_TEXT", subject).Add("NDM_BUDGET", r.Budget)
                    .Add("NDM_DOCUMENT_TYPE", r.DocType).Add("NDM_PROPOSAL_COST", cost).Add("NDM_REF_PRPOPOSAL", r.LinkedProposal ?? string.Empty)
                    .Add("NDM_CH_LOGIN", user.UserName).Add("NDM_GL_FLAG", r.GainFlag), CommandType.StoredProcedure, ct);
            }

            await WriteFieldsAsync(s, no, r, ct);

            // The approval strategy (NFA_FOR_APPROVAL) is built only on Submit — for Custom NFA as well as standard
            // types — so that Save-as-Draft stays a draft and never starts the approval workflow. The chosen custom
            // approvers persist meanwhile in NFA_CUSTOME_ROUTING and are consumed when the draft is submitted.
            if (documentNo is null)
                await s.ExecuteAsync("DELETE FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc", new { Doc = no }, ct: ct);
            if (submit)
            {
                var sid = isCustom ? null : await ResolveStrategyCodeAsync(user.UserId, r.DocType, r.Budget, ct);
                var (department, strategyDepartment) = sid is null ? (0, 0) : await DepartmentsAsync(s, no, sid.Value, ct);
                var otherDepartment = strategyDepartment > 0 && strategyDepartment != department;
                // The procedure looks for the strategy with the department of the document. An allocated strategy may be for another department,
                // so the document has that department while the procedure runs. Nobody sees it: it is all in one transaction.
                if (otherDepartment) await SetDepartmentAsync(s, no, strategyDepartment, ct);
                await CreateReleaseAsync(s, no, docStatus, initials, isCompose, isCustom, isDoa, user.UserName, ct);
                if (otherDepartment) await SetDepartmentAsync(s, no, department, ct);
                // Persist the Release Strategy ID on the document so it reads back from NDM_RELSTR_ID after submission.
                if (sid is not null)
                {
                    await EnsureApproversAsync(s, no, user.UserId, sid.Value, otherDepartment, expected, ct);
                    await s.ExecuteAsync("UPDATE NFA_DOCUMENT_MASTER SET NDM_RELSTR_ID = @Sid WHERE NDM_DOCUMENT_NO = @Doc", new { Sid = sid.Value, Doc = no }, ct: ct);
                }
            }

            // Link uploads made before the NFA number existed (executeSave).
            await s.ExecuteAsync(
                "UPDATE NFA_ATTACHEMENTS SET NA_DOCUMENT_NO = @Doc, NA_TEMP_FLAG = 1 WHERE CR_LOGIN = @Login AND LEN(LTRIM(RTRIM(NA_DOCUMENT_NO))) <= 1 AND NA_TEMP_FLAG = 0",
                new { Doc = no, Login = user.UserName }, ct: ct);

            // Workflow audit (plain English): creation and/or submission.
            if (documentNo is null)
                await WorkflowAudit.LogAsync(s, no, WorkflowAudit.Created, $"Document created by {user.UserName}.",
                    user.UserId, newStatus: submit ? "Submitted" : "Draft", stage: "Creation", ct: ct);
            if (submit)
            {
                await WorkflowAudit.LogAsync(s, no, WorkflowAudit.Submitted, $"Document submitted by {user.UserName} for approval.",
                    user.UserId, prevStatus: "Draft", newStatus: "Under Approval", stage: "Submit", ct: ct);
                await AutoApproveCreatorAsync(s, no, user, ct);
            }
            return no;
        }, ct: ct);

        if (submit)
        {
            await mail.QueueAsync("NFA SUBMIT", savedNo, new MailContext(subject, DateTime.Today.ToString("yyyy-MM-dd"), "Submitted", user.UserName), ct);
            await PushSubmitAsync(user, savedNo, subject, ct);
            logger.LogInformation("NFA {Doc} submitted by {User}", savedNo, user.UserId);
            return new SaveResultDto(savedNo, DocStatus.Submitted, $"NFA submitted successfully, NFA No. : {savedNo}");
        }
        logger.LogInformation("NFA {Doc} saved as draft by {User}", savedNo, user.UserId);
        return new SaveResultDto(savedNo, DocStatus.Draft, $"NFA save as draft, NFA No. : {savedNo}");
    }

    /// <summary>Firebase push after submit: the creator gets a confirmation and the first approver (the one now holding the NFA) gets the request.</summary>
    private async Task PushSubmitAsync(CurrentUser user, string documentNo, string subject, CancellationToken ct)
    {
        if (!push.Enabled) return;
        try
        {
            var approver = Convert.ToInt64(await db.ExecuteScalarAsync(
                "SELECT TOP(1) NFA_APPROVER_ID FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_LEVEL > 0 AND NFA_ACTION_FLAG = 1 ORDER BY NFA_APPROVER_LEVEL",
                new { Doc = documentNo }, ct: ct) ?? 0);
            var text = subject.Length <= 120 ? subject : subject[..117] + "...";
            if (approver > 0 && approver != user.UserId)
                await push.NotifyAsync([approver], $"NFA# {documentNo} awaiting your approval", $"{text} (submitted by {user.UserName}).", "approvals", ct);
            await push.NotifyAsync([user.UserId], $"NFA# {documentNo} submitted", approver > 0 ? "Sent to the first approver." : text, "dashboard", ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { logger.LogError(ex, "Push for submitted NFA {Doc} failed", documentNo); }
    }

    /// <summary>
    /// The creator is also the first approver: level 1 is approved with the submission and the NFA goes to the next approver.
    /// The creator alone can never complete an approval, so a route without anybody else is refused.
    /// </summary>
    internal static async Task AutoApproveCreatorAsync(IDbSession s, string no, CurrentUser creator, CancellationToken ct)
    {
        var rows = await s.QueryAsync(
            "SELECT NFA_ID, NFA_APPROVER_ID, NFA_APPROVER_LEVEL FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_LEVEL > 0 ORDER BY NFA_APPROVER_LEVEL, NFA_ID",
            r => (Id: r.Long("NFA_ID"), Approver: r.Long("NFA_APPROVER_ID"), Level: r.Int("NFA_APPROVER_LEVEL")), new { Doc = no }, ct: ct);
        if (rows.Count == 0 || rows[0].Approver != creator.UserId) return;
        if (rows.All(r => r.Approver == creator.UserId)) throw new BusinessRuleException("You are the only approver of this NFA. Please add another approver, or ask the administrator to correct the release strategy.");

        var next = rows[1];
        await ActionComment(s, "Approve", creator.UserId, "Approved automatically: the creator is the first approver.", no, ct);
        await s.ExecuteAsync(
            "UPDATE NFA_FOR_APPROVAL SET NFA_ACTION_FLAG = 2, NFA_RECEIVE_DATE = ISNULL(NFA_RECEIVE_DATE, GETDATE()), NFA_ACTION_DATE = GETDATE(), NFA_CHANGE_MODE = 0 WHERE NFA_DOCUMENT_NO = @Doc AND NFA_ID = @Id",
            new { Doc = no, rows[0].Id }, ct: ct);
        await s.ExecuteAsync(
            "UPDATE NFA_FOR_APPROVAL SET NFA_ACTION_FLAG = 1, NFA_RECEIVE_DATE = GETDATE(), NFA_ACTION_DATE = NULL, NFA_CHANGE_MODE = 0 WHERE NFA_DOCUMENT_NO = @Doc AND NFA_ID = @Id",
            new { Doc = no, next.Id }, ct: ct);
        await WorkflowAudit.LogAsync(s, no, WorkflowAudit.Approved, $"Level {rows[0].Level} approved automatically: {creator.UserName} is the creator and the first approver.",
            creator.UserId, creator.UserId, next.Approver, prevStatus: "Under Approval", newStatus: "Under Approval", stage: $"L{rows[0].Level} auto-approval", ct: ct);
    }

    /// <summary>
    /// Release procedure selection. Compose page: custom → CREATE_CUSTOM_NFA_FOR_APPROVAL, DOA → _DOA, else CREATE_NFA_FOR_APPROVAL.
    /// Commercial: CS/PB/CRM → _CS, FUEL → _FUEL (non-custom only, as in appService.createNFA_Master).
    /// Note: the legacy compose page's VB operator precedence could run more than one procedure for a new submit; exactly one runs here.
    /// </summary>
    private async Task CreateReleaseAsync(IDbSession s, string no, int docStatus, string initials, bool isCompose, bool isCustom, bool isDoa, string creator, CancellationToken ct)
    {
        string? proc;
        var p = new DbParams().Add("NDM_DOCUMENT_NO", no).Add("SUBMIT_FLAG", docStatus);
        if (isCompose)
        {
            proc = isCustom ? "CREATE_CUSTOM_NFA_FOR_APPROVAL" : isDoa ? "CREATE_NFA_FOR_APPROVAL_DOA" : "CREATE_NFA_FOR_APPROVAL";
            if (isCustom) p.Add("CREATOR_NM", creator);
        }
        else
        {
            var ini = initials.ToUpperInvariant();
            proc = isCustom ? null : CommercialInitialsCs.Contains(ini) ? "CREATE_NFA_FOR_APPROVAL_CS" : ini == "FUEL" ? "CREATE_NFA_FOR_APPROVAL_FUEL" : null;
            if (proc is null) logger.LogWarning("No release procedure mapped for {Doc} (initials {Ini}, custom {Custom}) – legacy behaviour", no, initials, isCustom);
        }
        if (proc is not null) await s.ExecuteScalarAsync(proc, p, CommandType.StoredProcedure, ct);
    }

    private static async Task WriteFieldsAsync(IDbSession s, string no, NfaSaveRequest r, CancellationToken ct)
    {
        await s.ExecuteAsync("DELETE FROM NFA_DOCUMENT_TRN WHERE NDT_DOCUMENT_NUMBER = @Doc", new { Doc = no }, ct: ct);
        foreach (var (field, value) in NfaFieldMap.ToFields(r))
        {
            if (string.IsNullOrEmpty(value)) continue;
            await s.ExecuteAsync("INSERT INTO NFA_DOCUMENT_TRN (NDT_DOCUMENT_NUMBER, NDT_FIELD, NDT_FIELD_VALUE) VALUES (@Doc, @Field, @Value)",
                new DbParams().Add("Doc", no).Add("Field", field).Add("Value", value, DbType.AnsiString, -1), ct: ct);
        }
    }

    public async Task<SaveResultDto> ResubmitAsync(CurrentUser user, string documentNo, NfaResubmitRequest r, CancellationToken ct)
    {
        var m = await queries.MasterAsync(documentNo, ct) ?? throw new NotFoundException($"NFA# {documentNo} was not found.");
        var nfaId = Convert.ToInt64(await db.ExecuteScalarAsync(
            "SELECT TOP(1) NFA_ID FROM NFA_FOR_APPROVAL WHERE NFA_ACTION_FLAG = 1 AND NFA_APPROVER_ID = @Uid AND NFA_DOCUMENT_NO = @Doc",
            new { Uid = user.UserId, Doc = documentNo }, ct: ct) ?? 0);
        if (nfaId <= 0) throw new ConflictException("This NFA is not pending with you for a reply.");
        var reply = ReviewText.Require(r.ReplyText, "reply");
        var subject = (string.IsNullOrWhiteSpace(r.Subject) ? r.Title : r.Subject)?.Trim() ?? m.ProposalText;
        if (m.UserId == user.UserId)
        {
            // The approvers were chosen for this type, plan and cost and stay the same after a return.
            if ((r.DocType > 0 && r.DocType != m.DocType) || (r.Budget > 0 && m.Budget > 0 && r.Budget != m.Budget && !await IsCustomAsync(m.DocType, ct)))
                throw new BusinessRuleException("Document type and plan of a returned NFA cannot be changed, because its approvers depend on them. Please create a new NFA.");
            r.Cost = await ApproverChanges.FixedCostAsync(queries, m, r.Cost, ct);
        }

        var returned = await db.InTransactionAsync(async s =>
        {
            if (m.UserId == user.UserId)
            {
                // Initiator may revise the form while replying (reply_DIVCP posts the page first).
                await s.ExecuteAsync("UPDATE_NFA_MASTER", new DbParams()
                    .Add("NDM_DOCUMENT_NO", documentNo).Add("NDM_PROPOSAL_TEXT", subject).Add("NDM_BUDGET", r.Budget > 0 ? r.Budget : m.Budget)
                    .Add("NDM_DOCUMENT_TYPE", r.DocType > 0 ? r.DocType : m.DocType).Add("NDM_PROPOSAL_COST", m.Cost)
                    .Add("NDM_REF_PRPOPOSAL", r.LinkedProposal ?? m.LinkedProposal).Add("NDM_CH_LOGIN", user.UserName).Add("NDM_GL_FLAG", r.GainFlag),
                    CommandType.StoredProcedure, ct);
                await WriteFieldsAsync(s, documentNo, r, ct);
            }

            // Back to the approver who started the return chain, or to the one the creator chose; the others are bypassed.
            var answer = await ReturnFlow.AnswerAsync(s, documentNo, user, nfaId, reply, r.ResubmitToId, ct);
            await s.ExecuteAsync(
                "UPDATE NFA_ATTACHEMENTS SET NA_TEMP_FLAG = 1, NA_DOCUMENT_NO = @Doc WHERE NA_DOCUMENT_NO = '0' AND NA_TYPE = @Type AND CR_LOGIN = @Login",
                new { Doc = documentNo, Type = AttachmentType.ReplyAttachment, Login = user.UserName }, ct: ct);
            await ReturnLog.AnsweredAsync(s, documentNo, ReturnLog.Resubmit, user.UserId, answer, reply, ct);
            await WorkflowAudit.LogAsync(s, documentNo, WorkflowAudit.Resubmitted, $"Document resubmitted by {user.UserName}{answer.Describe()}",
                user.UserId, user.UserId, answer.Next?.ApproverId,
                prevStatus: "Returned", newStatus: "Under Approval", remarks: reply, stage: "Resubmit", ct: ct);
            return Convert.ToInt32(await s.ExecuteScalarAsync(
                "SELECT COUNT(1) FROM NFA_ACTION_APPROVERS WHERE NAA_ACTIVE IN (1,2) AND NAA_DOCUMENT_NO = @Doc AND NAA_RETURN_TO = @Uid",
                new { Doc = documentNo, Uid = user.UserId }, ct: ct) ?? 0) > 0;
        }, ct: ct);

        if (returned)
        {
            var action = m.Initials.Equals("CC", StringComparison.OrdinalIgnoreCase) ? "CC RETURN REPLY" : "NFA RETURN REPLY";
            await mail.QueueAsync(action, documentNo, new MailContext(subject, m.CreatedOn?.ToString("yyyy-MM-dd") ?? string.Empty, "Replied", m.CreatedBy,
                UserComments: m.InitiatorText, ReturnReply: reply, PeerComments: reply, LoginUser: m.CreatedBy), ct);
            await db.ExecuteAsync("UPDATE NFA_ACTION_APPROVERS SET NAA_ACTIVE = 3, NAA_REPLY = @Reply WHERE NAA_ACTIVE = 2 AND NAA_DOCUMENT_NO = @Doc AND NAA_RETURN_TO = @Uid",
                new DbParams().Add("Reply", reply, DbType.AnsiString, -1).Add("Doc", documentNo).Add("Uid", user.UserId), ct: ct);
        }
        return new SaveResultDto(documentNo, DocStatus.Approved,
            $"Return for NFA# {documentNo} has been submitted successfully, communication has been sent to all receipents.");
    }

    public async Task<string> RemoveAsync(CurrentUser user, string documentNo, CancellationToken ct)
    {
        var m = await queries.MasterAsync(documentNo, ct) ?? throw new NotFoundException($"NFA# {documentNo} was not found.");
        if (m.UserId != user.UserId) throw new ForbiddenException("Only the initiator can delete this NFA.");
        if (m.Status != DocStatus.Draft || m.ReturnFlag > 0) throw new ConflictException("Only draft NFAs can be deleted.");
        await db.ExecuteScalarAsync("REMOVE_NFA", new DbParams().Add("NDM_DOCUMENT_NO", documentNo), CommandType.StoredProcedure, ct);
        return $"NFA# {documentNo} has been deleted successfully";
    }

    public async Task<IReadOnlyList<ApprovalLevelDto>> ApprovalsAsync(string documentNo, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT C.NFA_APPROVER_LEVEL LVL, B.NUM_USER_ID, B.NUM_USER_CODE, B.NUM_USER_NAME, " +
            "(SELECT TOP(1) CAST(X.NFA_RECEIVE_DATE AS VARCHAR(11)) FROM NFA_FOR_APPROVAL X WHERE X.NFA_APPROVER_LEVEL = 0 AND X.NFA_DOCUMENT_NO = C.NFA_DOCUMENT_NO) CR_DATE, " +
            "E.NDS_DESCRIPTION, CAST(C.NFA_RECEIVE_DATE AS VARCHAR(11)) NFA_RECEIVE_DATE, CAST(C.NFA_ACTION_DATE AS VARCHAR(11)) NFA_ACTION_DATE, " +
            "ISNULL(C.NFA_ACTION_FLAG,0) FLAG, ISNULL(C.NFA_CHANGE_MODE,0) CHG, " +
            "CASE WHEN C.NFA_RECEIVE_DATE IS NULL THEN NULL WHEN C.NFA_ACTION_DATE IS NULL THEN DATEDIFF(DAY, C.NFA_RECEIVE_DATE, GETDATE()) ELSE DATEDIFF(DAY, C.NFA_RECEIVE_DATE, C.NFA_ACTION_DATE) END AGE, " +
            // DoA limit for the approver: from the strategy stored on the document, for old documents from the strategy with the same keys.
            "(SELECT MAX(RT.NR_AMOUNT) FROM NFA_ROUTING RT WHERE RT.NR_ACTIVE = 1 AND RT.NR_APPROVER_ID = C.NFA_APPROVER_ID " +
            "   AND (RT.NR_CODE = D.NDM_RELSTR_ID OR (ISNULL(D.NDM_RELSTR_ID, 0) = 0 AND RT.NR_BUSINESS = D.NDM_BUSINESS AND RT.NR_OU = D.NDM_OU AND RT.NR_PRG = D.NDM_PR_GROUP AND RT.NR_DOC_TYPE = D.NDM_DOCUMENT_TYPE AND RT.NR_BUDGET_FLAG = D.NDM_BUDGET))) DOA, " +
            "dbo.GET_APPROVAL_COMMENTS(C.NFA_DOCUMENT_NO, B.NUM_USER_ID) NAC_COMMENTS " +
            "FROM NFA_USER_MASTER B, NFA_FOR_APPROVAL C, NFA_DOCUMENT_STATUS E, NFA_DOCUMENT_MASTER D " +
            "WHERE B.NUM_USER_ID = C.NFA_APPROVER_ID AND ISNULL(C.NFA_ACTION_FLAG,0) = E.NDS_CODE AND D.NDM_DOCUMENT_NO = C.NFA_DOCUMENT_NO AND C.NFA_DOCUMENT_NO = @Doc AND C.NFA_APPROVER_LEVEL > 0 " +
            "ORDER BY C.NFA_APPROVER_LEVEL",
            r => new ApprovalLevelDto(r.Int("LVL"), r.Long("NUM_USER_ID"), r.Str("NUM_USER_CODE"), r.Str("NUM_USER_NAME"), r.DecN("DOA"), r.Str("CR_DATE"),
                r.Str("NDS_DESCRIPTION"), r.StrOrNull("NFA_RECEIVE_DATE"), r.StrOrNull("NFA_ACTION_DATE"), r.Text("NAC_COMMENTS"),
                r.Int("FLAG"), r.Int("CHG"), r.IntN("AGE")),
            new { Doc = documentNo }, ct: ct);

    public async Task<IReadOnlyList<ApprovalLevelDto>> RoutingPreviewAsync(CurrentUser user, RoutingPreviewQuery q, CancellationToken ct)
    {
        if (q.DocType <= 0) return [];
        static ApprovalLevelDto Map(System.Data.Common.DbDataReader r) => new(r.Int("Level"), r.Long("ID"), r.Str("Code"), r.Str("Approver"),
            r.Has("DoaAmount") ? r.Dec("DoaAmount") : null, r.Str("DATE"), "Waiting", null, null, null);

        // Custom CAPEX/OPEX use runtime routing (NFA_CUSTOME_ROUTING); exempt from the static allocation gate.
        if (await IsCustomAsync(q.DocType, ct))
        {
            return await db.QueryAsync(
                "SELECT A.NCR_LEVEL [Level], B.NUM_USER_ID ID, B.NUM_USER_CODE Code, B.NUM_USER_NAME Approver, CAST(GETDATE() AS VARCHAR(11)) [DATE] " +
                "FROM NFA_CUSTOME_ROUTING A, NFA_USER_MASTER B WHERE A.NCR_APPROVER_ID = B.NUM_USER_ID AND A.NCR_DOC_TYPE = @D AND NCR_ACTIVE = 0 AND NCR_CR_LOGIN = @Login ORDER BY A.NCR_LEVEL",
                Map, new { D = q.DocType, Login = user.UserName }, ct: ct);
        }

        // Part 1 — mandatory release-strategy validation. A standard (non-custom) NFA uses the release strategy
        // ALLOCATED to its creator in NFA_USER_RELEASE_PLANS. The resolved NURP_CODE equals NFA_ROUTING.NR_CODE
        // (direct match) and is the ONLY key into NFA_ROUTING: the strategy itself fixes business/OU/PRG/doc-type/
        // budget, so these are NOT re-matched against the creator's own master (cross-OU allocation is honoured).
        // No active allocation (or one whose code has no active routing) yields an empty preview, which the UI
        // reports as "Release strategy not present" and which blocks submit.
        // Draft approvers come from the strategy resolved for the creator's OU/PRG/type/budget (NFA_ROUTING), but ONLY
        // when that EXACT strategy is mapped to the user in NFA_USER_RELEASE_PLANS. No strategy -> "not present"; present
        // but not mapped (or mapped to a different code) -> empty preview, which the UI reports as "not mapped".
        var sid = await ResolveStrategyCodeAsync(user.UserId, q.DocType, q.Budget, ct);
        if (sid is null) return [];
        if (!await IsMappedAsync(user.UserId, sid.Value, ct)) return [];
        var prm = new DbParams().Add("Nurp", sid).Add("U", user.UserId);

        if (await IsDoaAsync(q.DocType, ct))
        {
            // DoA: the allocated strategy is the only key; the cost still selects the approval levels within it.
            prm.Add("Amt", NfaFieldMap.ParseCost(q.Cost));
            return await db.QueryAsync(
                "WITH F AS (SELECT * FROM NFA_ROUTING WHERE NR_CODE = @Nurp AND NR_ACTIVE = 1), " +
                "M AS (SELECT ISNULL(MAX(NR_LEVEL),0) MaxLevel FROM F WHERE NR_APPROVER_ID = @U), " +
                "H AS (SELECT MAX(NR_LEVEL) MaxLevel FROM F WHERE NR_AMOUNT > 0 AND NR_AMOUNT <= (SELECT MIN(NR_AMOUNT) FROM F WHERE NR_AMOUNT >= @Amt)) " +
                "SELECT A.NR_LEVEL [Level], B.NUM_USER_ID ID, B.NUM_USER_CODE Code, B.NUM_USER_NAME Approver, A.NR_AMOUNT DoaAmount, CAST(GETDATE() AS VARCHAR(11)) [DATE] " +
                "FROM F A JOIN NFA_USER_MASTER B ON A.NR_APPROVER_ID = B.NUM_USER_ID CROSS APPLY M CROSS APPLY H " +
                "WHERE A.NR_LEVEL > M.MaxLevel AND (@Amt <= 0 OR (A.NR_ROUTE_TYPE IN ('H','A','S') AND A.NR_LEVEL <= H.MaxLevel) OR (A.NR_ROUTE_TYPE NOT IN ('H','A','S') AND A.NR_AMOUNT <= 999999999999999)) " +
                "ORDER BY A.NR_LEVEL", Map, prm, ct: ct);
        }

        // Standard: approver levels of the allocated strategy above the creator's own level, keyed purely on NR_CODE.
        return await db.QueryAsync(
            "SELECT DISTINCT A.NR_LEVEL [Level], B.NUM_USER_ID ID, B.NUM_USER_CODE Code, B.NUM_USER_NAME Approver, CAST(GETDATE() AS VARCHAR(11)) [DATE] " +
            "FROM NFA_ROUTING A JOIN NFA_USER_MASTER B ON TRY_CONVERT(bigint, A.NR_APPROVER_ID) = B.NUM_USER_ID " +
            "WHERE A.NR_ACTIVE = 1 AND A.NR_CODE = @Nurp AND A.NR_LEVEL > ISNULL((SELECT MAX(NR_LEVEL) FROM NFA_ROUTING WHERE NR_ACTIVE = 1 AND NR_CODE = @Nurp AND NR_APPROVER_ID = @U),0) " +
            "ORDER BY A.NR_LEVEL", Map, prm, ct: ct);
    }

    /// <summary>
    /// Part 1 release-strategy validation. Returns the release-strategy code ALLOCATED to the user for the
    /// (document type, budget) combination in NFA_USER_RELEASE_PLANS. NURP_CODE equals NFA_ROUTING.NR_CODE
    /// (direct match). Returns null when the user has no active allocation — the caller then shows
    /// "Release strategy not present" and the NFA cannot be submitted. Standard (non-custom) NFA only.
    /// </summary>
    /// <summary>
    /// Resolves the Release Strategy ID (NFA_ROUTING.NR_CODE) that applies to this user for a document type and budget,
    /// from the user's business / OU / PRG (same resolution as RoutingInfoAsync). Null when no strategy is maintained
    /// ("Release strategy not present"). This is the value shown on the compose form as the Release Strategy ID.
    /// Several strategies can exist for one combination (copies for other lines): the one allocated to the user is taken.
    /// An allocated strategy may be for another department of the same unit; without an allocation the department must be the same.
    /// </summary>
    private async Task<long?> ResolveStrategyCodeAsync(long userId, int docType, int budget, CancellationToken ct)
    {
        var code = await db.ExecuteScalarAsync(
            "SELECT TOP(1) R.NR_CODE FROM NFA_ROUTING R JOIN NFA_USER_MASTER U ON " + SameUnit +
            "WHERE U.NUM_USER_ID = @U AND TRY_CONVERT(bigint, R.NR_DOC_TYPE) = @D AND TRY_CONVERT(int, R.NR_BUDGET_FLAG) = @Bd AND R.NR_ACTIVE = 1 " +
            $"AND ({SameDepartment} OR {AllocationState.Rank} < 3) ORDER BY {AllocationState.Rank}, CASE WHEN {SameDepartment} THEN 0 ELSE 1 END, R.NR_CODE DESC",
            new DbParams().Add("U", userId).Add("D", docType).Add("Bd", budget), ct: ct);
        return code is null or DBNull ? null : Convert.ToInt64(code);
    }

    /// <summary>True when the exact release-strategy code is mapped to the user in NFA_USER_RELEASE_PLANS (NURP_CODE = code).</summary>
    private async Task<bool> IsMappedAsync(long userId, long code, CancellationToken ct)
    {
        var hit = await db.ExecuteScalarAsync(
            $"SELECT TOP(1) {AllocationState.Rank} RNK FROM NFA_ROUTING R JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = @U WHERE R.NR_CODE = @C AND R.NR_ACTIVE = 1",
            new DbParams().Add("C", code).Add("U", userId), ct: ct);
        return hit is not null and not DBNull && Convert.ToInt32(hit) < 3;
    }

    private const string SameUnit =
        "TRY_CONVERT(bigint, R.NR_BUSINESS) = TRY_CONVERT(bigint, U.NUM_USER_BUSINESS) AND TRY_CONVERT(bigint, R.NR_OU) = TRY_CONVERT(bigint, U.NUM_USER_OU) ";
    private const string SameDepartment = "TRY_CONVERT(bigint, R.NR_PRG) = TRY_CONVERT(bigint, U.NUM_USER_PRG)";

    /// <summary>A strategy is allocated to the user for this type and plan, but cannot be used: the reason. null = nothing is allocated.</summary>
    private async Task<string?> WhyNotUsedAsync(long userId, int docType, int budget, CancellationToken ct)
    {
        var all = (await AllocationState.LoadAsync(db, userId, ct)).Where(a => a.DocType == docType).ToList();
        if (all.FirstOrDefault(a => a.Budget == budget && a.Problem is not null) is { } a) return $"Release strategy {a.Code} is allocated to you, but it is not used: {a.Problem}.";
        return all.Count > 0 && all.All(x => x.Budget != budget && x.Budget is 1 or 2)
            ? $"Release strategy {all[0].Code} is allocated to you for this type, but only for the plan {(all[0].Budget == 1 ? "Budgeted" : "Non-Budgeted")}." : null;
    }

    /// <summary>
    /// The approvers are written by a stored procedure that does not know the allocation. When several strategies exist for the combination of the
    /// creator it can take the wrong one; the NFA is then not submitted, because it would go to other approvers than the form shows.
    /// </summary>
    private static async Task EnsureApproversAsync(IDbSession s, string no, long userId, long code, bool otherDepartment, IReadOnlyList<ApprovalLevelDto> expected, CancellationToken ct)
    {
        var other = Convert.ToInt64(await s.ExecuteScalarAsync(
            "SELECT ISNULL(MAX(R.NR_CODE), 0) FROM NFA_ROUTING R JOIN NFA_ROUTING X ON X.NR_CODE = @C AND X.NR_ACTIVE = 1 AND TRY_CONVERT(bigint, X.NR_BUSINESS) = TRY_CONVERT(bigint, R.NR_BUSINESS) AND TRY_CONVERT(bigint, X.NR_OU) = TRY_CONVERT(bigint, R.NR_OU) " +
            "AND TRY_CONVERT(bigint, X.NR_PRG) = TRY_CONVERT(bigint, R.NR_PRG) AND TRY_CONVERT(bigint, X.NR_DOC_TYPE) = TRY_CONVERT(bigint, R.NR_DOC_TYPE) AND TRY_CONVERT(int, X.NR_BUDGET_FLAG) = TRY_CONVERT(int, R.NR_BUDGET_FLAG) " +
            "WHERE R.NR_ACTIVE = 1 AND R.NR_CODE <> @C", new { C = code }, ct: ct) ?? 0L);
        if (other == 0 && !otherDepartment) return;
        var written = await s.QueryAsync("SELECT NFA_APPROVER_ID FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_LEVEL > 0 AND NFA_APPROVER_ID <> @U ORDER BY NFA_APPROVER_LEVEL",
            r => r.Long("NFA_APPROVER_ID"), new { Doc = no, U = userId }, ct: ct);
        if ((written.Count == 0 && !otherDepartment) || written.SequenceEqual(expected.Select(x => x.Id))) return;
        if (otherDepartment)
            throw new BusinessRuleException($"The NFA was not submitted: release strategy {code} is for another department, and the database did not write its approvers. Please inform the administrator: the stored procedure CREATE_NFA_FOR_APPROVAL has to be checked.");
        else
            throw new BusinessRuleException($"The NFA was not submitted: release strategies {code} and {other} exist for the same unit, department, type and plan, and the database chose other approvers than strategy {code}. Please ask the administrator to deactivate the strategy that is not needed.");
    }

    /// <summary>Department of the document and of the release strategy.</summary>
    private static async Task<(int Document, int Strategy)> DepartmentsAsync(IDbSession s, string no, long code, CancellationToken ct) =>
        (await s.QueryAsync("SELECT TOP(1) ISNULL(TRY_CONVERT(int, D.NDM_PR_GROUP), 0) DP, ISNULL(TRY_CONVERT(int, R.NR_PRG), 0) SP FROM NFA_DOCUMENT_MASTER D JOIN NFA_ROUTING R ON R.NR_CODE = @C AND R.NR_ACTIVE = 1 WHERE D.NDM_DOCUMENT_NO = @Doc",
            r => (r.Int("DP"), r.Int("SP")), new { C = code, Doc = no }, ct: ct)).FirstOrDefault();

    private static Task<int> SetDepartmentAsync(IDbSession s, string no, int department, CancellationToken ct) =>
        s.ExecuteAsync("UPDATE NFA_DOCUMENT_MASTER SET NDM_PR_GROUP = @P WHERE NDM_DOCUMENT_NO = @Doc", new { P = department, Doc = no }, ct: ct);

    private async Task<decimal?> MaxAmountAsync(long code, CancellationToken ct)
    {
        var amt = await db.ExecuteScalarAsync("SELECT MAX(NR_AMOUNT) FROM NFA_ROUTING WHERE NR_CODE = @C AND NR_ACTIVE = 1", new { C = code }, ct: ct);
        return amt is null or DBNull ? null : Convert.ToDecimal(amt);
    }

    public async Task<RoutingInfoDto> RoutingInfoAsync(CurrentUser user, RoutingPreviewQuery q, CancellationToken ct)
    {
        if (q.DocType <= 0) return new RoutingInfoDto(null, null, false);
        var isDoa = await IsDoaAsync(q.DocType, ct);

        // Existing / submitted document: the Release Strategy ID is the one stored on the document (NDM_RELSTR_ID).
        if (!string.IsNullOrWhiteSpace(q.DocumentNo))
        {
            var stored = await db.ExecuteScalarAsync(
                "SELECT TOP(1) NDM_RELSTR_ID FROM NFA_DOCUMENT_MASTER WHERE NDM_DOCUMENT_NO = @Doc", new { Doc = q.DocumentNo.Trim() }, ct: ct);
            var storedId = stored is null or DBNull ? (long?)null : Convert.ToInt64(stored);
            if (storedId is > 0) return new RoutingInfoDto(storedId, await MaxAmountAsync(storedId.Value, ct), isDoa, Allocated: true);
            // A draft opened for edit has no stored id yet — fall through to the draft (allocation) resolution.
        }

        // Draft: the Release Strategy ID is the strategy resolved for the creator's OU/PRG/type/budget. It is shown ONLY
        // when that exact strategy is mapped to the user (NFA_USER_RELEASE_PLANS.NURP_CODE = that code). Present but not
        // mapped returns a BLANK id with Allocated=false, so the UI shows blank + "present, however not mapped to the
        // user". No strategy at all -> blank with Allocated=true -> "not present".
        var combination = await ResolveStrategyCodeAsync(user.UserId, q.DocType, q.Budget, ct);
        if (combination is null) return new RoutingInfoDto(null, null, isDoa, Allocated: true, Reason: await WhyNotUsedAsync(user.UserId, q.DocType, q.Budget, ct));
        if (await IsMappedAsync(user.UserId, combination.Value, ct))
            return new RoutingInfoDto(combination, await MaxAmountAsync(combination.Value, ct), isDoa, Allocated: true);
        return new RoutingInfoDto(null, null, isDoa, Allocated: false, Reason: await WhyNotUsedAsync(user.UserId, q.DocType, q.Budget, ct));
    }

    /// <summary>
    /// Envelope action for "release strategy present, however not allocated": raises a mail request to allocate the
    /// release strategy. TO = the MDM team for the creator's OU (NFA_MDM_MASTER), CC = release-strategy administrators
    /// (users with access to the Routing form) and the creator. Uses the "RELEASE STRATEGY NOT ALLOCATED" template.
    /// </summary>
    public async Task<string> RequestAllocationAsync(CurrentUser user, long strategyId, int docType, int budget, CancellationToken ct)
    {
        // When the UI could not show a code (present-but-not-mapped), resolve the strategy for the creator here.
        if (strategyId <= 0) strategyId = await ResolveStrategyCodeAsync(user.UserId, docType, budget, ct) ?? 0;
        if (strategyId <= 0) throw new BusinessRuleException("No release strategy is resolved for this NFA, so an allocation request cannot be raised.");

        var mdm = await db.QueryAsync(
            "SELECT NMM_EMAIL, NMM_TYPE FROM NFA_MDM_MASTER WHERE ISNULL(NMM_ACTIVE, 0) = 1 AND CHARINDEX('@', ISNULL(NMM_EMAIL, '')) > 0 " +
            "AND ((NMM_TYPE = 0 AND NMM_OU = @Ou) OR NMM_TYPE = 1)",
            r => (Name: r.Int("NMM_TYPE") == 1 ? "Central MDM Team" : "Plant MDM Team", Mail: r.Str("NMM_EMAIL")), new { Ou = user.OuId }, ct: ct);

        var admins = await db.QueryAsync(
            "SELECT DISTINCT LTRIM(RTRIM(U.NUM_USER_NAME)) NM, U.NUM_USER_MAIL ML FROM NFA_USER_MASTER U " +
            "JOIN NFA_USER_GROUP G ON G.NUG_USER_ID = U.NUM_USER_ID JOIN NFA_GROUP_AUTHORISATION A ON A.NGA_GROUP_CODE = G.NUG_GROUP_CODE " +
            "WHERE A.NGA_FORM_ID = @Form AND A.NGA_ACCESS = 1 AND ISNULL(U.NUM_USER_ACTIVE, 0) = 1 AND CHARINDEX('@', ISNULL(U.NUM_USER_MAIL, '')) > 0",
            r => (Name: r.Str("NM"), Mail: r.Str("ML")), new { Form = Forms.Routing }, ct: ct);

        var to = mdm.Select(m => (m.Name, m.Mail)).ToList();
        var cc = admins.Select(a => (a.Name, a.Mail)).ToList();
        if (!string.IsNullOrWhiteSpace(user.Email) && user.Email.Contains('@')) cc.Add((user.UserName, user.Email));
        if (to.Count == 0 && cc.Count == 0)
            throw new BusinessRuleException("No MDM or administrator recipients are configured, so the request could not be sent. Please contact your administrator directly.");

        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["StrategyId"] = strategyId.ToString(),
            ["DocType"] = docType.ToString(),
            ["Budget"] = budget == 1 ? "Budgeted" : budget == 2 ? "Non-Budgeted" : budget.ToString(),
            ["CreatorName"] = user.UserName,
            ["CreatorCode"] = user.UserCode.ToString(),
            ["OU"] = user.OuId.ToString(),
        };
        await mail.QueueDirectAsync("RELEASE STRATEGY NOT ALLOCATED", $"RSNA-{strategyId}", to, cc, tokens, ct);
        return to.Count > 0
            ? "Your request has been sent to the MDM team (administrators in copy) to allocate this release strategy."
            : "Your request has been sent to the administrators to allocate this release strategy.";
    }

    public async Task<IReadOnlyList<ThreadDto>> ClarificationsAsync(string documentNo, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT CONVERT(VARCHAR, A.NAA_DATE, 120) NAA_DATE, B.NUM_USER_NAME, A.NAA_INITIATOR_TEXT, CONVERT(VARCHAR, A.NAA_REPLY_DATE, 120) NAA_REPLY_DATE, " +
            "R.NUM_USER_NAME REP_USER, A.NAA_REPLY FROM NFA_ACTION_APPROVERS A JOIN NFA_USER_MASTER B ON A.NAA_USER_ID = B.NUM_USER_ID " +
            "LEFT JOIN NFA_USER_MASTER R ON A.NAA_RETURN_TO = R.NUM_USER_ID WHERE A.NAA_DOCUMENT_NO = @Doc ORDER BY A.NAA_DATE",
            r => new ThreadDto(r.StrOrNull("NAA_DATE"), r.Str("NUM_USER_NAME"), r.Text("NAA_INITIATOR_TEXT"), r.StrOrNull("NAA_REPLY_DATE"),
                r.StrOrNull("REP_USER"), r.StrOrNull("NAA_REPLY")?.Replace('^', '\'')),
            new { Doc = documentNo }, ct: ct);

    public async Task<IReadOnlyList<ThreadDto>> CollaborationsAsync(string documentNo, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT CONVERT(VARCHAR, A.NPR_INIT_DATE, 120) NPR_INIT_DATE, I.NUM_USER_NAME INIT_USER, A.NPR_INITIATOR_COMMENTS, " +
            "CONVERT(VARCHAR, A.NPR_REVIEW_DATE, 120) NPR_REVIEW_DATE, R.NUM_USER_NAME REV_USER, A.NPR_REVIEWER_COMMENTS " +
            "FROM NFA_PEER_REVIEW A JOIN NFA_USER_MASTER I ON A.NPR_INITIATOR_ID = I.NUM_USER_ID LEFT JOIN NFA_USER_MASTER R ON A.NPR_REVIEWER_ID = R.NUM_USER_ID " +
            "WHERE A.NPR_DOCUMENT_NO = @Doc ORDER BY A.NPR_QEST_ID, R.NUM_USER_NAME",
            r => new ThreadDto(r.StrOrNull("NPR_INIT_DATE"), r.Str("INIT_USER"), r.Text("NPR_INITIATOR_COMMENTS"), r.StrOrNull("NPR_REVIEW_DATE"),
                r.StrOrNull("REV_USER"), r.StrOrNull("NPR_REVIEWER_COMMENTS")?.Replace('^', '\'')),
            new { Doc = documentNo }, ct: ct);

    public async Task<IReadOnlyList<ReturnLogDto>> ReturnLogAsync(string documentNo, CancellationToken ct) =>
        await db.QueryAsync(
            "SELECT L.NRL_ID, L.NRL_CYCLE, L.NRL_ACTION, L.NRL_BY_NAME, L.NRL_TO_NAME, L.NRL_REMARK, L.NRL_INITIAL_NAME, L.NRL_SKIPPED_NAMES, CONVERT(VARCHAR, L.NRL_DATE, 120) NRL_DATE, " +
            "(SELECT MAX(F.NFA_APPROVER_LEVEL) FROM NFA_FOR_APPROVAL F WHERE F.NFA_DOCUMENT_NO = L.NRL_DOCUMENT_NO AND F.NFA_APPROVER_ID = L.NRL_BY) BY_LEVEL " +
            "FROM NFA_RETURN_LOG L WHERE L.NRL_DOCUMENT_NO = @Doc ORDER BY L.NRL_ID",
            r => new ReturnLogDto(r.Long("NRL_ID"), r.Int("NRL_CYCLE"), r.Str("NRL_ACTION"), r.Str("NRL_BY_NAME"), r.IntN("BY_LEVEL"), r.StrOrNull("NRL_TO_NAME"),
                PlainText.FromHtml(r.Text("NRL_REMARK")).Replace('^', '\''), r.StrOrNull("NRL_INITIAL_NAME"), r.StrOrNull("NRL_SKIPPED_NAMES"), r.Str("NRL_DATE")),
            new { Doc = documentNo }, ct: ct);

    public Task<ReturnChainDto> ReturnChainAsync(CurrentUser user, string documentNo, CancellationToken ct) =>
        ReturnFlow.DescribeAsync(db, documentNo, user.UserId, ct);

    public async Task<DocumentActivityDto> ActivityAsync(string documentNo, CancellationToken ct)
    {
        var doc = documentNo.Trim();
        var events = await db.QueryAsync(
            "SELECT NWA_CODE, NWA_EVENT, NWA_DESCRIPTION, NWA_PERFORMED_BY_NAME, NWA_FROM_NAME, NWA_TO_NAME, NWA_PREV_STATUS, " +
            "NWA_NEW_STATUS, NWA_REMARKS, NWA_STAGE, NWA_RETURN_ENTRY_ID, CONVERT(VARCHAR, NWA_DATE, 120) NWA_DATE " +
            "FROM NFA_WORKFLOW_AUDIT WHERE NWA_DOCUMENT_NO = @Doc ORDER BY NWA_CODE DESC",
            r => new WorkflowEventDto(r.Long("NWA_CODE"), r.Str("NWA_EVENT"), r.Text("NWA_DESCRIPTION"), r.StrOrNull("NWA_PERFORMED_BY_NAME"),
                r.StrOrNull("NWA_FROM_NAME"), r.StrOrNull("NWA_TO_NAME"), r.StrOrNull("NWA_PREV_STATUS"), r.StrOrNull("NWA_NEW_STATUS"),
                r.Text("NWA_REMARKS"), r.StrOrNull("NWA_STAGE"), r.Long("NWA_RETURN_ENTRY_ID") is var rid && rid > 0 ? rid : null,
                r.Str("NWA_DATE")),
            new { Doc = doc }, ct: ct);

        var returns = await db.QueryAsync(
            "SELECT A.NAA_CODE, U1.NUM_USER_NAME BY_NAME, U2.NUM_USER_NAME TO_NAME, A.NAA_INITIATOR_TEXT, " +
            "ISNULL(A.NAA_RETURN_STATUS, CASE WHEN ISNULL(A.NAA_ACTIVE,0)=3 THEN 'CLOSED' ELSE 'ACTIVE' END) ST, " +
            "CONVERT(VARCHAR, A.NAA_DATE, 120) CRE, CONVERT(VARCHAR, A.NAA_CLOSED_DATE, 120) CLO, A.NAA_CLOSE_MSG " +
            "FROM NFA_ACTION_APPROVERS A LEFT JOIN NFA_USER_MASTER U1 ON U1.NUM_USER_ID = A.NAA_USER_ID " +
            "LEFT JOIN NFA_USER_MASTER U2 ON U2.NUM_USER_ID = A.NAA_RETURN_TO " +
            "WHERE A.NAA_DOCUMENT_NO = @Doc AND (UPPER(ISNULL(A.NAA_ACTION,'')) LIKE '%RETURN%' OR ISNULL(A.NAA_RETURN_STATUS,'') <> '') " +
            "ORDER BY A.NAA_CODE DESC",
            r => new ReturnEntryDto(r.Long("NAA_CODE"), r.StrOrNull("BY_NAME"), r.StrOrNull("TO_NAME"), r.Text("NAA_INITIATOR_TEXT"),
                r.Str("ST"), r.StrOrNull("CRE"), r.StrOrNull("CLO"), r.StrOrNull("NAA_CLOSE_MSG")),
            new { Doc = doc }, ct: ct);

        return new DocumentActivityDto(events, returns);
    }

    public async Task RemindAsync(CurrentUser user, string documentNo, long approverId, CancellationToken ct)
    {
        var row = await db.QueryFirstOrDefaultAsync(
            "SELECT TOP(1) C.NFA_APPROVER_LEVEL LVL, LTRIM(RTRIM(U.NUM_USER_NAME)) NM, U.NUM_USER_MAIL ML, " +
            "ISNULL(DATEDIFF(DAY, C.NFA_RECEIVE_DATE, GETDATE()),0) AGE " +
            "FROM NFA_FOR_APPROVAL C JOIN NFA_USER_MASTER U ON U.NUM_USER_ID = C.NFA_APPROVER_ID " +
            "WHERE C.NFA_DOCUMENT_NO = @Doc AND C.NFA_APPROVER_ID = @Aid AND C.NFA_ACTION_FLAG = 1 AND C.NFA_APPROVER_LEVEL > 0",
            r => (Lvl: r.Int("LVL"), Name: r.StrOrNull("NM"), Mail: r.StrOrNull("ML"), Age: r.Int("AGE")),
            new { Doc = documentNo, Aid = approverId }, ct: ct);
        if (row.Name is null) throw new ConflictException("A reminder can only be sent to the approver currently holding the document.");
        if (string.IsNullOrWhiteSpace(row.Mail)) throw new ConflictException($"No e-mail address is configured for {row.Name}.");

        var recent = Convert.ToInt32(await db.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM NFA_WORKFLOW_AUDIT WHERE NWA_DOCUMENT_NO = @Doc AND NWA_EVENT = @Event AND NWA_TO_USER = @Aid AND NWA_DATE > DATEADD(HOUR, -1, GETDATE())",
            new { Doc = documentNo, Event = WorkflowAudit.Reminder, Aid = approverId }, ct: ct) ?? 0);
        if (recent > 0) throw new ConflictException($"{row.Name} was reminded less than an hour ago. Please try again later.");

        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DocumentNo"] = documentNo,
            ["Approver"] = row.Name,
            ["SenderName"] = user.UserName,
            ["Days"] = row.Age.ToString(),
            ["Level"] = row.Lvl.ToString(),
        };
        await mail.QueueDirectAsync("APPROVAL REMINDER", documentNo, new[] { (row.Name!, row.Mail!) }, Array.Empty<(string, string)>(), tokens, ct);

        await db.InTransactionAsync(async s =>
        {
            await WorkflowAudit.LogAsync(s, documentNo, WorkflowAudit.Reminder,
                $"Reminder e-mail sent to {row.Name} (level {row.Lvl}) by {user.UserName}; pending {row.Age} day(s).",
                user.UserId, user.UserId, approverId, stage: $"L{row.Lvl}", remarks: "Approval reminder e-mail", ct: ct);
            return true;
        }, ct: ct);
    }

    public async Task<IReadOnlyList<CandidateDto>> CustomApproverCandidatesAsync(CurrentUser user, CancellationToken ct) =>
        await ApproverCandidatesQuery(db, user.BusinessId, user.OuId, user.PrgId, ct);

    internal static async Task<IReadOnlyList<CandidateDto>> ApproverCandidatesQuery(IDbSession db, int business, int ou, int prg, CancellationToken ct) =>
        // mstrSQL.getApprover: same OU/department, unit-universal and universal approvers of the business.
        await db.QueryAsync(
            "SELECT DISTINCT U.NUM_USER_ID, U.NUM_USER_NAME, U.NUM_USER_CODE, ISNULL(D.ND_DESC,'') ND_DESC FROM NFA_USER_MASTER U " +
            "JOIN NFA_USER_TYPE T ON U.NUM_USER_TYPE = T.NUT_CODE LEFT JOIN NFA_DESIGNATION D ON D.ND_CODE = U.NUM_DESIGNATION " +
            "WHERE T.NUT_APPROVER_FLAG > 0 AND U.NUM_USER_ACTIVE = 1 AND U.NUM_USER_BUSINESS = @B AND (" +
            " (U.NUM_USER_OU = @O AND U.NUM_USER_PRG = @P) OR (U.NUM_UNIT_UNIVERSAL_APVR = 1 AND U.NUM_USER_OU = @O) OR U.NUM_UNIVERSAL_APVR = 1) " +
            "ORDER BY U.NUM_USER_NAME",
            r => new CandidateDto(r.Long("NUM_USER_ID"), r.Str("NUM_USER_NAME"), r.Str("NUM_USER_CODE"), r.Str("ND_DESC")),
            new { B = business, O = ou, P = prg }, ct: ct);

    public async Task SaveCustomApproversAsync(CurrentUser user, string? documentNo, IReadOnlyList<CustomApproverItem> approvers, CancellationToken ct)
    {
        if (approvers.Count == 0) throw new BadRequestException("Please select at least one approver and try again.");
        if (approvers.Select(a => a.Lvl).Distinct().Count() != approvers.Count) throw new BadRequestException("Approval levels must be unique.");
        // The creator may be the first approver (approved automatically on submission), never a later one and never the only one.
        var first = approvers.MinBy(a => a.Lvl)!;
        if (approvers.Any(a => a.Id == user.UserId && a != first)) throw new BusinessRuleException("You can only be the first approver of your own NFA.");
        if (first.Id == user.UserId && approvers.Count == 1) throw new BusinessRuleException("Please add another approver: you cannot approve your own NFA alone.");
        if (approvers.Select(a => a.Id).Distinct().Count() != approvers.Count) throw new BadRequestException("An approver can be selected only once.");
        if (documentNo is not null)
        {
            var m = await queries.MasterAsync(documentNo, ct) ?? throw new NotFoundException($"NFA# {documentNo} was not found.");
            if (m.UserId != user.UserId) throw new ForbiddenException("Only the initiator can choose the approvers of this NFA.");
        }
        await db.InTransactionAsync(async s =>
        {
            // btnCreate_Custome_Apvr_Click: pending (NCR_ACTIVE = 0) custom routing of this creator is replaced.
            await s.ExecuteAsync("DELETE FROM NFA_CUSTOME_ROUTING WHERE NCR_ACTIVE = 0 AND NCR_CR_LOGIN = @Login", new { Login = user.UserName }, ct: ct);
            foreach (var a in approvers.OrderBy(a => a.Lvl))
            {
                var n = await s.ExecuteAsync(
                    "INSERT INTO NFA_CUSTOME_ROUTING (NCR_BUSINESS, NCR_OU, NCR_PRG, NCR_DOC_TYPE, NCR_LEVEL, NCR_AMOUNT, NCR_APPROVER_ID, NCR_ACTIVE, NCR_CR_DATE, NCR_CR_LOGIN) " +
                    "SELECT TOP(1) NUM_USER_BUSINESS, NUM_USER_OU, NUM_USER_PRG, @Doc, @Lvl, 0, NUM_USER_ID, 0, GETDATE(), @Login FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Id AND NUM_USER_ACTIVE = 1",
                    new { Doc = a.Doc, Lvl = a.Lvl, Login = user.UserName, Id = a.Id }, ct: ct);
                if (n == 0) throw new BadRequestException($"Approver {a.Id} is not an active user.");
            }
            return true;
        }, ct: ct);
    }

    public async Task<ReportDto> ReportAsync(string documentNo, CancellationToken ct)
    {
        var head = await db.QueryFirstOrDefaultAsync(
            "SELECT A.NDM_DOCUMENT_NO, A.NDM_PROPOSAL_TEXT, A.NDM_DOC_YEAR, A.NDM_PROPOSAL_COST, A.NDM_REF_PRPOPOSAL, C.NB_DESC, D.NOU_OU_DESC, E.DEP_NAME, F.NDT_DESC, " +
            "A.NDM_CR_LOGIN, CONVERT(VARCHAR(11), A.NDM_CR_DATE, 100) NDM_CR_DATE, ISNULL(G.ND_DESC,'') ND_DESC, " +
            "(CASE WHEN A.NDM_BUDGET = 1 THEN 'Budgeted' WHEN A.NDM_BUDGET = 2 THEN 'Unbudgeted' ELSE '' END) NDM_BUDGET_NM " +
            "FROM NFA_DOCUMENT_MASTER A JOIN NFA_BUSINESS C ON A.NDM_BUSINESS = C.NB_CODE JOIN NFA_OPERATING_UNITS D ON A.NDM_OU = D.NOU_CODE " +
            "LEFT JOIN NFA_V_DEPARTMENT E ON A.NDM_PR_GROUP = E.DEP_CODE JOIN NFA_DOCUMENT_TYPE F ON A.NDM_DOCUMENT_TYPE = F.NDT_CODE " +
            "JOIN NFA_USER_MASTER H ON A.NDM_USER_ID = H.NUM_USER_ID LEFT JOIN NFA_DESIGNATION G ON G.ND_CODE = H.NUM_DESIGNATION WHERE A.NDM_DOCUMENT_NO = @Doc",
            r => (Title: r.Text("NDM_PROPOSAL_TEXT"), Sections: new List<string[]>
            {
                new[] { "NFA Number", r.Str("NDM_DOCUMENT_NO") }, new[] { "NFA Type", r.Str("NDT_DESC") },
                new[] { "Cost (Lacs ₹)", r.Dec("NDM_PROPOSAL_COST").ToString("0.00") }, new[] { "Financial Year", r.Str("NDM_DOC_YEAR") },
                new[] { "Budget", r.Str("NDM_BUDGET_NM") }, new[] { "Business", r.Str("NB_DESC") }, new[] { "Operating Unit", r.Str("NOU_OU_DESC") },
                new[] { "Department", r.Str("DEP_NAME") }, new[] { "Linked Proposal", r.Str("NDM_REF_PRPOPOSAL") },
                new[] { "Initiated By", $"{r.Str("NDM_CR_LOGIN")} {(r.Str("ND_DESC").Length > 0 ? "(" + r.Str("ND_DESC") + ")" : "")}".Trim() },
                new[] { "Initiated On", r.Str("NDM_CR_DATE") },
            }), new { Doc = documentNo }, ct: ct);
        if (head.Title is null) throw new NotFoundException($"NFA# {documentNo} was not found.");

        var labels = new Dictionary<string, string>
        {
            ["mfgBudget"] = "Budget Details", ["mfgObjective"] = "Objective", ["mfgBusinesschal"] = "Business Challenge", ["mfgProposal"] = "Proposal",
            ["mfgReqapproval"] = "Approval Required", ["mfgConsequences"] = "Consequences", ["mfgDescription"] = "Description",
            ["mfgPriceIncrease"] = "Price Increase (%)",
        };
        var fields = await queries.FieldsAsync(documentNo, ct);
        var body = new StringBuilder();
        foreach (var (field, value) in fields)
            if (labels.TryGetValue(field, out var label) && !string.IsNullOrWhiteSpace(value))
                body.Append("<h4>").Append(System.Net.WebUtility.HtmlEncode(label)).Append("</h4>").Append("<p>").Append(PlainText.ToHtml(value)).Append("</p>");

        // Raw field map (mfg* keys) so the print preview can render the gain/payback/ROI, in-tangible benefits
        // and attachment-description blocks with their proper labels and lookups on the client.
        var fieldMap = new Dictionary<string, string>();
        foreach (var (field, value) in fields)
            if (!string.IsNullOrWhiteSpace(value)) fieldMap[field] = PlainText.FromHtml(value);
        return new ReportDto(documentNo, head.Title, head.Sections, body.ToString(), fieldMap);
    }

    public async Task<bool> CanReadAsync(CurrentUser user, string documentNo, CancellationToken ct)
    {
        if (user.UserType == app.Value.AdminUserType) return true;
        var v = await db.ExecuteScalarAsync(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM NFA_DOCUMENT_MASTER WHERE NDM_DOCUMENT_NO = @Doc AND NDM_USER_ID = @Uid) " +
            "OR EXISTS (SELECT 1 FROM NFA_FOR_APPROVAL WHERE NFA_DOCUMENT_NO = @Doc AND NFA_APPROVER_ID = @Uid) " +
            "OR EXISTS (SELECT 1 FROM NFA_PEER_REVIEW WHERE NPR_DOCUMENT_NO = @Doc AND (NPR_REVIEWER_ID = @Uid OR NPR_INITIATOR_ID = @Uid)) " +
            "OR EXISTS (SELECT 1 FROM NFA_USER_MASTER WHERE NUM_USER_ID = @Uid AND ISNULL(NUM_UNIVERSAL_APVR,0) = 1) " +
            // A unit universal approver reads the documents of the own Operating Unit only.
            "OR EXISTS (SELECT 1 FROM NFA_USER_MASTER U JOIN NFA_DOCUMENT_MASTER M ON M.NDM_OU = TRY_CONVERT(int, U.NUM_USER_OU) WHERE U.NUM_USER_ID = @Uid AND ISNULL(U.NUM_UNIT_UNIVERSAL_APVR,0) = 1 AND M.NDM_DOCUMENT_NO = @Doc) " +
            // Documents the user finds through an Operating Unit entry with scope "all documents" can also be opened.
            "OR EXISTS (SELECT 1 FROM ACCESS_MGMT_TABLE T JOIN NFA_DOCUMENT_MASTER M ON M.NDM_OU = T.AMT_OU WHERE M.NDM_DOCUMENT_NO = @Doc AND T.AMT_USER_ID = @Uid " +
            "  AND T.AMT_ACTIVE = 1 AND T.AMT_SCOPE = 2 AND (T.AMT_FIND_NFA = 1 OR T.AMT_REPORT = 1 OR T.AMT_DASHBOARD = 1)) " +
            "THEN 1 ELSE 0 END", new { Doc = documentNo, Uid = user.UserId }, ct: ct);
        if (Convert.ToInt32(v ?? 0) == 1) return true;

        // Rule 5 inactive: every document that the lists show can be opened as well.
        var off = await OuAccess.RulesOffAsync(db, ct);
        bool Off(string code, AccessArea area) => off.Contains(code) || off.Contains($"{code}:{area}");
        var areas = new[] { AccessArea.FindNfa, AccessArea.Report, AccessArea.Dashboard }.Where(a => Off(RuleCodes.OwnDocuments, a)).ToList();
        if (areas.Count == 0) return false;
        return areas.Any(a => Off(RuleCodes.UnitAccess, a)) || Convert.ToInt32(await db.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM ACCESS_MGMT_TABLE T JOIN NFA_DOCUMENT_MASTER M ON M.NDM_OU = T.AMT_OU WHERE M.NDM_DOCUMENT_NO = @Doc AND T.AMT_USER_ID = @Uid AND T.AMT_ACTIVE = 1 " +
            $"AND ({string.Join(" OR ", areas.Select(a => $"T.{OuAccess.Column(a)} = 1"))})", new { Doc = documentNo, Uid = user.UserId }, ct: ct) ?? 0) > 0;
    }

    // ---- helpers shared with ApprovalService ----

    internal static async Task<(long NfaId, long ApproverId)?> NextApproverAsync(IDbSession s, string documentNo, CancellationToken ct)
    {
        var row = await s.QueryFirstOrDefaultAsync(
            "SELECT TOP(1) NFA_ID, NFA_APPROVER_ID FROM NFA_FOR_APPROVAL WHERE (NFA_ACTION_FLAG < 1 OR NFA_ACTION_FLAG IS NULL) AND NFA_APPROVER_LEVEL > 0 AND NFA_DOCUMENT_NO = @Doc ORDER BY NFA_APPROVER_LEVEL",
            r => (r.Long("NFA_ID"), r.Long("NFA_APPROVER_ID")), new { Doc = documentNo }, ct: ct);
        return row.Item1 > 0 ? row : null;
    }

    internal static Task ActionComment(IDbSession s, string action, long userId, string comments, string documentNo, CancellationToken ct) =>
        s.ExecuteAsync("INSERT INTO NFA_ACTION_COMMENTS (NAC_ACTION, NAC_USER_ID, NAC_DATE, NAC_COMMENTS, NAC_DOCUMENT_NO) VALUES (@Action, @Uid, GETDATE(), @Comments, @Doc)",
            new DbParams().Add("Action", action).Add("Uid", userId).Add("Comments", comments, DbType.AnsiString, -1).Add("Doc", documentNo), ct: ct);

    private async Task<bool> IsCustomAsync(int docType, CancellationToken ct) =>
        Convert.ToInt32(await db.ExecuteScalarAsync("SELECT COUNT(1) FROM NFA_DOCUMENT_TYPE WHERE NDT_CUSTOM_NFA > 0 AND NDT_CODE = @D", new { D = docType }, ct: ct) ?? 0) > 0;

    private async Task<bool> IsDoaAsync(int docType, CancellationToken ct) =>
        Convert.ToInt32(await db.ExecuteScalarAsync("SELECT COUNT(1) FROM NFA_DOCUMENT_TYPE WHERE NDT_DOA_FLAG > 0 AND NDT_CODE = @D", new { D = docType }, ct: ct) ?? 0) > 0;

    private static bool IsNew(string? documentNo) => string.IsNullOrWhiteSpace(documentNo) || documentNo.Equals("new", StringComparison.OrdinalIgnoreCase);

    private static void Validate(CurrentUser user, NfaSaveRequest r, string subject, decimal cost)
    {
        var errors = new Dictionary<string, string[]>();
        if (subject.Length == 0) errors["subject"] = ["Please fill the proposal title and try again"];
        if (subject.Length > 150) errors["subject"] = ["Proposal title must be 150 characters or fewer."];
        if (r.Budget <= 0) errors["budget"] = ["Budget type selection error and try again"];
        if (r.DocType <= 0) errors["docType"] = ["Please select a document type and try again"];
        if (cost <= 0) errors["cost"] = ["Please provide poposal cost and try again"];
        if (user.OuId <= 0 || user.BusinessId <= 0 || user.PrgId <= 0) errors["user"] = ["Please re-login to the application, OU should not be blank"];
        if (Forms.Commercial.Contains(r.Screen, StringComparer.OrdinalIgnoreCase) && r.SelectedOUs.Count == 0) errors["selectedOUs"] = ["Please check OU and try again"];
        if (errors.Count > 0) throw new BadRequestException(errors.First().Value[0], errors);
    }
}
