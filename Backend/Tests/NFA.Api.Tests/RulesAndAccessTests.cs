using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services;
using Xunit;

namespace NFA.Api.Tests;

/// <summary>Rules 2-4, 8, 10 and 11 of the Rule Management module.</summary>
public class RuleTests
{
    private const string A = PermissionRules.AccessType;
    private static Dictionary<(string, string), int> Ind(params (string f, int v)[] x) => x.ToDictionary(k => (k.f, A), k => k.v);

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]   // 2 = No in this database, although it is greater than 0
    [InlineData(0, false)]
    public void Flag_greater_than_zero_means_yes(int value, bool on) => Assert.Equal(on, PermissionRules.FlagOn(value));

    [Fact] public void Rule2_approver_opens_nfa_approval_even_with_an_old_unticked_box()
    {
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, IsApprover = true, Individual = Ind((Forms.Approval, 2)) }, Forms.Approval));
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = true }, Forms.Approval));
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = false, IsApprover = true }, Forms.Approval));
    }

    [Fact] public void Rule3_sme_button_needs_the_flag_or_a_rule()
    {
        Assert.True(PermissionRules.SmeButton(new AccessFacts { UserActive = true, SmeInitiator = true }));
        Assert.True(PermissionRules.SmeButton(new AccessFacts { UserActive = true, RuleGrants = new Dictionary<string, string> { [RuleCodes.SmeButton] = "SME team" } }));
        Assert.False(PermissionRules.SmeButton(new AccessFacts { UserActive = true, SmeFlag = true }));
    }

    [Fact] public void Rule4_sme_flag_opens_sme_review_only()
    {
        var f = new AccessFacts { UserActive = true, SmeFlag = true };
        Assert.True(PermissionRules.CanAccess(f, Forms.SmeReview));
        Assert.False(PermissionRules.CanAccess(f, Forms.PeerReview));
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = true, Individual = Ind((Forms.PeerReview, 1)) }, Forms.SmeReview));
    }

    [Fact] public void A_review_addressed_to_the_user_can_always_be_opened() =>
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, HasPeerReviews = true, Individual = Ind((Forms.PeerReview, 2)) }, Forms.PeerReview));

    [Fact] public void Rule8_custom_document_is_its_own_permission()
    {
        var f = new AccessFacts { UserActive = true, Individual = Ind((Forms.MfgCapex, 1)) };
        Assert.False(PermissionRules.CanAccess(f, Forms.CustomDocument));
        var viaRule = new AccessFacts { UserActive = true, RuleGrants = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Forms.CustomDocument] = "Plant team" } };
        Assert.True(PermissionRules.CanAccess(viaRule, Forms.CustomDocument));
        Assert.Contains("Plant team", PermissionRules.Explain(viaRule, Forms.CustomDocument));
    }

    [Fact] public void Individual_denial_is_stronger_than_a_custom_rule() =>
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = true, Individual = Ind((Forms.Reports, 2)), RuleGrants = new Dictionary<string, string> { [Forms.Reports] = "R" } }, Forms.Reports));

    [Theory]
    [InlineData("masters")]
    [InlineData("master-lines")]
    public void Rule10_master_maintenance_is_admin_only(string form)
    {
        var mdm = new AccessFacts { UserActive = true, IsMdm = true, AdministrationGranted = true, GroupGrants = new HashSet<string> { form }, Individual = Ind((form, 1)) };
        Assert.False(PermissionRules.CanAccess(mdm, form));
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, IsAdminType = true }, form));
    }

    [Theory]
    [InlineData(false, true, true, false)]    // Administration flag without the MDM group
    [InlineData(true, false, true, false)]    // MDM without the flag in ACCESS_MGMT_TABLE
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]    // inactive user
    public void Rule11_administration_needs_mdm_and_the_access_flag(bool mdm, bool granted, bool active, bool expected)
    {
        var f = new AccessFacts { UserActive = active, IsMdm = mdm, AdministrationGranted = granted, Individual = Ind((Forms.Users, 1)) };
        foreach (var form in Forms.Administration) Assert.Equal(expected, PermissionRules.CanAccess(f, form));
    }
}

/// <summary>Rules 5, 6, 7 and 9: which documents a screen may show.</summary>
public class OuAccessTests
{
    private static LogUserContextDto Ctx(int type = 2, int unit = 0, int universal = 0) => new(type, unit, universal, 17, 108, "FY27");

    [Fact] public void Rule6_admin_and_universal_approver_are_not_restricted()
    {
        Assert.Null(OuAccess.Clause(1, Ctx(type: 4), 4, AccessArea.Report, new DbParams()));
        Assert.Null(OuAccess.Clause(1, Ctx(universal: 1), 4, AccessArea.Dashboard, new DbParams()));
        Assert.NotNull(OuAccess.Clause(1, Ctx(unit: 1), 4, AccessArea.Dashboard, new DbParams()));   // unit approver: own unit only
    }

    [Theory]
    [InlineData(AccessArea.Dashboard, "AMT_DASHBOARD")]
    [InlineData(AccessArea.FindNfa, "AMT_FIND_NFA")]
    [InlineData(AccessArea.Report, "AMT_REPORT")]
    [InlineData(AccessArea.ActivityLog, "AMT_ACTIVITY_LOG")]
    public void Every_screen_checks_its_own_column(AccessArea area, string column)
    {
        var sql = OuAccess.Clause(1, Ctx(), 4, area, new DbParams())!;
        Assert.Contains($"ACC.{column} = 1", sql);
        Assert.Contains("ACC.AMT_OU = A.NDM_OU", sql);
    }
}

/// <summary>Requirement 2: user-entered text is plain text without special characters.</summary>
public class PlainTextTests
{
    [Theory]
    [InlineData("Kiln's \"new\" burner; cost > 10 & < 20", "Kilns new burner cost  10 &  20")]
    [InlineData("<b>Budget</b> for FY27", "Budget for FY27")]
    [InlineData("&lt;script&gt;x&lt;/script&gt;", "scriptx/script")]
    [InlineData("Rs. 12,50,000/- (approx.) @ 8% ?", "Rs. 12,50,000/- (approx.) @ 8% ?")]
    [InlineData("हिन्दी टेक्स्ट", "हिन्दी टेक्स्ट")]
    public void Clean_removes_html_and_special_characters(string input, string expected) => Assert.Equal(expected, PlainText.Clean(input));

    [Fact] public void Old_rich_text_stays_readable() =>
        Assert.Equal("Need\n• pump\n• motor\nA / B", PlainText.FromHtml("<p>Need</p><ul><li>pump</li><li>motor</li></ul><table><tr><td>A</td><td>B</td></tr></table><script>alert(1)</script>"));

    [Fact] public void Print_preview_never_contains_user_html() =>
        Assert.Equal("a &lt;img src=x onerror=alert(1)&gt;<br>b", PlainText.ToHtml("<p>a &lt;img src=x onerror=alert(1)&gt;</p><p>b</p>"));

    [Fact] public void Request_bodies_are_cleaned_except_raw_text()
    {
        var save = new NfaResubmitRequest { Title = "Don't", ReplyText = "<p>It's done</p>" };
        PlainTextInputFilter.CleanObject(save);
        Assert.Equal("Dont", save.Title);
        Assert.Equal("Its done", save.ReplyText);

        var login = new LoginRequest { Username = "DALMIA\\user", Password = "p'a<b>ss;" };
        PlainTextInputFilter.CleanObject(login);
        Assert.Equal("DALMIA\\user", login.Username);
        Assert.Equal("p'a<b>ss;", login.Password);

        var template = new TemplateRequest { Name = "Plant's", Content = "{\"a\":[1]}" };
        PlainTextInputFilter.CleanObject(template);
        Assert.Equal("Plants", template.Name);
        Assert.Equal("{\"a\":[1]}", template.Content);

        var access = new List<RuleItemRequest> { new() { Component = "SUBMENU", Target = "lo'gs" } };
        PlainTextInputFilter.CleanObject(access);
        Assert.Equal("logs", access[0].Target);
    }
}

/// <summary>Requirements 6 and 7.1: HR4U export and synchronisation.</summary>
public class EmployeeEligibilityTests
{
    private static readonly DateTime Today = new(2026, 12, 22);
    private static readonly EmployeeMasterOptions O = new();
    private static EmployeeMasterRecord Emp(string mail, params (string k, object? v)[] cols) =>
        new("E1", 1, "N", mail, null, null, null, null, null, null, cols.ToDictionary(c => c.k, c => c.v, StringComparer.OrdinalIgnoreCase));

    [Theory]
    [InlineData("a@dalmiabharat.com", true)]
    [InlineData("a@DalmiaCement.com", true)]
    [InlineData("a@mail.dalmiabharat.com", true)]
    [InlineData("a@notdalmiabharat.com", false)]
    [InlineData("dalmiabharat@gmail.com", false)]
    [InlineData("", false)]
    public void Only_company_domains(string mail, bool ok) => Assert.Equal(ok, EmployeeEligibility.HasAllowedDomain(mail, O));

    [Fact] public void Only_active_employees()
    {
        const string m = "a@dalmiabharat.com";
        Assert.True(EmployeeEligibility.IsEligible(Emp(m, ("status", "Active")), O, Today));
        Assert.True(EmployeeEligibility.IsEligible(Emp(m, ("is_active", 1)), O, Today));
        Assert.False(EmployeeEligibility.IsEligible(Emp(m, ("status", "Inactive")), O, Today));
        Assert.False(EmployeeEligibility.IsEligible(Emp(m, ("status", null)), O, Today));
        Assert.False(EmployeeEligibility.IsEligible(Emp(m, ("status", "Active"), ("last_working_date", new DateTime(2026, 12, 21))), O, Today));
        Assert.True(EmployeeEligibility.IsEligible(Emp(m, ("last_working_date", new DateTime(2026, 12, 22))), O, Today));   // last day still counts
    }

    [Fact] public void Employee_code_column_is_found_in_both_spellings()
    {
        var c = new EmployeeMasterColumns { EmployeeCode = "emmployee_id" };
        Assert.Equal("emmployee_id", c.CodeColumnIn(["emmployee_id", "email_id"]));
        Assert.Equal("employee_id", c.CodeColumnIn(["employee_id", "email_id"]));
        Assert.Null(c.CodeColumnIn(["email_id"]));
    }
}

public class ReviewTextTests
{
    [Theory]
    [InlineData("Price is fine", true)]
    [InlineData("कीमत ठीक है और सही", true)]
    [InlineData("", false)]
    [InlineData("ok", false)]
    [InlineData("..........", false)]
    [InlineData("aaaa aaaaaa", false)]
    [InlineData("123 4567 890", false)]
    public void Only_proper_text_is_accepted(string text, bool ok) => Assert.Equal(ok, NFA.Api.Services.ReviewText.IsProper(text));
}
