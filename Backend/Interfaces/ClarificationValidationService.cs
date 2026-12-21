using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Services.Agent;

namespace NFA.Api.Services;

/// <summary>
/// Requirement 4 — validates a clarification response before the user submits it. The engine is
/// heuristic-first (deterministic category detection + adequacy checks against the five categories) and
/// calls the configured Azure OpenAI deployment only for borderline cases, where a context judgment adds
/// value. It never invents figures, never edits the user's text, and is purely advisory.
/// </summary>
public sealed class ClarificationValidationService(
    HttpClient http, IOptions<AgentOptions> options, ILogger<ClarificationValidationService> logger)
    : IClarificationValidationService
{
    private readonly AgentLlmOptions _llm = options.Value.Llm;

    // Category keyword banks (matched against the reviewer's question).
    private static readonly (string Category, string[] Words)[] Categories =
    {
        ("Cost Information", new[] { "cost", "lacs", "lakh", "amount", "price", "expense", "rupee", "₹", "value", "costing" }),
        ("Budget Information", new[] { "budget", "allocation", "allocated", "availability", "available", "source", "fund", "funding", "capex budget", "provision" }),
        ("Gain & Payback", new[] { "gain", "payback", "roi", "return", "clinker", "cement", "saving", "savings", "term", "recurring", "benefit per" }),
        ("Attachment Information", new[] { "attach", "attachment", "document", "documents", "quotation", "quote", "supporting", "technical", "drawing", "annexure", "enclose" }),
        ("Description Information", new[] { "objective", "background", "business challenge", "proposal", "approval", "intangible", "in-tangible", "benefit", "scope", "justification", "rationale", "describe", "explain", "detail" }),
    };

    private static readonly HashSet<string> Trivial = new(StringComparer.OrdinalIgnoreCase)
    { "ok", "okay", "done", "yes", "no", "na", "n/a", "nil", "noted", "fine", "completed", "changed", "updated", "corrected" };

    public async Task<ClarificationValidationDto> ValidateAsync(ClarificationValidationRequest req, CancellationToken ct)
    {
        var question = Strip(req.QuestionText);
        var response = Strip(req.ResponseText);
        var heuristic = Heuristic(question, response);

        // Only consult the LLM for the ambiguous middle ("Partially Complete"); Complete/Incomplete are
        // deterministic enough that an extra call would add latency without changing the outcome.
        if (_llm.IsEnabled && heuristic.Status == "Partially Complete")
        {
            var refined = await RefineWithLlmAsync(question, response, heuristic.Category, ct);
            if (refined is not null) return refined with { LlmUsed = true };
        }
        return heuristic;
    }

    // ---- Heuristic engine ---------------------------------------------------
    private static ClarificationValidationDto Heuristic(string question, string response)
    {
        var category = DetectCategory(question);
        var words = response.Split(new[] { ' ', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var hasNumber = Regex.IsMatch(response, @"\d");
        var missing = new List<string>();

        // Empty or trivial acknowledgements are never a real clarification response.
        if (response.Length == 0)
            return new ClarificationValidationDto("Incomplete", category, new[] { "A written response" },
                "Please describe how the raised point has been addressed.", "No response text was provided.", false);
        if (words.Length <= 2 && Trivial.Contains(response.Trim().TrimEnd('.')))
            return new ClarificationValidationDto("Incomplete", category,
                new[] { "A specific explanation addressing the clarification" },
                "Replace the brief acknowledgement with specifics that answer the reviewer's point.",
                "The response is a short acknowledgement rather than an explanation.", false);

        // Topical overlap between question and response.
        var overlap = Overlap(question, response);

        // Category-specific adequacy checks (never fabricate values — only flag what is absent).
        switch (category)
        {
            case "Cost Information":
            case "Gain & Payback":
                if (!hasNumber) missing.Add("The specific figure(s) the reviewer asked about");
                break;
            case "Budget Information":
                if (!Mentions(response, "budget", "allocat", "available", "source", "fund", "provision") && !hasNumber)
                    missing.Add("The budget source / allocation / availability");
                break;
            case "Attachment Information":
                if (!Mentions(response, "attach", "enclos", "upload", "quotation", "quote", "document", "annexure"))
                    missing.Add("A reference to the supporting document(s) attached");
                break;
            case "Description Information":
                if (words.Length < 12) missing.Add("A fuller explanation of the point raised");
                break;
            default:
                if (words.Length < 8) missing.Add("More detail addressing the reviewer's point");
                break;
        }
        if (overlap == 0 && words.Length < 25) missing.Add("A direct answer to what the reviewer asked");

        string status, explanation;
        if (missing.Count == 0 && words.Length >= 6)
        {
            status = "Complete";
            explanation = $"The response addresses the {category.ToLowerInvariant()} point with sufficient detail.";
        }
        else if (missing.Count >= 2 || words.Length < 4)
        {
            status = "Incomplete";
            explanation = $"The response does not yet cover the {category.ToLowerInvariant()} the reviewer asked about.";
        }
        else
        {
            status = "Partially Complete";
            explanation = $"The response partly addresses the {category.ToLowerInvariant()}, but some information is still missing.";
        }

        var suggestion = missing.Count == 0
            ? "The response looks adequate. Review once more, then submit."
            : "Add: " + string.Join("; ", missing) + ".";
        return new ClarificationValidationDto(status, category, missing, suggestion, explanation, false);
    }

    private static string DetectCategory(string question)
    {
        var best = "Description Information"; var bestHits = 0;
        foreach (var (cat, words) in Categories)
        {
            var hits = words.Count(w => question.Contains(w, StringComparison.OrdinalIgnoreCase));
            if (hits > bestHits) { bestHits = hits; best = cat; }
        }
        return bestHits == 0 ? "General" : best;
    }

    private static bool Mentions(string text, params string[] needles) =>
        needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));

    private static int Overlap(string a, string b)
    {
        var sa = Tokens(a); var sb = Tokens(b);
        sa.IntersectWith(sb);
        return sa.Count;
    }

    private static HashSet<string> Tokens(string s) =>
        new(Regex.Matches(s.ToLowerInvariant(), @"[a-z]{4,}").Select(m => m.Value)
            .Where(w => !Stop.Contains(w)), StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    { "this", "that", "with", "have", "will", "been", "from", "your", "please", "kindly", "regarding", "there", "which", "shall", "would", "about" };

    private static string Strip(string? html) =>
        Regex.Replace(html ?? string.Empty, "<[^>]*>", " ").Replace("&nbsp;", " ").Trim();

    // ---- Optional LLM refinement (borderline cases only) --------------------
    private const string SystemPrompt =
        "You validate whether a clarification RESPONSE adequately answers a reviewer's QUESTION about a capital "
        + "expenditure proposal. Judge meaning and context, not keywords. Never invent numbers. Reply ONLY with JSON: "
        + "{\"status\":\"Complete|Partially Complete|Incomplete\",\"missing\":[\"...\"],\"suggestion\":\"...\",\"explanation\":\"...\"}.";

    private async Task<ClarificationValidationDto?> RefineWithLlmAsync(string question, string response, string category, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(3, (int)_llm.TimeoutSeconds)));
            var url = $"{_llm.Endpoint.TrimEnd('/')}/openai/deployments/{Uri.EscapeDataString(_llm.Deployment)}/chat/completions?api-version={Uri.EscapeDataString(_llm.ApiVersion)}";
            using var httpReq = new HttpRequestMessage(HttpMethod.Post, url);
            httpReq.Headers.Add("api-key", _llm.ApiKey);
            httpReq.Content = JsonContent.Create(new
            {
                messages = new object[]
                {
                    new { role = "system", content = SystemPrompt },
                    new { role = "user", content = $"QUESTION: {question}\nRESPONSE: {response}" },
                },
                temperature = 0,
                max_tokens = 300,
                response_format = new { type = "json_object" },
            });
            using var res = await http.SendAsync(httpReq, cts.Token);
            if (!res.IsSuccessStatusCode) { logger.LogWarning("Clarification LLM returned {Status}; keeping heuristic", (int)res.StatusCode); return null; }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token));
            var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            if (content is null) return null;
            using var parsed = JsonDocument.Parse(content);
            var e = parsed.RootElement;
            var status = e.TryGetProperty("status", out var st) ? st.GetString() : null;
            if (status is not ("Complete" or "Partially Complete" or "Incomplete")) return null;
            var missing = e.TryGetProperty("missing", out var m) && m.ValueKind == JsonValueKind.Array
                ? m.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToList()
                : new List<string>();
            var suggestion = e.TryGetProperty("suggestion", out var sg) ? sg.GetString() ?? string.Empty : string.Empty;
            var explanation = e.TryGetProperty("explanation", out var ex) ? ex.GetString() ?? string.Empty : string.Empty;
            return new ClarificationValidationDto(status!, category, missing, suggestion, explanation, true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Clarification LLM refinement failed ({Message}); keeping heuristic", ex.Message);
            return null;
        }
    }
}
