using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Models;
using NFA.Api.Services;
using NFA.Api.Services.Scheduler;
using Xunit;

namespace NFA.Api.Tests;

/// <summary>Submenus and NFA Approval buttons in rules, groups and individual settings.</summary>
public class MenuPermissionTests
{
    private static Dictionary<(string, string), int> Ind(params (string f, int v)[] x) => x.ToDictionary(k => (k.f, PermissionRules.AccessType), k => k.v);
    private static Dictionary<string, IReadOnlySet<string>> Items(string rule, params string[] forms) =>
        new(RuleCodes.DefaultItems, StringComparer.OrdinalIgnoreCase) { [rule] = new HashSet<string>(forms, StringComparer.OrdinalIgnoreCase) };
    private static Dictionary<string, string> Rule(params string[] forms) => forms.ToDictionary(f => f, _ => "Plant team");

    [Fact] public void Every_entry_is_listed_once_and_buttons_belong_to_nfa_approval()
    {
        Assert.Equal(MenuCatalog.Entries.Count(), MenuCatalog.Menus.Sum(m => m.Entries.Count));
        Assert.All(MenuCatalog.Menus.Where(m => m.Label != "NFA Approval"), m => Assert.DoesNotContain(m.Entries, e => e.Button));
        Assert.All(MenuCatalog.Entries, e => Assert.True(e.Form.Length <= 50));                     // NRI_TARGET, NFA_FORM_NAME
        Assert.All(MenuCatalog.Entries.Where(e => !e.Button), e => Assert.Contains(e.Form, Forms.Menu));
    }

    [Fact] public void Approver_has_all_buttons_except_sme_until_something_else_is_set()
    {
        var f = new AccessFacts { UserActive = true, IsApprover = true };
        foreach (var b in ApprovalButtons.All) Assert.Equal(b.Form != ApprovalButtons.Sme, PermissionRules.CanAccess(f, b.Form));
    }

    [Fact] public void Rule2_with_buttons_gives_only_the_listed_ones_and_others_need_a_rule_or_a_grant()
    {
        var items = Items(RuleCodes.NfaApproval, Forms.Approval, ApprovalButtons.Approve, ApprovalButtons.Return);
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, IsApprover = true, RuleItems = items }, ApprovalButtons.Approve));
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = true, IsApprover = true, RuleItems = items }, ApprovalButtons.Reject));
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, RuleItems = items, RuleGrants = Rule(ApprovalButtons.Reject) }, ApprovalButtons.Reject));
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, RuleItems = items, Individual = Ind((ApprovalButtons.Reject, 1)) }, ApprovalButtons.Reject));
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, RuleItems = items, RulesOff = new HashSet<string> { RuleCodes.NfaApproval } }, ApprovalButtons.Reject));
    }

    [Fact] public void An_admin_has_every_button()
    {
        // ADMIN and Super User: a denial has no effect, and the SME button needs no rule.
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, IsAdminType = true, Individual = Ind((ApprovalButtons.Reject, 2)) }, ApprovalButtons.Reject));
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, IsAdminType = true }, ApprovalButtons.Sme));
    }

    [Fact] public void Submenu_follows_its_parent_until_it_has_its_own_setting()
    {
        var mdm = new AccessFacts { UserActive = true, IsMdm = true, AdministrationGranted = true };
        Assert.True(PermissionRules.CanAccess(mdm, Forms.Scheduler));
        var denied = new AccessFacts { UserActive = true, IsMdm = true, AdministrationGranted = true, Individual = Ind((Forms.Scheduler, 2)) };
        Assert.False(PermissionRules.CanAccess(denied, Forms.Scheduler));
        Assert.True(PermissionRules.CanAccess(denied, Forms.Users));
        var parentDenied = new AccessFacts { UserActive = true, IsMdm = true, AdministrationGranted = true, Individual = Ind((Forms.Users, 2)) };
        Assert.False(PermissionRules.CanAccess(parentDenied, Forms.Authorisation));
    }

    [Fact] public void A_custom_rule_can_give_one_master_table_but_not_the_others()
    {
        var f = new AccessFacts { UserActive = true, RuleGrants = Rule(Forms.MasterTable("lines")) };
        Assert.True(PermissionRules.CanAccess(f, Forms.MasterTable("lines")));
        Assert.False(PermissionRules.CanAccess(f, Forms.MasterTable("business")));
        Assert.False(PermissionRules.CanAccess(f, Forms.Masters));
        Assert.All(MasterTableDef.All.Keys, k => Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, RuleGrants = Rule(Forms.Masters) }, Forms.MasterTable(k))));
    }

    [Fact] public void Rule10_and_rule11_can_protect_other_menus()
    {
        var f = new AccessFacts { UserActive = true, Individual = Ind((Forms.Reports, 1)), RuleItems = Items(RuleCodes.MasterMaintenance, Forms.Masters, Forms.Reports) };
        Assert.False(PermissionRules.CanAccess(f, Forms.Reports));
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, IsAdminType = true, RuleItems = f.RuleItems }, Forms.Reports));
    }

    [Fact] public void Rule4_gives_every_selected_menu_to_smes() =>
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, SmeFlag = true, RuleItems = Items(RuleCodes.SmeReview, Forms.SmeReview, Forms.Logs) }, Forms.Logs));

    [Fact] public void Rule5_can_be_taken_off_one_page()
    {
        var ctx = new LogUserContextDto(2, 0, 0, 17, 108, "FY27") { RulesOff = new HashSet<string> { $"{RuleCodes.OwnDocuments}:{AccessArea.Report}" } };
        Assert.DoesNotContain("NDM_USER_ID", OuAccess.Clause(1, ctx, 4, AccessArea.Report, new DbParams()));
        Assert.Contains("NDM_USER_ID", OuAccess.Clause(1, ctx, 4, AccessArea.FindNfa, new DbParams()));
        Assert.Contains("NDM_USER_ID", OuAccess.Clause(1, ctx, 4, AccessArea.Dashboard, new DbParams()));
    }
}

/// <summary>Progress shown on the Scheduler screen.</summary>
public class JobProgressTests
{
    private static JobRun Run() => new(1, "HR4U", "TEST", [("A", "Read"), ("A", "Save"), ("B", "Send")]);

    [Fact] public async Task Steps_count_and_percent()
    {
        var run = Run();
        JobProgress.Attach(run);
        run.BeginTask("A");
        await Task.Yield();
        Assert.Equal("RUNNING", run.View().Steps[0].Status);
        JobProgress.Step("Save");
        JobProgress.Count(5, 10);
        var v = run.View();
        Assert.Equal(("DONE", "RUNNING", 50), (v.Steps[0].Status, v.Steps[1].Status, v.Steps[1].Percent));
        Assert.Equal("5 of 10", v.Steps[1].Message);
        Assert.Equal(50, v.Percent);
        run.EndTask("A", true, "Saved");
        run.BeginTask("B");
        run.EndTask("B", false, "No server");
        run.Complete(false, "x");
        v = run.View();
        Assert.Equal(("FAILED", "FAILED", "No server"), (v.Status, v.Steps[2].Status, v.Steps[2].Message));
        JobProgress.Attach(null);
        JobProgress.Step("Save");   // outside a job: nothing happens
    }

    [Fact] public void Steps_that_were_not_needed_are_skipped()
    {
        var run = Run();
        run.BeginTask("A"); run.EndTask("A", true, "Nothing to save"); run.BeginTask("B"); run.EndTask("B", true, "ok"); run.Complete(true, "ok");
        var v = run.View();
        Assert.Equal(("SKIPPED", 100, "Nothing to save"), (v.Steps[1].Status, v.Percent, v.Steps[0].Message));
    }

    [Fact] public void A_job_does_not_run_twice_at_the_same_time()
    {
        var t = new JobRunTracker();
        var first = t.TryStart(1, Run)!;
        Assert.Null(t.TryStart(1, Run));
        first.Complete(true, "");
        Assert.NotNull(t.TryStart(1, Run));
    }

    [Fact] public void Every_task_has_steps_and_a_unique_key()
    {
        Assert.All(SchedulerTasks.All, t => Assert.NotEmpty(t.Steps));
        Assert.Equal(SchedulerTasks.All.Count, SchedulerTasks.All.Select(t => t.Key).Distinct().Count());
    }
}
