using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services.Agent;

/// <summary>
/// Stores generated Excel files on disk for a short time. A file can be downloaded only by the user who created it
/// (owner id is stored next to the file) and only until it expires. Expired files are removed on every save.
/// </summary>
public sealed partial class AgentExportStore : IAgentExportStore
{
    private readonly AgentOptions _opt;
    private readonly IHostEnvironment _env;
    private readonly TimeProvider _clock;
    private readonly ILogger<AgentExportStore> _logger;

    public AgentExportStore(IOptions<AgentOptions> options, IHostEnvironment env, TimeProvider clock, ILogger<AgentExportStore> logger)
    {
        _opt = options.Value;
        _env = env;
        _clock = clock;
        _logger = logger;
    }

    private string Folder => Path.IsPathRooted(_opt.ExportFolder) ? _opt.ExportFolder : Path.Combine(_env.ContentRootPath,                              _opt.ExportFolder);

    [GeneratedRegex("^[a-f0-9]{32}$")] private static partial Regex IdRx();

    private sealed record Meta(long UserId, string FileName, DateTime ExpiresUtc);

    public async Task<AgentExportDto> SaveAsync(long userId, string fileName, byte[] content, int rows, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder);
        Purge();
        var id = Guid.NewGuid().ToString("N");
        var expires = _clock.GetUtcNow().UtcDateTime.AddMinutes(Math.Max(5, (int)_opt.ExportTtlMinutes));
        await File.WriteAllBytesAsync(Path.Combine(Folder, id + ".xlsx"), content, ct);
        await File.WriteAllTextAsync(Path.Combine(Folder, id + ".json"), JsonSerializer.Serialize(new Meta(userId, fileName, expires)), ct);
        return new AgentExportDto(id, fileName, rows, expires, $"/api/agent/exports/{id}");
    }

    public async Task<(byte[] Content, string FileName)?> OpenAsync(long userId, string id, CancellationToken ct)
    {
        if (!IdRx().IsMatch(id ?? string.Empty)) return null;
        var metaPath = Path.Combine(Folder, id + ".json");
        var dataPath = Path.Combine(Folder, id + ".xlsx");
        if (!File.Exists(metaPath) || !File.Exists(dataPath)) return null;
        var meta = JsonSerializer.Deserialize<Meta>(await File.ReadAllTextAsync(metaPath, ct));
        if (meta is null || meta.UserId != userId || meta.ExpiresUtc < _clock.GetUtcNow().UtcDateTime) return null;
        return (await File.ReadAllBytesAsync(dataPath, ct), meta.FileName);
    }

    private void Purge()
    {
        try
        {
            var now = _clock.GetUtcNow().UtcDateTime;
            foreach (var meta in Directory.EnumerateFiles(Folder, "*.json"))
            {
                var m = JsonSerializer.Deserialize<Meta>(File.ReadAllText(meta));
                if (m is null || m.ExpiresUtc < now)
                {
                    File.Delete(meta);
                    File.Delete(Path.ChangeExtension(meta, ".xlsx"));
                }
            }
        }
        catch (Exception ex) { _logger.LogWarning("Export clean-up failed: {Message}", ex.Message); }
    }
}
