using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Logging;

/// <summary>
/// Replaces the values of sensitive keys (password, token, authorization, cookie, secret, idToken …) with "***"
/// in JSON bodies; falls back to a regex for non-JSON text. Used before anything reaches a log file or the DB.
/// </summary>
public sealed partial class SensitiveDataMasker(IOptions<AppLoggingOptions> options) : ISensitiveDataMasker
{
    private const string Mask_ = "***";
    private readonly string[] _keys = options.Value.SensitiveKeys.Select(k => k.ToLowerInvariant()).ToArray();
    private readonly int _max = options.Value.MaxPayloadChars;

    [GeneratedRegex(@"(?i)(""?(?:password|passcode|pwd|token|accesstoken|refreshtoken|idtoken|authorization|cookie|secret|apikey)""?\s*[:=]\s*)(""[^""]*""|[^,&\s}]+)")]
    private static partial Regex KeyValue();

    [GeneratedRegex(@"(?i)bearer\s+[A-Za-z0-9\-_\.]+")]
    private static partial Regex Bearer();

    public string Mask(string? content)
    {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        // Bearer tokens first, so "Authorization: Bearer xyz" never leaves the token behind.
        content = Bearer().Replace(content, "Bearer " + Mask_);
        string result;
        try
        {
            var node = JsonNode.Parse(content);
            if (node is null) return string.Empty;
            MaskNode(node);
            result = node.ToJsonString(JsonDefaults.Options);
        }
        catch (JsonException)
        {
            result = KeyValue().Replace(content, m => m.Groups[1].Value + Mask_);
        }
        return result.Length > _max ? result[.._max] + "…[truncated]" : result;
    }

    private void MaskNode(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (IsSensitive(key)) obj[key] = Mask_;
                    else if (obj[key] is { } child) MaskNode(child);
                }
                break;
            case JsonArray arr:
                foreach (var item in arr) if (item is not null) MaskNode(item);
                break;
        }
    }

    private bool IsSensitive(string key)
    {
        var k = key.ToLowerInvariant();
        return _keys.Any(s => k.Contains(s));
    }
}
