using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NFA.Api.Models;

// The React forms keep <select>/<input> values as strings ("301", "") and numbers interchangeably.
// These converters accept both shapes so binding is predictable; anything else is a 400 validation error.

public sealed class LenientIntConverter : JsonConverter<int>
{
    public override int Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
    {
        JsonTokenType.Number => r.TryGetInt32(out var i) ? i : throw new JsonException("Number out of range."),
        JsonTokenType.String => string.IsNullOrWhiteSpace(r.GetString()) ? 0
            : int.TryParse(r.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : throw new JsonException("Invalid number."),
        JsonTokenType.Null => 0,
        JsonTokenType.True => 1,
        JsonTokenType.False => 0,
        _ => throw new JsonException("Invalid number."),
    };
    public override void Write(Utf8JsonWriter w, int v, JsonSerializerOptions o) => w.WriteNumberValue(v);
}

public sealed class LenientNullableIntConverter : JsonConverter<int?>
{
    public override int? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String when string.IsNullOrWhiteSpace(r.GetString()) => null,
        _ => new LenientIntConverter().Read(ref r, typeof(int), o),
    };
    public override void Write(Utf8JsonWriter w, int? v, JsonSerializerOptions o) { if (v.HasValue) w.WriteNumberValue(v.Value); else w.WriteNullValue(); }
}

public sealed class LenientLongConverter : JsonConverter<long>
{
    public override long Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
    {
        JsonTokenType.Number => r.TryGetInt64(out var i) ? i : throw new JsonException("Number out of range."),
        JsonTokenType.String => string.IsNullOrWhiteSpace(r.GetString()) ? 0
            : long.TryParse(r.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : throw new JsonException("Invalid number."),
        JsonTokenType.Null => 0,
        _ => throw new JsonException("Invalid number."),
    };
    public override void Write(Utf8JsonWriter w, long v, JsonSerializerOptions o) => w.WriteNumberValue(v);
}

public sealed class LenientNullableLongConverter : JsonConverter<long?>
{
    public override long? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String when string.IsNullOrWhiteSpace(r.GetString()) => null,
        _ => new LenientLongConverter().Read(ref r, typeof(long), o),
    };
    public override void Write(Utf8JsonWriter w, long? v, JsonSerializerOptions o) { if (v.HasValue) w.WriteNumberValue(v.Value); else w.WriteNullValue(); }
}

public sealed class LenientDecimalConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
    {
        JsonTokenType.Number => r.GetDecimal(),
        JsonTokenType.String => string.IsNullOrWhiteSpace(r.GetString()) ? 0m
            : decimal.TryParse(r.GetString()!.Replace(",", string.Empty), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : throw new JsonException("Invalid amount."),
        JsonTokenType.Null => 0m,
        _ => throw new JsonException("Invalid amount."),
    };
    public override void Write(Utf8JsonWriter w, decimal v, JsonSerializerOptions o) => w.WriteNumberValue(v);
}

/// <summary>Accepts numbers / booleans for string properties (e.g. cost: 12.5 → "12.5").</summary>
public sealed class LenientStringConverter : JsonConverter<string>
{
    public override bool HandleNull => false;
    public override string? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
    {
        JsonTokenType.String => r.GetString(),
        JsonTokenType.Number => r.TryGetDecimal(out var d) ? d.ToString(CultureInfo.InvariantCulture) : r.GetDouble().ToString(CultureInfo.InvariantCulture),
        JsonTokenType.True => "1",
        JsonTokenType.False => "0",
        JsonTokenType.Null => null,
        _ => throw new JsonException("Invalid text value."),
    };
    public override void Write(Utf8JsonWriter w, string v, JsonSerializerOptions o) => w.WriteStringValue(v);
}
