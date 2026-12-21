using System.Text.Json;

namespace NFA.Api.Payload;

/// <summary>Add / Edit body for a master table row: column name → value. Keys are validated against the table definition.</summary>
public sealed class MasterRowRequest
{
    public Dictionary<string, JsonElement> Values { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class MasterActiveRequest
{
    public int Active { get; set; }
}
