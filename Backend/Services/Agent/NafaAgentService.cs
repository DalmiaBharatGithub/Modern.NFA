using System.Globalization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;
using NFA.Api.Models;
using NFA.Api.Payload;

namespace NFA.Api.Services.Agent;

/// <summary>
/// NAFA – the NFA chat assistant. Understands a question (built-in parser, optionally Azure OpenAI), resolves names,
/// runs the search with the user's NFA Logs visibility, and answers with text, counts, rows, document cards or an Excel file.
/// </summary>
public sealed class NafaAgentService(
    AgentQueryParser parser, AzureOpenAiInterpreter llm, AgentQueryRepository repo, INfaDocumentService documents,
    IAgentExportStore exports, IMemoryCache cache, IOptions<AgentOptions> options, TimeProvider clock,
    ILogger<NafaAgentService> logger) : INafaAgentService
{
    private readonly AgentOptions _opt = options.Value;
    private static readonly CultureInfo In = CultureInfo.GetCultureInfo("en-IN");
    private readonly AgentQueryParser parser = parser;
    private readonly AzureOpenAiInterpreter llm = llm;
    private readonly AgentQueryRepository repo = repo;
    private readonly INfaDocumentService documents = documents;
    private readonly IAgentExportStore exports = exports;
    private readonly IMemoryCache cache = cache;
    private readonly TimeProvider clock = clock;
    private readonly ILogger<NafaAgentService> logger = logger;

    public async Task<AgentReplyDto> ChatAsync(CurrentUser user, AgentChatRequest request, CancellationToken ct)
    {
        EnsureEnabled();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var vocab = new AgentVocabulary(await PlantsAsync(ct));

        var engine = parser.Name;
        AgentInterpretation? it = null;
        if (_opt.Llm.IsEnabled)
        {
            it = await llm.InterpretAsync(request.Message, vocab, today, ct);
            if (it is not null) engine = llm.Name;
        }
        it ??= parser.Parse(request.Message, vocab, today);

        var context = request.Context ?? new AgentFilterDto();
        switch (it.Intent)
        {
            case "help": return Help(engine, context, request.Message);
            case "reset": return new AgentReplyDto { Intent = "reset", Engine = engine, Text = "Done – I've cleared the search. What would you like to find?", Suggestions = StartSuggestions() };
            case "unknown":
                return new AgentReplyDto
                {
                    Intent = "clarify", Engine = engine, Filter = context, Chips = Chips(context),
                    Text = "Sorry, I didn't catch that. You can ask for an NFA by its number, count NFAs, or list them by financial year, plant, dates, creator, approver or status.",
                    Suggestions = context.IsEmpty ? StartSuggestions() : NarrowSuggestions(),
                };
        }

        var filter = it.Merge && !context.IsEmpty ? Merge(context, it.Filter) : it.Filter;
        if (it.CreatedByMe) { filter.CreatedBy = user.UserName; filter.CreatedByIds = [user.UserId]; }
        if (it.ApprovedByMe) { filter.ApprovedBy = user.UserName; filter.ApprovedByIds = [user.UserId]; }
        if (it.PendingWithMe) { filter.PendingWith = user.UserName; filter.PendingWithIds = [user.UserId]; }

        var problem = await ResolvePeopleAsync(filter, ct);
        if (problem is not null)
            return new AgentReplyDto { Intent = "clarify", Engine = engine, Filter = context, Chips = Chips(context), Text = problem, Suggestions = StartSuggestions() };

        var intent = it.Intent == "detail" && filter.DocNumbers.Count == 0 ? "list" : it.Intent;
        var reply = await RunAsync(user, filter, intent, ct);
        reply.Engine = engine;
        logger.LogInformation("NAFA {Intent} for user {User} via {Engine}: {Total} result(s)", intent, user.UserId, engine, reply.Total);
        return reply;
    }

    public async Task<AgentReplyDto> QueryAsync(CurrentUser user, AgentQueryRequest request, CancellationToken ct)
    {
        EnsureEnabled();
        var filter = request.Filter;
        if (!string.IsNullOrWhiteSpace(request.RemoveChip)) RemoveChip(filter, request.RemoveChip);
        var problem = await ResolvePeopleAsync(filter, ct);
        if (problem is not null) throw new BadRequestException(problem);
        return await RunAsync(user, filter, request.Intent, ct);
    }

    public async Task<(byte[] Content, string FileName)> DownloadAsync(CurrentUser user, string exportId, CancellationToken ct) =>
        await exports.OpenAsync(user.UserId, exportId, ct)
        ?? throw new NotFoundException("This download has expired or belongs to another user. Ask NAFA to export again.");

    // ------------------------------------------------------------------ execution

    private async Task<AgentReplyDto> RunAsync(CurrentUser user, AgentFilterDto filter, string intent, CancellationToken ct)
    {
        Sanitise(filter);
        var fy = await FinancialYearsAsync(ct);
        var what = Describe(filter);
        var reply = new AgentReplyDto { Intent = intent, Filter = filter, Chips = Chips(filter) };

        switch (intent)
        {
            case "detail":
            {
                reply.Documents = await repo.DocumentsAsync(user, filter, fy, documents, ct);
                reply.Total = reply.Documents.Count;
                var nos = string.Join(", ", filter.DocNumbers);
                reply.Text = reply.Documents.Count switch
                {
                    0 => $"I couldn't find NFA no. {nos}{(filter.DocNumbers.Count == 1 ? string.Empty : "s")} – it doesn't exist or you don't have access to it.",
                    1 => $"Here are the details of NFA {reply.Documents[0].Summary.DocumentNo}.",
                    _ => $"I found {reply.Documents.Count} NFAs with running no. {nos} (different years or types). Here they are:",
                };
                reply.Suggestions = reply.Documents.Count > 0 ? ["Download this in Excel", "Show other NFAs by the same creator"] : StartSuggestions();
                break;
            }
            case "count":
            {
                var (total, byStatus, byPlant) = await repo.CountAsync(user, filter, fy, ct);
                reply.Total = total; reply.ByStatus = byStatus; reply.ByPlant = byPlant;
                reply.Text = total == 0
                    ? $"There are no NFAs{what}."
                    : $"There {(total == 1 ? "is" : "are")} {total.ToString("N0", In)} NFA{(total == 1 ? string.Empty : "s")}{what}.";
                reply.Suggestions = total == 0 ? NarrowSuggestions() : ["Show the list", "Only approved", "Download in Excel"];
                break;
            }
            case "export":
            {
                var rows = await repo.ExportRowsAsync(user, filter, fy, _opt.MaxExportRows + 1, ct);
                var truncated = rows.Count > _opt.MaxExportRows;
                if (truncated) rows = rows.Take(_opt.MaxExportRows).ToList();
                reply.Total = rows.Count;
                if (rows.Count == 0)
                {
                    reply.Text = $"There's nothing to export – no NFAs{what}.";
                    reply.Suggestions = StartSuggestions();
                    break;
                }
                var stamp = clock.GetLocalNow().DateTime;
                var title = $"NFA search{(what.Length > 0 ? " –" + what : string.Empty)} · {rows.Count:N0} rows · {stamp:dd-MMM-yyyy HH:mm} · {user.UserName}";
                var bytes = XlsxWriter.Write("NFA Search", AgentQueryRepository.ExportHeaders, AgentQueryRepository.ExportWidths, rows, title);
                reply.Export = await exports.SaveAsync(user.UserId, $"NAFA_NFA_Search_{stamp:yyyyMMdd_HHmm}.xlsx", bytes, rows.Count, ct);
                reply.Text = $"Your Excel file is ready with {rows.Count.ToString("N0", In)} NFA{(rows.Count == 1 ? string.Empty : "s")}{what}." +
                             (truncated ? $" (Limited to the first {_opt.MaxExportRows:N0} rows – narrow the search for the rest.)" : string.Empty) +
                             $" The link is valid for {_opt.ExportTtlMinutes} minutes.";
                reply.Suggestions = ["Count by status", "Only pending", "Reset"];
                break;
            }
            default:
            {
                var (total, rows) = await repo.ListAsync(user, filter, fy, Math.Clamp(_opt.MaxChatRows, 5, 200), ct);
                reply.Intent = "list"; reply.Total = total; reply.Rows = rows;
                reply.Text = total switch
                {
                    0 => $"I found no NFAs{what}. Try removing a filter.",
                    _ when total > rows.Count => $"I found {total.ToString("N0", In)} NFAs{what}. Showing the latest {rows.Count} – download Excel for all of them.",
                    _ => $"I found {total.ToString("N0", In)} NFA{(total == 1 ? string.Empty : "s")}{what}.",
                };
                reply.Suggestions = total == 0 ? NarrowSuggestions() : ["Download in Excel", "Only approved", "Only pending", "How many by status?"];
                break;
            }
        }
        return reply;
    }

    // ------------------------------------------------------------------ helpers

    private void EnsureEnabled()
    {
        if (!_opt.Enabled) throw new ServiceUnavailableException("NAFA is switched off on this server.");
    }

    private async Task<string?> ResolvePeopleAsync(AgentFilterDto f, CancellationToken ct)
    {
        async Task<string?> One(string role, string? name, List<long> ids, Action<List<long>> set)
        {
            if (string.IsNullOrWhiteSpace(name) || ids.Count > 0) return null;
            var found = await repo.FindUsersAsync(name, ct);
            if (found.Count == 0) return $"I couldn't find a user matching \"{name}\" ({role}). Please check the spelling or use the login name, e.g. dash.santosh.";
            if (found.Count > 20) return $"\"{name}\" matches too many users ({role}). Please type more of the name.";
            set(found.Select(u => u.Id).ToList());
            return null;
        }
        return await One("created by", f.CreatedBy, f.CreatedByIds, v => f.CreatedByIds = v)
            ?? await One("approved by", f.ApprovedBy, f.ApprovedByIds, v => f.ApprovedByIds = v)
            ?? await One("pending with", f.PendingWith, f.PendingWithIds, v => f.PendingWithIds = v);
    }

    /// <summary>Narrowing: values in the new message replace the same kind of value from the previous search; everything else is kept.</summary>
    public static AgentFilterDto Merge(AgentFilterDto old, AgentFilterDto add)
    {
        var f = new AgentFilterDto
        {
            DocNumbers = add.DocNumbers.Count > 0 ? [.. add.DocNumbers] : [.. old.DocNumbers],
            FyStartYears = add.FyStartYears.Count > 0 ? [.. add.FyStartYears] : [.. old.FyStartYears],
            PlantIds = add.PlantIds.Count > 0 ? [.. add.PlantIds] : [.. old.PlantIds],
            PlantNames = add.PlantIds.Count > 0 ? [.. add.PlantNames] : [.. old.PlantNames],
            FromDate = add.FromDate ?? (add.ToDate is null ? old.FromDate : null),
            ToDate = add.ToDate ?? (add.FromDate is null ? old.ToDate : null),
            Statuses = add.Statuses.Count > 0 ? [.. add.Statuses] : [.. old.Statuses],
            Keyword = add.Keyword ?? old.Keyword,
        };
        var c = add.CreatedBy is not null ? add : old;
        f.CreatedBy = c.CreatedBy; f.CreatedByIds = [.. c.CreatedByIds];
        var a = add.ApprovedBy is not null ? add : old;
        f.ApprovedBy = a.ApprovedBy; f.ApprovedByIds = [.. a.ApprovedByIds];
        var p = add.PendingWith is not null ? add : old;
        f.PendingWith = p.PendingWith; f.PendingWithIds = [.. p.PendingWithIds];
        return f;
    }

    public static void RemoveChip(AgentFilterDto f, string key)
    {
        var (kind, value) = key.Contains(':') ? (key[..key.IndexOf(':')], key[(key.IndexOf(':') + 1)..]) : (key, string.Empty);
        switch (kind)
        {
            case "doc": f.DocNumbers.Clear(); break;
            case "fy": if (int.TryParse(value, out var y)) f.FyStartYears.Remove(y); else f.FyStartYears.Clear(); break;
            case "plant":
                if (int.TryParse(value, out var id)) { var i = f.PlantIds.IndexOf(id); if (i >= 0) { f.PlantIds.RemoveAt(i); if (i < f.PlantNames.Count) f.PlantNames.RemoveAt(i); } }
                break;
            case "dates": f.FromDate = null; f.ToDate = null; break;
            case "createdBy": f.CreatedBy = null; f.CreatedByIds = []; break;
            case "approvedBy": f.ApprovedBy = null; f.ApprovedByIds = []; break;
            case "pendingWith": f.PendingWith = null; f.PendingWithIds = []; break;
            case "status": if (int.TryParse(value, out var s)) f.Statuses.Remove(s); break;
            case "keyword": f.Keyword = null; break;
        }
    }

    public static List<AgentChipDto> Chips(AgentFilterDto f)
    {
        var c = new List<AgentChipDto>();
        if (f.DocNumbers.Count > 0) c.Add(new("doc", "NFA no. " + string.Join(", ", f.DocNumbers)));
        c.AddRange(f.FyStartYears.Select(y => new AgentChipDto($"fy:{y}", "FY " + AgentQueryParser.FyLabel(y))));
        c.AddRange(f.PlantIds.Select((id, i) => new AgentChipDto($"plant:{id}", "Plant: " + (i < f.PlantNames.Count ? f.PlantNames[i] : id.ToString(CultureInfo.InvariantCulture)))));
        if (f.FromDate is not null || f.ToDate is not null) c.Add(new("dates", "Created " + DateRange(f)));
        if (f.CreatedBy is not null) c.Add(new("createdBy", "Created by " + f.CreatedBy));
        if (f.ApprovedBy is not null) c.Add(new("approvedBy", "Approved by " + f.ApprovedBy));
        if (f.PendingWith is not null) c.Add(new("pendingWith", "Pending with " + f.PendingWith));
        c.AddRange(f.Statuses.Select(s => new AgentChipDto($"status:{s}", AgentQueryRepository.StatusText(s))));
        if (!string.IsNullOrWhiteSpace(f.Keyword)) c.Add(new("keyword", $"About \"{f.Keyword}\""));
        return c;
    }

    /// <summary>" created by X in FY 2025-26 at RGP …" (leading space, or empty).</summary>
    public static string Describe(AgentFilterDto f)
    {
        var p = new List<string>();
        if (f.Statuses.Count > 0) p.Add("with status " + string.Join(" or ", f.Statuses.Select(AgentQueryRepository.StatusText)));
        if (f.FyStartYears.Count > 0) p.Add("in FY " + string.Join(", ", f.FyStartYears.Select(AgentQueryParser.FyLabel)));
        if (f.PlantNames.Count > 0) p.Add("for " + string.Join(", ", f.PlantNames));
        if (f.FromDate is not null || f.ToDate is not null) p.Add("created " + DateRange(f));
        if (f.CreatedBy is not null) p.Add("created by " + f.CreatedBy);
        if (f.ApprovedBy is not null) p.Add("approved by " + f.ApprovedBy);
        if (f.PendingWith is not null) p.Add("pending with " + f.PendingWith);
        if (!string.IsNullOrWhiteSpace(f.Keyword)) p.Add($"about \"{f.Keyword}\"");
        return p.Count == 0 ? string.Empty : " " + string.Join(", ", p);
    }

    private static string DateRange(AgentFilterDto f)
    {
        static string D(string v) => DateTime.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);
        return (f.FromDate, f.ToDate) switch
        {
            ({ } a, { } b) when a == b => "on " + D(a),
            ({ } a, { } b) => $"between {D(a)} and {D(b)}",
            ({ } a, null) => "since " + D(a),
            (null, { } b) => "until " + D(b),
            _ => string.Empty,
        };
    }

    private static void Sanitise(AgentFilterDto f)
    {
        f.DocNumbers = f.DocNumbers.Where(n => n > 0).Distinct().Take(20).ToList();
        f.FyStartYears = f.FyStartYears.Where(y => y is > 1990 and < 2100).Distinct().Take(10).ToList();
        f.Statuses = f.Statuses.Where(s => s is 0 or 1 or 5 or 7 or 9).Distinct().ToList();
        if (f.Keyword is { Length: > 60 }) f.Keyword = f.Keyword[..60];
        if (AgentQueryParser.ParseDate(f.FromDate ?? string.Empty) is null) f.FromDate = null;
        if (AgentQueryParser.ParseDate(f.ToDate ?? string.Empty) is null) f.ToDate = null;
    }

    private Task<List<(int Id, string Name)>> PlantsAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync("nafa:plants", e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10); return repo.PlantsAsync(ct); })!;

    private Task<Dictionary<int, List<string>>> FinancialYearsAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync("nafa:fy", e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10); return repo.FinancialYearsAsync(ct); })!;

    private static AgentReplyDto Help(string engine, AgentFilterDto context, string message) => new()
    {
        Intent = "help", Engine = engine, Filter = context, Chips = Chips(context),
        Text = (message.Trim().Length < 20 && !message.Contains("help", StringComparison.OrdinalIgnoreCase) ? "Hi! I'm NAFA, your NFA assistant. " : string.Empty) +
               "I can:\n• show an NFA by its number – just type the last digits, e.g. \"NFA 123\"\n" +
               "• count NFAs by financial year, plant, dates or months, creator, approver or status\n" +
               "• narrow the last result – \"only approved\", \"now for RGP plant\"\n" +
               "• give you the results in Excel – \"download in Excel\"",
        Suggestions = StartSuggestions(),
    };

    private static List<string> StartSuggestions() =>
        ["NFA 123", "How many NFAs in this FY?", "My NFAs pending approval", "NFAs approved by me last month", "Count NFAs between April and June"];

    private static List<string> NarrowSuggestions() => ["Reset", "This FY", "Last 30 days", "Help"];
}
