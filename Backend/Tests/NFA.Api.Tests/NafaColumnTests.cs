using System.Data.Common;
using NFA.Api.Data;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Services.Agent;
using Xunit;

namespace NFA.Api.Tests;

public class NafaColumnTests
{
    private static readonly DateOnly Today = new(2026, 12, 30);
    private static readonly AgentVocabulary Vocab = new([(11, "CORPORATE OFFICE"), (12, "CEM-RGP RAJGANGPUR"), (13, "ARIYALUR")])
    {
        Departments = [new(201, "IT"), new(202, "FINANCE"), new(203, "Civil & Mechanical")], DepartmentAliases = [new(201, "Information Technology"), new(204, "Purchase")],
        Types = [new(1, "CAPEX"), new(2, "OPEX")], DocTypes = [new(101, "CAPEX"), new(102, "CAPEX IT"), new(103, "Packing Bag")], Businesses = [new(1, "Cement"), new(2, "Refractory")],
    };
    private static AgentInterpretation P(string m, int? fy = null) => new AgentQueryParser().Parse(m, Vocab, Today, fy);

    [Theory]
    [InlineData("NFAs above 50 lakh", "50", null, true, false)]
    [InlineData("list nfas with cost more than 1.5 crore", "150", null, true, false)]
    [InlineData("nfa cost between 10 and 50 lacs", "10", "50", false, false)]
    [InlineData("nfas between 1 and 5 crore", "100", "500", false, false)]
    [InlineData("nfas of 10-50 lakh", "10", "50", false, false)]
    [InlineData("value less than 25", null, "25", false, true)]
    [InlineData("nfas of at least 5 lakhs", "5", null, false, false)]
    [InlineData("cost not more than 20 lakh", null, "20", false, false)]
    [InlineData("cost = 25", "25", "25", false, false)]
    [InlineData("nfas worth 2 cr", "200", "200", false, false)]
    [InlineData("cost above rs 5,00,000", "5", null, true, false)]
    [InlineData("cost >= 100", "100", null, false, false)]
    public void Cost_is_understood_in_lacs(string message, string? min, string? max, bool over, bool under)
    {
        var f = P(message).Filter;
        static decimal? D(string? v) => v is null ? null : decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal((D(min), D(max), over, under), (f.MinCost, f.MaxCost, f.MinCostOver, f.MaxCostUnder));
        Assert.Empty(f.DocNumbers);
    }

    [Theory]
    [InlineData("cost of NFA 123", "cost")]
    [InlineData("cost of 123", "cost")]
    [InlineData("who created nfa 123", "creator")]
    [InlineData("is nfa 123 approved?", "status")]
    [InlineData("department of nfa 123", "department")]
    [InlineData("nfa 123 pending with whom", "pending")]
    [InlineData("show details of nfa 123", null)]
    public void One_value_of_one_nfa(string message, string? field)
    {
        var r = P(message);
        Assert.Equal(("detail", field), (r.Intent, r.Field));
        Assert.Equal(new long[] { 123 }, r.Filter.DocNumbers);
        Assert.Empty(r.Filter.Statuses);
        Assert.Null(r.Filter.MinCost);
    }

    [Fact]
    public void Dates_are_not_taken_as_a_cost()
    {
        foreach (var m in new[] { "total cost of nfas from 1 april 2026 to 30 june 2026", "total cost between 01-04-2026 and 30-06-2026", "total cost between 2026-04-01 and 2026-06-30" })
        {
            var r = P(m);
            Assert.Equal(("2026-04-01", "2026-06-30", null, null), (r.Filter.FromDate, r.Filter.ToDate, r.Filter.MinCost, r.Filter.MaxCost));
            Assert.True(r.CostQuestion && r.Intent == "count");
        }
        Assert.True(P("nfas changed in may").Filter.ByChangeDate);
        Assert.False(P("nfas created in may").Filter.ByChangeDate);
    }

    [Theory]
    [InlineData("in may", 2025, "2025-05-01")]
    [InlineData("in february", 2025, "2026-02-01")]
    [InlineData("in may", 2026, "2026-05-01")]
    public void A_month_is_a_month_of_the_selected_year(string message, int fy, string from) => Assert.Equal(from, P("nfas created " + message, fy).Filter.FromDate);

    [Fact]
    public void Names_of_the_masters()
    {
        Assert.Equal(new[] { 201 }, P("nfas of IT department").Filter.Departments.Select(d => d.Id));
        Assert.Equal(new[] { 201 }, P("NFAs of IT").Filter.Departments.Select(d => d.Id));
        Assert.Empty(P("is it approved").Filter.Departments);
        Assert.Equal(new[] { 201 }, P("nfas for information technology").Filter.Departments.Select(d => d.Id));
        Assert.Equal(new[] { 203 }, P("civil & mechanical nfas").Filter.Departments.Select(d => d.Id));
        Assert.Equal(new[] { 102 }, P("capex it nfas").Filter.DocTypes.Select(d => d.Id));
        Assert.Empty(P("capex it nfas").Filter.Types);
        Assert.Equal(new[] { 1 }, P("approved capex nfas").Filter.Types.Select(d => d.Id));
        Assert.Equal(new[] { 101 }, P("document type capex").Filter.DocTypes.Select(d => d.Id));
        Assert.Equal(new[] { 1 }, P("nfas of cement business").Filter.Businesses.Select(d => d.Id));
        Assert.Empty(P("nfas of cement plant").Filter.Businesses);
        Assert.True(P("nfas of my department").MyDepartment);
        Assert.False(P("nfas of my department").CreatedByMe);
        Assert.Equal("space travel", P("nfas of space travel department").UnknownDepartment);
        Assert.Null(P("cost by department").UnknownDepartment);
    }

    [Fact]
    public void Other_columns()
    {
        Assert.Equal(1, P("budgeted nfas").Filter.Budget);
        Assert.Equal(2, P("unbudgeted nfas").Filter.Budget);
        Assert.Equal(2, P("non-budgeted nfas").Filter.Budget);
        Assert.Equal(55, P("nfas with release strategy 55").Filter.Strategy);
        Assert.Equal("NFA/CEM/2526/000123", P("nfas linked to NFA/CEM/2526/000123").Filter.Reference);
        var full = P("show NFA/CEM/2526/000123");
        Assert.Equal(("detail", "NFA/CEM/2526/000123"), (full.Intent, full.Filter.DocumentNo));
        Assert.Empty(full.Filter.DocNumbers);
    }

    [Theory]
    [InlineData("top 5 nfas by cost", "cost_desc", 5)]
    [InlineData("10 costliest nfas", "cost_desc", 10)]
    [InlineData("which nfa has the highest cost", "cost_desc", 1)]
    [InlineData("lowest 3 nfas", "cost_asc", 3)]
    [InlineData("last 5 nfas", null, 5)]
    public void Order_and_first_rows(string message, string? sort, int top)
    {
        var r = P(message);
        Assert.Equal(("list", sort, top), (r.Intent, r.Filter.SortBy, r.Filter.Top ?? 0));
    }

    [Theory]
    [InlineData("cost by department", "department", true)]
    [InlineData("month wise total cost", "month", true)]
    [InlineData("how many nfas per plant", "plant", false)]
    [InlineData("how many by status?", "status", false)]
    [InlineData("document type wise count", "doctype", false)]
    public void Groups(string message, string group, bool cost)
    {
        var r = P(message);
        Assert.Equal(("count", group, cost), (r.Intent, r.Filter.GroupBy, r.CostQuestion));
    }

    [Fact]
    public void Approved_by_a_person_is_no_group() => Assert.Null(P("nfas approved by unit head").Filter.GroupBy);

    [Fact]
    public void Follow_up_questions()
    {
        Assert.True(P("Show the list").Merge);
        Assert.False(P("list all nfas").Merge);
        Assert.True(P("Total cost").Merge);
        Assert.False(P("How many NFAs are there?").Merge);
        Assert.True(P("Show other NFAs by the same creator").SameCreator);
        var its = P("What is its cost?");
        Assert.Equal((true, "cost"), (its.AboutShown, its.Field));
    }

    [Theory]
    [InlineData(0.5, "₹ 0.50 Lacs")]
    [InlineData(5405, "₹ 5,405.00 Lacs (54.05 Crore)")]
    public void Money(double lacs, string text) => Assert.Equal(text, NafaAgentService.Money((decimal)lacs));

    // ---- read only ----

    [Theory]
    [InlineData("SELECT A FROM T WHERE X = 'delete me; -- now'", true)]
    [InlineData("SELECT [UPDATE] FROM T", true)]
    [InlineData("SELECT CREATED_BY, UPDATE_DATE FROM T WHERE A = @Delete", true)]
    [InlineData("UPDATE T SET A = 1", false)]
    [InlineData("SELECT 1; DELETE FROM T", false)]
    [InlineData("SELECT * INTO N FROM T", false)]
    [InlineData("WITH X AS (SELECT 1 A) DELETE FROM T", false)]
    [InlineData("SELECT 1 -- DROP", false)]
    [InlineData("EXEC CREATE_NFA_MASTER", false)]
    public void Only_a_select_reaches_the_database(string sql, bool allowed) => Assert.Equal(allowed, AgentReadOnlyDb.Problem(sql, null) is null);

    [Fact]
    public void The_block_list_is_a_setting()
    {
        Assert.Null(AgentReadOnlyDb.Problem("SELECT 1 FROM T WHERE NOLOCK = 1", null));
        Assert.Equal("NOLOCK", AgentReadOnlyDb.Problem("SELECT 1 FROM T WHERE NOLOCK = 1", "nolock, delete"));
        Assert.NotNull(AgentReadOnlyDb.Problem("DELETE FROM T", "nolock"));   // a statement must start with SELECT, whatever the list says
    }

    [Theory]
    [InlineData("delete NFA 123", true)]
    [InlineData("please update the cost of nfa 5 to 10", true)]
    [InlineData("Can you approve NFA 12", true)]
    [InlineData("show nfas; drop table NFA_USER_MASTER", true)]
    [InlineData("insert into x values (1)", true)]
    [InlineData("approved nfas", false)]
    [InlineData("nfas created by santosh", false)]
    [InlineData("nfas about software update", false)]
    [InlineData("rejected nfas", false)]
    [InlineData("nfas updated last month", false)]
    public void Requests_to_change_data_are_refused(string message, bool refused) => Assert.Equal(refused, AgentReadOnlyDb.AsksToChange(message, null));

    [Fact]
    public void Every_statement_of_nafa_goes_through_the_check()
    {
        var parameters = typeof(AgentQueryRepository).GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToList();
        Assert.Contains(typeof(AgentReadOnlyDb), parameters);
        Assert.DoesNotContain(typeof(IDbExecutor), parameters);
        Assert.All(typeof(AgentReadOnlyDb).GetMethods().Where(m => m.DeclaringType == typeof(AgentReadOnlyDb) && !m.IsStatic), m => Assert.DoesNotContain("Execute", m.Name));
    }

    [Fact]
    public void Columns_without_a_known_label_are_shown_readable() =>
        Assert.Equal(("Linked proposal", "Cost centre"), (AgentQueryRepository.ColumnLabel("NDM_REF_PRPOPOSAL"), AgentQueryRepository.ColumnLabel("NDM_COST_CENTRE")));
}
