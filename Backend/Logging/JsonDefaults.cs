using System.Text.Json;
using System.Text.Json.Serialization;

namespace NFA.Api.Logging;

/// <summary>Shared JSON settings (camelCase, matches the React client).</summary>
public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };
}
