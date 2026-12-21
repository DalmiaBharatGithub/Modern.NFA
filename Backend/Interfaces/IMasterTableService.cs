using System.Text.Json;
using NFA.Api.DTOs;
using NFA.Api.Models;

namespace NFA.Api.Interfaces;

/// <summary>Generic Add / Edit / Active / Inactive maintenance for the whitelisted master tables.</summary>
public interface IMasterTableService
{
    IReadOnlyList<MasterTableMetaDto> Catalog();
    MasterTableMetaDto Meta(string key);
    Task<IReadOnlyList<Dictionary<string, object?>>> ListAsync(string key, CancellationToken ct);
    Task<long> CreateAsync(CurrentUser by, string key, Dictionary<string, JsonElement> values, CancellationToken ct);
    Task UpdateAsync(CurrentUser by, string key, long id, Dictionary<string, JsonElement> values, CancellationToken ct);
    Task SetActiveAsync(CurrentUser by, string key, long id, int active, CancellationToken ct);
}
