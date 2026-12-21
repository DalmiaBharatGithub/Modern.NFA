using System.IO.Compression;
using System.Xml.Linq;
using NFA.Api.DTOs;
using NFA.Api.Services.Agent;
using Xunit;

namespace NFA.Api.Tests;

public class NafaParserTests
{
    private static readonly DateOnly Today = new(2026, 12, 1);
    private static readonly AgentVocabulary Vocab = new([(11, "CORPORATE OFFICE"), (12, "CEM-RGP RAJGANGPUR"), (13, "ARIYALUR"), (14, "DALMIAPURAM")]);
    private static AgentInterpretation P(string m) => new AgentQueryParser().Parse(m, Vocab, Today);

    [Theory]
    [InlineData("NFA 123", 123)]
    [InlineData("show details of nfa no. 45", 45)]
    [InlineData("000123", 123)]
    [InlineData("status of 77", 77)]
    public void Running_number_gives_detail(string message, long expected)
    {
        var r = P(message);
        Assert.Equal("detail", r.Intent);
        Assert.Equal(new[] { expected }, r.Filter.DocNumbers);
    }

    [Fact]
    public void Count_by_fy_and_plant()
    {
        var r = P("How many NFAs in FY 2025-26 for Rajgangpur plant?");
        Assert.Equal("count", r.Intent);
        Assert.Equal(new[] { 2025 }, r.Filter.FyStartYears);
        Assert.Equal(new[] { 12 }, r.Filter.PlantIds);
        Assert.Empty(r.Filter.DocNumbers);
    }

    [Theory]
    [InlineData("count nfa fy26", 2025)]
    [InlineData("count nfa this fy", 2026)]
    [InlineData("count nfa last financial year", 2025)]
    [InlineData("count nfa 2024-25", 2024)]
    public void Financial_year_forms(string message, int start) => Assert.Equal(new[] { start }, P(message).Filter.FyStartYears);

    [Fact]
    public void Date_range_in_indian_format()
    {
        var r = P("list nfas between 01-04-2026 and 30/06/2026");
        Assert.Equal("list", r.Intent);
        Assert.Equal("2026-04-01", r.Filter.FromDate);
        Assert.Equal("2026-06-30", r.Filter.ToDate);
        Assert.Empty(r.Filter.DocNumbers);
    }

    [Fact]
    public void Month_range_without_year_uses_latest_past_months()
    {
        var r = P("count NFAs between April and June");
        Assert.Equal("2026-04-01", r.Filter.FromDate);
        Assert.Equal("2026-06-30", r.Filter.ToDate);
    }

    [Fact]
    public void Month_range_across_year_end()
    {
        var r = P("count from nov 2025 to feb 2026");
        Assert.Equal("2025-11-01", r.Filter.FromDate);
        Assert.Equal("2026-02-28", r.Filter.ToDate);
    }

    [Fact]
    public void Created_by_and_approved_by_people_and_status()
    {
        var r = P("list approved NFAs created by santosh dash and approved by anita rao in fy 2025-26");
        Assert.Equal("santosh dash", r.Filter.CreatedBy);
        Assert.Equal("anita rao", r.Filter.ApprovedBy);
        Assert.Equal(new[] { 9 }, r.Filter.Statuses);
        Assert.Equal(new[] { 2025 }, r.Filter.FyStartYears);
    }

    [Fact]
    public void Me_and_pending_with()
    {
        var r = P("NFAs pending with me");
        Assert.True(r.PendingWithMe);
        Assert.Empty(r.Filter.Statuses); // "pending with" is a person filter, not the status word
        Assert.True(P("my nfas last month").CreatedByMe);
    }

    [Fact]
    public void Narrowing_and_export_merge_with_previous_result()
    {
        Assert.True(P("only approved").Merge);
        Assert.True(P("now for Ariyalur").Merge);
        var e = P("download in excel");
        Assert.Equal("export", e.Intent);
        Assert.True(e.Merge);
        Assert.False(P("how many nfas in fy 2024-25").Merge);
    }

    [Fact]
    public void Keyword_and_reset_and_help()
    {
        Assert.Equal("kiln upgrade", P("find nfas about kiln upgrade").Filter.Keyword);
        Assert.Equal("reset", P("clear").Intent);
        Assert.Equal("help", P("hi").Intent);
    }

    [Fact]
    public void Generic_plant_words_do_not_match_every_plant()
    {
        Assert.Empty(P("count nfas at cement plant").Filter.PlantIds);
    }

    [Theory]
    [InlineData("2025-26", 2025)]
    [InlineData("2526", 2025)]
    [InlineData("FY26", 2025)]
    [InlineData("25-26", 2025)]
    public void Stored_financial_year_formats(string stored, int start) => Assert.Equal(start, AgentQueryParser.FyStartFromStored(stored));
}

public class NafaFilterTests
{
    [Fact]
    public void Merge_replaces_same_kind_and_keeps_the_rest()
    {
        var old = new AgentFilterDto { FyStartYears = [2025], PlantIds = [12], PlantNames = ["RGP"], Statuses = [1], CreatedBy = "santosh", CreatedByIds = [1001] };
        var add = new AgentFilterDto { Statuses = [9] };
        var m = NafaAgentService.Merge(old, add);
        Assert.Equal(new[] { 9 }, m.Statuses);
        Assert.Equal(new[] { 2025 }, m.FyStartYears);
        Assert.Equal(new[] { 12 }, m.PlantIds);
        Assert.Equal(new long[] { 1001 }, m.CreatedByIds);
    }

    [Fact]
    public void Chips_can_be_removed_one_by_one()
    {
        var f = new AgentFilterDto { FyStartYears = [2025], PlantIds = [12, 13], PlantNames = ["RGP", "ARIYALUR"], Statuses = [9], FromDate = "2026-04-01", ToDate = "2026-06-30" };
        var keys = NafaAgentService.Chips(f).Select(c => c.Key).ToList();
        Assert.Contains("plant:13", keys);
        Assert.Contains("dates", keys);
        NafaAgentService.RemoveChip(f, "plant:12");
        NafaAgentService.RemoveChip(f, "dates");
        Assert.Equal(new[] { 13 }, f.PlantIds);
        Assert.Equal(new[] { "ARIYALUR" }, f.PlantNames);
        Assert.Null(f.FromDate);
        Assert.Contains("FY 2025-26", NafaAgentService.Describe(f));
    }
}

public class AzureOpenAiMappingTests
{
    private static readonly AgentVocabulary Vocab = new([(13, "ARIYALUR")]);

    [Fact]
    public void Valid_model_json_is_mapped()
    {
        var r = AzureOpenAiInterpreter.Map("{\"intent\":\"count\",\"merge\":false,\"fyStartYears\":[2025],\"plants\":[\"ariyalur\"],\"statuses\":[9],\"createdBy\":\"me\",\"fromDate\":\"2026-04-01\"}", Vocab)!;
        Assert.Equal("count", r.Intent);
        Assert.Equal(new[] { 13 }, r.Filter.PlantIds);
        Assert.True(r.CreatedByMe);
        Assert.Equal("2026-04-01", r.Filter.FromDate);
    }

    [Fact]
    public void Invented_or_invalid_values_are_dropped()
    {
        var r = AzureOpenAiInterpreter.Map("{\"intent\":\"list\",\"plants\":[\"Mars Plant\"],\"statuses\":[3,9],\"fromDate\":\"yesterday\",\"fyStartYears\":[1800]}", Vocab)!;
        Assert.Empty(r.Filter.PlantIds);
        Assert.Equal(new[] { 9 }, r.Filter.Statuses);
        Assert.Null(r.Filter.FromDate);
        Assert.Empty(r.Filter.FyStartYears);
        Assert.Null(AzureOpenAiInterpreter.Map("{\"intent\":\"drop table\"}", Vocab));
    }
}

public class XlsxWriterTests
{
    [Fact]
    public void Produces_a_valid_workbook_with_typed_cells_and_formula_guard()
    {
        var bytes = XlsxWriter.Write("NFA Search", ["NFA Number", "Cost", "Created On", "Title"], [20, 10, 12, 40],
            [new object?[] { "NFA/CEM/2526/000123", 12.5m, new DateTime(2026, 4, 1), "=HYPERLINK(\"http://evil\")" }], "NFA search · 1 row");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        foreach (var name in new[] { "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet1.xml" })
            Assert.NotNull(zip.GetEntry(name));
        var sheet = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()); // throws if not well-formed XML
        var xml = sheet.ToString();
        Assert.Contains("NFA/CEM/2526/000123", xml);
        Assert.Contains("'=HYPERLINK", xml);      // stored as text, not a formula
        Assert.DoesNotContain("<f>", xml);
        Assert.Contains("<v>12.5</v>", xml);
        Assert.Equal("AA", XlsxWriter.Col(26));
    }
}
