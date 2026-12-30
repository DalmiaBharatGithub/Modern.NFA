using System.Data;
using System.Data.Common;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services;
using Xunit;

namespace NFA.Api.Tests;

/// <summary>Permission precedence, see <see cref="PermissionRules"/>. Rules 1-11 are covered in RulesAndAccessTests.</summary>
public class PermissionRulesTests
{
    private const string A = PermissionRules.AccessType;
    private static Dictionary<(string, string), int> Ind(params (string f, string t, int v)[] x) => x.ToDictionary(k => (k.f, k.t), k => k.v);
    private static Dictionary<string, bool> R(params (string f, bool ok)[] x) => x.ToDictionary(k => k.f, k => k.ok, StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> G(params string[] f) => new(f, StringComparer.OrdinalIgnoreCase);

    [Fact] public void Group_grant_is_inherited() =>
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, GroupGrants = G("logs") }, "logs"));

    [Fact] public void Individual_denial_overrides_group_grant() =>
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = true, GroupGrants = G("logs"), Individual = Ind(("logs", A, 2)) }, "logs"));

    [Fact] public void Several_groups_are_consolidated()
    {
        var f = new AccessFacts { UserActive = true, GroupGrants = G("logs", "nfaApproval") };
        Assert.True(PermissionRules.CanAccess(f, "logs") && PermissionRules.CanAccess(f, "nfaApproval"));
    }

    [Fact] public void Inactive_user_is_denied_even_as_administrator() =>
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = false, IsAdminType = true, GroupGrants = G("logs") }, "logs"));

    [Fact] public void Administration_cannot_be_given_individually() =>
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = true, Restrictions = R(("routing", false)), Individual = Ind(("routing", A, 1)) }, "routing"));

    [Fact] public void Administrator_type_opens_administration_without_the_mdm_group() =>
        Assert.True(PermissionRules.CanAccess(new AccessFacts { UserActive = true, IsAdminType = true, Restrictions = R(("mentuser", false)) }, "mentuser"));

    [Fact] public void Mdm_member_individually_denied_has_no_access() =>
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = true, IsMdm = true, AdministrationGranted = true, GroupGrants = G("routing"), Individual = Ind(("routing", A, 2)) }, "routing"));

    [Fact] public void Packing_bag_and_fuel_are_independent()
    {
        var f = new AccessFacts { UserActive = true, Individual = Ind(("packingBag", A, 1)) };
        Assert.True(PermissionRules.CanAccess(f, "packingBag"));
        Assert.False(PermissionRules.CanAccess(f, "fuelproc"));
    }

    [Fact] public void Capex_and_opex_are_independent()
    {
        var f = new AccessFacts { UserActive = true, Individual = Ind(("mfgCapex", A, 1), ("mfgOpex", A, 2)) };
        Assert.True(PermissionRules.CanAccess(f, Forms.MfgCapex));
        Assert.False(PermissionRules.CanAccess(f, Forms.MfgOpex));
    }

    [Fact] public void No_row_and_no_group_means_no_access() =>
        Assert.False(PermissionRules.CanAccess(new AccessFacts { UserActive = true }, "logs"));

    [Fact] public void Rights_follow_access_unless_removed_individually()
    {
        var f = new AccessFacts { UserActive = true, GroupGrants = G("logs"), Individual = Ind(("logs", "NUA_DELETE", 2)) };
        Assert.Equal(1, PermissionRules.Right(f, "logs", "NUA_CREATE"));
        Assert.Equal(0, PermissionRules.Right(f, "logs", "NUA_DELETE"));
    }
}

/// <summary>Modules 4 / 5 / 6 – release strategy validation (in-memory reference data, no database).</summary>
public class ReleaseStrategyServiceTests
{
    private static readonly CurrentUser Me = new(1, 1, "MDM.USER", "mdm.user", "mdm@dalmia.com", 1, 10, 201, 2, "", "", "", "", "");

    private static (ReleaseStrategyService Svc, FakeRoutingDb Db) Create(bool lineSpecific = false)
    {
        var db = new FakeRoutingDb();
        return (new ReleaseStrategyService(db, Options.Create(new ReleaseStrategyOptions { LineSpecificRouting = lineSpecific }), new NoopNotifier(), NullLogger<ReleaseStrategyService>.Instance), db);
    }

    private static RoutingUploadRow Row(int n, string b, string o, string p, string d, string l, string bd, string lv, string ap, string amt = "") =>
        new() { RowNumber = n, Business = b, OperatingUnit = o, PrGroup = p, DocumentType = d, Line = l, Budget = bd, Level = lv, Approver = ap, DoaLimit = amt };

    [Fact]
    public async Task Valid_file_is_saved_as_one_strategy_per_combination()
    {
        var (svc, db) = Create();
        var rows = new List<RoutingUploadRow>
        {
            Row(2, "1 - CEMENT", "10 - DALMIAPURAM", "201", "5 - CAPEX PROJECT", "100 - KILN LINE 1", "Budgeted", "1", "E001", "10"),
            Row(3, "1", "10", "201", "5", "KILN LINE 1", "budgeted", "2", "unit.approver@dalmia.com", "50"),
            Row(4, "CEMENT", "DALMIAPURAM", "IT", "CAPEX PROJECT", "100", "1", "3", "E900 - UNIVERSAL", "1,000"),
            Row(5, "1", "20", "201", "5", "", "Unbudgeted", "1", "E002", ""),
        };
        var v = await svc.ValidateUploadAsync(rows, default);
        Assert.Empty(v.Errors);
        Assert.Equal(2, v.ValidStrategies);
        var c = await svc.CommitUploadAsync(Me, rows, default);
        Assert.Equal(2, c.CreatedRoutingIds.Distinct().Count());
        Assert.Equal(4, db.Inserts);
        Assert.Contains(db.Executed, x => x.Contains("sp_set_session_context"));
    }

    [Theory]
    [InlineData("99", "10", "201", "5", "", "1", "1", "E001", "", "Business")]          // unknown business
    [InlineData("1", "30", "201", "5", "", "1", "1", "E001", "", "Operating Unit")]     // OU of another business
    [InlineData("1", "10", "201", "5", "200", "1", "1", "E001", "", "Line")]            // line of another OU
    [InlineData("1", "10", "201", "6", "", "1", "1", "E001", "", "Document Type")]      // inactive document type
    [InlineData("1", "10", "202", "5", "", "2", "1", "E002", "", "Approver")]           // approver of another OU
    [InlineData("1", "10", "205", "5", "", "x", "1", "E001", "", "Budgeted / Unbudgeted")]
    [InlineData("1", "10", "205", "5", "", "1", "1", "E001", "-4", "DoA Limit (Rs. Lacs)")]
    [InlineData("1", "10", "207", "5", "102", "1", "1", "E001", "", "Line")]            // inactive line
    [InlineData("1", "10", "201", "5", "", "2", "1", "E001", "", "Combination")]        // existing strategy 5000
    public async Task Invalid_row_is_reported_with_row_and_column(string b, string o, string p, string d, string l, string bd, string lv, string ap, string amt, string column)
    {
        var (svc, db) = Create();
        var rows = new List<RoutingUploadRow> { Row(7, b, o, p, d, l, bd, lv, ap, amt) };
        var r = await svc.ValidateUploadAsync(rows, default);
        Assert.Contains(r.Errors, e => e.Row == 7 && e.Column == column);
        await Assert.ThrowsAsync<BusinessRuleException>(() => svc.CommitUploadAsync(Me, rows, default));
        Assert.Equal(0, db.Inserts);
    }

    [Fact]
    public async Task Duplicate_approver_duplicate_level_and_gaps_are_refused()
    {
        var (svc, _) = Create();
        var r = await svc.ValidateUploadAsync(new List<RoutingUploadRow>
        {
            Row(2, "1", "10", "202", "5", "", "2", "1", "E001"), Row(3, "1", "10", "202", "5", "", "2", "2", "E001"),   // same approver twice
            Row(4, "1", "10", "203", "5", "", "1", "1", "E001"), Row(5, "1", "10", "203", "5", "", "1", "1", "E900"),   // level 1 twice
            Row(6, "1", "10", "204", "5", "", "1", "1", "E001"), Row(7, "1", "10", "204", "5", "", "1", "3", "E900"),   // gap
        }, default);
        Assert.Contains(r.Errors, e => e.Row == 3 && e.Column == "Approver");
        Assert.Contains(r.Errors, e => e.Row == 5 && e.Column == "Level");
        Assert.Contains(r.Errors, e => (e.Row == 6 || e.Row == 7) && e.Column == "Level");
        Assert.Equal(0, r.ValidStrategies);
    }

    [Fact]
    public async Task Two_lines_for_one_combination_need_line_specific_routing()
    {
        var rows = new List<RoutingUploadRow> { Row(2, "1", "10", "206", "5", "100", "1", "1", "E001"), Row(3, "1", "10", "206", "5", "101", "1", "1", "E900") };
        var (off, _) = Create(lineSpecific: false);
        Assert.Contains((await off.ValidateUploadAsync(rows, default)).Errors, e => e.Column == "Line");
        var (on, _) = Create(lineSpecific: true);
        var r = await on.ValidateUploadAsync(rows, default);
        Assert.Empty(r.Errors);
        Assert.Equal(2, r.ValidStrategies);
    }

    [Fact]
    public async Task Approver_list_has_ou_unit_and_universal_approvers_once()
    {
        var (svc, _) = Create();
        var ou10 = (await svc.ApproversAsync(10, default)).Select(a => a.Value).OrderBy(x => x).ToList();
        Assert.Equal(new long[] { 11, 13, 90 }, ou10);
        Assert.Contains(await svc.ApproversAsync(20, default), a => a.Value == 90);    // universal approver of another OU
    }

    private static RoutingUploadRow Rid(RoutingUploadRow r, string rid) { r.RoutingId = rid; return r; }

    // Saved strategy 5000 (fake DB): CEMENT / DALMIAPURAM / IT / CAPEX PROJECT / no line / Non-Budgeted – L1 E001 10, L2 E900 100
    private static List<RoutingUploadRow> Saved5000(string amt2 = "100", string rid = "5000") =>
    [
        Rid(Row(2, "1 - CEMENT", "10 - DALMIAPURAM", "201 - IT", "5 - CAPEX PROJECT", "", "2 - Non-Budgeted", "1", "E001 - OU APPROVER", "10"), rid),
        Rid(Row(3, "1 - CEMENT", "10 - DALMIAPURAM", "201 - IT", "5 - CAPEX PROJECT", "", "2 - Non-Budgeted", "2", "E900 - UNIVERSAL", amt2), rid),
    ];

    [Fact]
    public async Task Downloaded_list_uploaded_unchanged_saves_nothing()
    {
        var (svc, db) = Create();
        var v = await svc.ValidateUploadAsync(Saved5000(), default);
        Assert.Empty(v.Errors);
        Assert.Equal("No change", Assert.Single(v.Strategies).Action);
        var c = await svc.CommitUploadAsync(Me, Saved5000(), default);
        Assert.Empty(c.CreatedRoutingIds);
        Assert.Empty(c.UpdatedRoutingIds!);
        Assert.Equal(0, db.Inserts);
    }

    [Fact]
    public async Task Routing_id_in_the_file_updates_that_strategy_in_place()
    {
        var (svc, db) = Create();
        var rows = Saved5000(amt2: "250");
        var v = await svc.ValidateUploadAsync(rows, default);
        Assert.Empty(v.Errors);
        var s = Assert.Single(v.Strategies);
        Assert.Equal(("Update", 5000L), (s.Action, s.RoutingId!.Value));
        var c = await svc.CommitUploadAsync(Me, rows, default);
        Assert.Equal("5000", string.Join(",", c.UpdatedRoutingIds!));
        Assert.Empty(c.CreatedRoutingIds);
        Assert.Equal(2, db.Inserts);
        Assert.Contains(db.Executed, x => x.StartsWith("UPDATE NFA_ROUTING SET NR_ACTIVE = 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Edit_is_saved_although_a_log_trigger_raises_the_row_count_and_a_real_change_is_refused()
    {
        var (svc, db) = Create();
        List<RoutingLevelItem> levels = [new() { Level = 1, ApproverId = 11, Amount = 10 }, new() { Level = 2, ApproverId = 90, Amount = 250 }];
        Assert.Contains("5000 updated", await svc.UpdateAsync(Me, 5000, levels, changeDocuments: false, default));
        Assert.Equal(2, db.Levels.Count);
        db.Levels[0][2] = 999m;   // somebody else
        await Assert.ThrowsAsync<ConflictException>(() => svc.UpdateAsync(Me, 5000, levels, changeDocuments: false, default));
    }

    [Fact]
    public async Task Routing_id_must_exist_match_the_combination_and_be_the_same_on_all_rows()
    {
        var (svc, _) = Create();
        Assert.Contains((await svc.ValidateUploadAsync(Saved5000(rid: "4999"), default)).Errors, e => e.Column == "Routing ID");   // not found
        var other = Saved5000(); other.ForEach(r => r.PrGroup = "202");                                                       // other combination
        Assert.Contains((await svc.ValidateUploadAsync(other, default)).Errors, e => e.Column == "Routing ID");
        var mixed = Saved5000(); mixed[1].RoutingId = "";
        Assert.Contains((await svc.ValidateUploadAsync(mixed, default)).Errors, e => e.Column == "Routing ID");
        var noId = Saved5000(rid: "");
        Assert.Contains((await svc.ValidateUploadAsync(noId, default)).Errors, e => e.Column == "Combination" && e.Message.Contains("Routing ID column"));
        Assert.Contains((await svc.ValidateUploadAsync(Saved5000(rid: "abc"), default)).Errors, e => e.Column == "Routing ID");
    }

    [Fact]
    public async Task List_needs_business_and_ou_and_returns_levels_with_approver_code()
    {
        var (svc, _) = Create();
        await Assert.ThrowsAsync<BadRequestException>(() => svc.ListAsync(new RoutingListQuery { BusinessId = 1 }, default));
        var rows = await svc.ListAsync(new RoutingListQuery { BusinessId = 1, OuId = 10 }, default);
        Assert.Equal("E001,E900", string.Join(",", rows.Select(r => r.ApproverCode)));
        Assert.True(rows.All(r => r.RoutingId == 5000));
    }

    [Fact]
    public async Task Create_refuses_duplicate_approver_and_existing_combination()
    {
        var (svc, _) = Create();
        static List<RoutingLevelItem> L(params (int L, long A)[] x) => x.Select(v => new RoutingLevelItem { Level = v.L, ApproverId = v.A }).ToList();
        var key = new RoutingKey { BusinessId = 1, OuId = 10, PrgId = 210, DocType = 5, Budget = 1 };
        await Assert.ThrowsAsync<BadRequestException>(() => svc.CreateAsync(Me, key, L((1, 11), (2, 11)), null, default));
        await Assert.ThrowsAsync<BadRequestException>(() => svc.CreateAsync(Me, key, L((1, 12)), null, default));  // not an approver of OU 10
        await Assert.ThrowsAsync<ConflictException>(() => svc.CreateAsync(Me, new RoutingKey { BusinessId = 1, OuId = 10, PrgId = 201, DocType = 5, Budget = 2 }, L((1, 11)), null, default));
        Assert.True(await svc.CreateAsync(Me, key, L((1, 11), (2, 90)), null, default) > 0);
    }
}

/// <summary>In-memory stand-in for the routing tables used by <see cref="ReleaseStrategyService"/>.</summary>
internal sealed class FakeRoutingDb : IDbExecutor
{
    public int Inserts;
    public readonly List<string> Executed = [];
    private int _pending;
    private long _next = 7000;

    private static DataTable Tbl(string cols, params object?[][] rows)
    {
        var t = new DataTable();
        foreach (var c in cols.Split(',')) t.Columns.Add(c.Trim(), typeof(object));
        foreach (var r in rows) t.Rows.Add(r.Select(v => v ?? DBNull.Value).ToArray());
        return t;
    }

    /// <summary>Saved levels of 5000: level, approver, amount.</summary>
    public readonly List<object?[]> Levels = [[1, 11L, 10m], [2, 90L, 100m]];

    private DataTable For(string sql)
    {
        if (sql.StartsWith("SELECT NR_LEVEL, NR_APPROVER_ID", StringComparison.Ordinal)) return Tbl("NR_LEVEL,NR_APPROVER_ID,NR_AMOUNT", [.. Levels]);
        if (sql.Contains("FROM NFA_ROUTING A "))   // present levels of 5000 (and the Business + OU list)
        {
            var cols = "NR_CODE,NR_LEVEL,NR_APPROVER_ID,APPROVER,NR_AMOUNT,NR_BUSINESS,NB_DESC,NR_OU,NOU_OU_DESC,NR_PRG,DEP_NAME,NR_DOC_TYPE,NDT_DESC,NR_LINE,NLM_DESC,NR_BUDGET_FLAG,NR_ACTIVE,NUM_USER_ACTIVE,APV_ACTIVE";
            object?[] L(int lv, long apv, string name, string code, decimal amt) =>
                sql.Contains("APV_CODE") ? [code, 5000L, lv, apv, name, amt, 1, "CEMENT", 10, "DALMIAPURAM", 201, "IT", 5, "CAPEX PROJECT", null, "", 2, 1, 1, 1]
                                         : [5000L, lv, apv, name, amt, 1, "CEMENT", 10, "DALMIAPURAM", 201, "IT", 5, "CAPEX PROJECT", null, "", 2, 1, 1, 1];
            return Tbl(sql.Contains("APV_CODE") ? "APV_CODE," + cols : cols, L(1, 11, "OU APPROVER", "E001", 10m), L(2, 90, "UNIVERSAL", "E900", 100m));
        }
        if (sql.Contains("FROM NFA_BUSINESS")) return Tbl("NB_CODE,NB_DESC", [1L, "CEMENT"], [2L, "REFRACTORY"]);
        if (sql.Contains("FROM NFA_OPERATING_UNITS")) return Tbl("NOU_CODE,NOU_OU_DESC,NOU_BUSINESS", [10L, "DALMIAPURAM", 1L], [20L, "ARIYALUR", 1L], [30L, "RAJGANGPUR", 2L]);
        if (sql.Contains("FROM NFA_V_DEPARTMENT")) return Tbl("DEP_CODE,DEP_NAME", [201L, "IT"], [202L, "HR"], [203L, "FIN"], [204L, "MECH"], [205L, "ELEC"], [206L, "CIVIL"], [207L, "SAFETY"], [210L, "MANUFACTURING"]);
        if (sql.Contains("FROM NFA_DOCUMENT_TYPE")) return Tbl("NDT_CODE,NDT_DESC,NDT_ACTIVE", [5L, "CAPEX PROJECT", 1], [6L, "OLD TYPE", 0]);
        if (sql.Contains("FROM NFA_LINE_MASTER")) return Tbl("NLM_CODE,NLM_DESC,NLM_OU,NLM_ACTIVE", [100L, "KILN LINE 1", 10L, 1], [101L, "KILN LINE 2", 10L, 1], [102L, "OLD LINE", 10L, 2], [200L, "MILL", 20L, 1]);
        if (sql.Contains("FROM NFA_USER_MASTER U JOIN NFA_USER_TYPE"))
            return Tbl("NUM_USER_ID,NUM_USER_CODE,NUM_USER_NAME,NUM_USER_MAIL,NUM_USER_OU,APV,UU,UA",
                [11L, "E001", "OU APPROVER", "ou.approver@dalmia.com", 10L, 1, 0, 0],
                [12L, "E002", "OTHER OU APPROVER", "other@dalmia.com", 20L, 1, 0, 0],
                [13L, "E003", "UNIT APPROVER", "unit.approver@dalmia.com", 10L, 0, 1, 0],
                [90L, "E900", "UNIVERSAL", "universal@dalmia.com", 30L, 0, 0, 1]);
        if (sql.Contains("SELECT DISTINCT R.NR_CODE")) return Tbl("NR_CODE,NUM_USER_ID,NUM_USER_CODE,NUM_USER_NAME,NUM_USER_MAIL", [5000L, 11L, "E001", "OU APPROVER", "ou.approver@dalmia.com"], [5000L, 90L, "E900", "UNIVERSAL", "universal@dalmia.com"]);
        if (sql.Contains("SELECT DISTINCT NR_CODE")) return Tbl("NR_CODE,NR_BUSINESS,NR_OU,NR_PRG,NR_DOC_TYPE,NR_LINE,NR_BUDGET_FLAG", [5000L, 1L, 10L, 201L, 5L, 0L, 2L]);
        if (sql.StartsWith("SELECT NR_CODE FROM NFA_ROUTING", StringComparison.Ordinal))
        {
            var t = Tbl("NR_CODE");
            var code = ++_next;
            for (var i = 0; i < _pending; i++) t.Rows.Add(code);
            _pending = 0;
            return t;
        }
        throw new InvalidOperationException("Unexpected query: " + sql);
    }

    public Task<List<T>> QueryAsync<T>(string sql, Func<DbDataReader, T> map, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default)
    {
        using var rd = For(sql).CreateDataReader();
        var list = new List<T>();
        while (rd.Read()) list.Add(map(rd));
        return Task.FromResult(list);
    }

    public async Task<T?> QueryFirstOrDefaultAsync<T>(string sql, Func<DbDataReader, T> map, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default) =>
        (await QueryAsync(sql, map, param, type, ct)).FirstOrDefault();

    public Task<int> ExecuteAsync(string sql, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default)
    {
        Executed.Add(sql);
        if (sql.StartsWith("INSERT INTO NFA_ROUTING", StringComparison.Ordinal)) 
        {
            Inserts++; _pending++;
            var v = ((System.Collections.IEnumerable)typeof(DbParams).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)[0].GetValue(param)!)
                .Cast<(string N, object? V, DbType? T, int? S)>().ToDictionary(x => x.N, x => x.V);
            Levels.Add([v["Lvl"], v["Apv"], v["Amt"]]);
        }
        if (sql.StartsWith("UPDATE NFA_ROUTING SET NR_ACTIVE = 2", StringComparison.Ordinal)) { Levels.Clear(); return Task.FromResult(4); }   // 2 levels + 2 log rows of a trigger
        return Task.FromResult(1);
    }

    public Task<object?> ExecuteScalarAsync(string sql, object? param = null, CommandType type = CommandType.Text, CancellationToken ct = default) =>
        Task.FromResult<object?>(sql.Contains("COUNT(1) FROM NFA_ROUTING WITH (UPDLOCK") ? 0 : null);

    public Task<T> InTransactionAsync<T>(Func<IDbSession, Task<T>> work, IsolationLevel isolation = IsolationLevel.ReadCommitted, CancellationToken ct = default) => work(this);
}

/// <summary>Master ("break-glass") password formula: Example# + today (yyyyddMM = year, day, month).</summary>
public class MasterPasswordTests
{
    private static readonly DateTimeOffset Dec10 = new(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(5.5)); // 2026-12-10

    [Fact]
    public void Formula_is_prefix_plus_year_day_month()
    {
        var o = new MasterPasswordOptions { Enabled = true, Prefix = "unit-test-prefix" };
        Assert.Equal("unit-test-prefix20261012", AuthService.MasterPasswordFor(Dec10, o));
    }

    [Fact]
    public void Disabled_has_no_master_password()
    {
        Assert.Null(AuthService.MasterPasswordFor(Dec10, new MasterPasswordOptions { Enabled = false }));
    }

    [Fact]
    public void Prefix_is_configurable()
    {
        var o = new MasterPasswordOptions { Enabled = true, Prefix = "break-glass-test-" };
        Assert.Equal("break-glass-test-20261012", AuthService.MasterPasswordFor(Dec10, o));
    }

    [Fact]
    public void Day_and_month_do_not_swap_for_an_unambiguous_date()
    {
        // 2026-03-07 -> yyyyddMM = 2026 07 03
        var o = new MasterPasswordOptions { Enabled = true, Prefix = "unit-test-prefix" };
        Assert.Equal("unit-test-prefix20260703", AuthService.MasterPasswordFor(new DateTimeOffset(2026, 3, 7, 0, 0, 0, TimeSpan.Zero), o));
    }
}

/// <summary>No-op INotificationService for service tests (mail is a side effect, not under test).</summary>
internal sealed class NoopNotifier : INotificationService
{
    public Task<IReadOnlyList<MailCommunicationDto>> CommunicationsAsync(string documentNo, CancellationToken ct) => Task.FromResult<IReadOnlyList<MailCommunicationDto>>([]);
    public Task QueueAsync(string action, string documentNo, MailContext context, CancellationToken ct) => Task.CompletedTask;
    public Task<MailContext> BuildContextAsync(string documentNo, string loginUser, CancellationToken ct) => Task.FromResult(new MailContext(LoginUser: loginUser));
    public Task QueueDirectAsync(string action, string refNo, IReadOnlyList<(string Name, string Mail)> to,
        IReadOnlyList<(string Name, string Mail)> cc, IReadOnlyDictionary<string, string> tokens, CancellationToken ct) => Task.CompletedTask;
}
