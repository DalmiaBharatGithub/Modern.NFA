using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services.Agent;

/// <summary>
/// Optional: asks an Azure OpenAI deployment to convert the question into NAFA's JSON filter.
/// Sent: the question, today's date and the plant names. NOT sent: any NFA record, user list or result.
/// Any failure (disabled, timeout, invalid JSON) returns null and NAFA falls back to the built-in parser.
/// </summary>
public sealed class AzureOpenAiInterpreter : IAgentInterpreter
{
    private readonly AgentLlmOptions _opt;
    private readonly HttpClient http;
    private readonly ILogger<AzureOpenAiInterpreter> logger;

    public string Name => "azure-openai";

    private const string SystemPrompt = """
        You convert questions about NFA (Note For Approval) documents into JSON for a search engine. Reply with ONE JSON object only:
        {"intent":"detail|count|list|export|help|reset|unknown","merge":bool,"docNumbers":[int],"fyStartYears":[int],"plants":[string],
         "fromDate":"yyyy-MM-dd|null","toDate":"yyyy-MM-dd|null","createdBy":"name|me|null","approvedBy":"name|me|null",
         "pendingWith":"name|me|null","statuses":[int],"keyword":"text|null"}
        Rules: docNumbers = the running NFA number the user typed (digits only). Indian financial year runs April-March; "FY26" or "2025-26" -> 2025.
        statuses: 0 draft, 1 pending/under approval, 5 rejected, 7 returned, 9 approved. dates refer to the NFA creation date.
        "merge": true when the user narrows the previous result ("only", "of these", "now in plant X") or asks to export/count the current result.
        plants: copy names exactly from the plant list given. Use "me" when the user means themself. Never invent values; use [] or null.
        """;

    public AzureOpenAiInterpreter(HttpClient http, IOptions<AgentOptions> options, ILogger<AzureOpenAiInterpreter> logger)
    {
        this.http = http;
        this.logger = logger;
        _opt = options.Value.Llm;
    }

    public async Task<AgentInterpretation?> InterpretAsync(string message, AgentVocabulary vocabulary, DateOnly today, CancellationToken ct)
    {
        if (!_opt.IsEnabled) return null;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(3, (int)_opt.TimeoutSeconds)));
            var url = $"{_opt.Endpoint.TrimEnd('/')}/openai/deployments/{Uri.EscapeDataString(_opt.Deployment)}/chat/completions?api-version={Uri.EscapeDataString(_opt.ApiVersion)}";
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add("api-key", _opt.ApiKey);
            var user = $"Today: {today:yyyy-MM-dd}\nPlants: {string.Join("; ", vocabulary.Plants.Select(p => p.Name).Take(300))}\nQuestion: {message}";
            req.Content = JsonContent.Create(new
            {
                messages = new object[] { new { role = "system", content = SystemPrompt }, new { role = "user", content = user } },
                temperature = 0,
                max_tokens = 400,
                response_format = new { type = "json_object" },
            });
            using var res = await http.SendAsync(req, cts.Token);
            if (!res.IsSuccessStatusCode)
            {
                logger.LogWarning("Azure OpenAI returned {Status}; using built-in parser", (int)res.StatusCode);
                return null;
            }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token));
            var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            return content is null ? null : Map(content, vocabulary);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Azure OpenAI interpretation failed ({Message}); using built-in parser", ex.Message);
            return null;
        }
    }

    /// <summary>Validates the model's JSON strictly – unknown values are dropped, never trusted.</summary>
    public static AgentInterpretation? Map(string json, AgentVocabulary vocabulary)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        string? Str(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;
        IEnumerable<long> Nums(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out _)).Select(x => x.GetInt64()) : [];

        var intent = Str("intent")?.ToLowerInvariant();
        if (intent is not ("detail" or "count" or "list" or "export" or "help" or "reset" or "unknown")) return null;
        var r = new AgentInterpretation { Intent = intent, Merge = e.TryGetProperty("merge", out var m) && m.ValueKind == JsonValueKind.True };
        var f = r.Filter;
        f.DocNumbers = Nums("docNumbers").Where(n => n is > 0 and < 10_000_000).Distinct().Take(20).ToList();
        f.FyStartYears = Nums("fyStartYears").Where(y => y is > 1990 and < 2100).Select(y => (int)y).Distinct().ToList();
        f.Statuses = Nums("statuses").Where(s => s is 0 or 1 or 5 or 7 or 9).Select(s => (int)s).Distinct().ToList();
        if (e.TryGetProperty("plants", out var pl) && pl.ValueKind == JsonValueKind.Array)
            foreach (var name in pl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()))
                foreach (var (id, pn) in vocabulary.Plants.Where(p => p.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
                    if (!f.PlantIds.Contains(id)) { f.PlantIds.Add(id); f.PlantNames.Add(pn.Trim()); }
        f.FromDate = ValidDate(Str("fromDate"));
        f.ToDate = ValidDate(Str("toDate"));
        string? Person(string n, Action me) { var v = Str(n); if (v is null) return null; if (v.Equals("me", StringComparison.OrdinalIgnoreCase)) { me(); return null; } return v.Length > 60 ? v[..60] : v; }
        f.CreatedBy = Person("createdBy", () => r.CreatedByMe = true);
        f.ApprovedBy = Person("approvedBy", () => r.ApprovedByMe = true);
        f.PendingWith = Person("pendingWith", () => r.PendingWithMe = true);
        var kw = Str("keyword"); f.Keyword = kw is { Length: > 60 } ? kw[..60] : kw;
        return r;
    }

    private static string? ValidDate(string? v) =>
        DateTime.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? v : null;
}
