using System.Text.Json;
using NFA.Api.Controllers;
using NFA.Api.Models;
using NFA.Api.Payload;
using NFA.Api.Services;
using Xunit;

namespace NFA.Api.Tests;

public class NfaFieldMapTests
{
    [Fact]
    public void Maps_react_fields_to_legacy_trn_names()
    {
        var r = new NfaSaveRequest { Screen = Forms.Compose, Title = "Kiln upgrade", Cost = "1,250.50", Objective = "<p>x</p>", SelectedOUs = [11, 12, 11], Department = 201, LossReversible = "1" };
        var fields = NfaFieldMap.ToFields(r).Where(f => !string.IsNullOrEmpty(f.Value)).ToDictionary(f => f.Field, f => f.Value);
        Assert.Equal("Kiln upgrade", fields["mfgTitle"]);
        Assert.Equal("1250.50", fields["mfgCost"]);
        Assert.Equal("<p>x</p>", fields["mfgObjective"]);
        Assert.Equal("11,12", fields["selectedOU"]);
        Assert.Equal("201", fields["selectedPRG"]);
        Assert.Equal("1", fields["mfgCostreversable_Loss"]);
        Assert.False(fields.ContainsKey("mfgProposal"));
    }

    [Fact]
    public void Rebuilds_form_from_trn_rows()
    {
        var form = NfaFieldMap.ToForm([("mfgTitle", "T"), ("selectedOU", "11, 12"), ("selectedPRG", "201"), ("mfgPriceIncrease", "4.5")], "Subject", 10m, 301, 1, "");
        Assert.Equal("T", form.Title);
        Assert.Equal(new[] { 11, 12 }, form.SelectedOUs);
        Assert.Equal(201, form.Department);
        Assert.Equal("4.5", form.PriceIncrease);
        Assert.Equal("301", form.DocType);
    }

    [Theory]
    [InlineData("12.5", 12.5)]
    [InlineData("1,00,000", 100000)]
    [InlineData("", 0)]
    [InlineData("abc", 0)]
    public void Parses_cost(string input, double expected) => Assert.Equal((decimal)expected, NfaFieldMap.ParseCost(input));
}

public class LenientJsonTests
{
    private static readonly JsonSerializerOptions Options = Build();

    private static JsonSerializerOptions Build()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        o.Converters.Add(new LenientIntConverter());
        o.Converters.Add(new LenientNullableIntConverter());
        o.Converters.Add(new LenientLongConverter());
        o.Converters.Add(new LenientNullableLongConverter());
        o.Converters.Add(new LenientDecimalConverter());
        o.Converters.Add(new LenientStringConverter());
        return o;
    }

    [Fact]
    public void Accepts_select_values_as_strings_and_numbers_for_text()
    {
        var r = JsonSerializer.Deserialize<NfaSaveRequest>("{\"screen\":\"F1311461518131\",\"docType\":\"301\",\"budget\":\"\",\"cost\":12.75,\"department\":\"\",\"selectedOUs\":[\"11\",12]}", Options)!;
        Assert.Equal(301, r.DocType);
        Assert.Equal(0, r.Budget);
        Assert.Equal("12.75", r.Cost);
        Assert.Null(r.Department);
        Assert.Equal(new[] { 11, 12 }, r.SelectedOUs);
    }

    [Fact]
    public void Rejects_non_numeric_text_for_numbers()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<NfaSaveRequest>("{\"docType\":\"abc\"}", Options));
    }
}

public class DocumentNumberTests : BaseApiController
{
    [Theory]
    [InlineData("NFA%2FCEM-RGP%2FIM%2F2223%2F000011", "NFA/CEM-RGP/IM/2223/000011")]
    [InlineData("CS/COMM/MHO/FY23/000060", "CS/COMM/MHO/FY23/000060")]
    public void Decodes_url_encoded_numbers(string raw, string expected) => Assert.Equal(expected, DocumentNo(raw));

    [Theory]
    [InlineData("NFA/1' OR '1'='1")]
    [InlineData("<script>")]
    [InlineData("")]
    public void Rejects_invalid_numbers(string raw) => Assert.Throws<BadRequestException>(() => DocumentNo(raw));
}
