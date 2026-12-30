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
/// runs the search in the selected financial year with the rights of the user (role: access to Find NFA; documents: units and own documents, as on Find NFA), and answers with text, counts, rows, document cards or an Excel file.
/// </summary>
public sealed class NafaAgentService(
    AgentQueryParser parser, AzureOpenAiInterpreter llm, AgentQueryRepository repo, INfaDocumentService documents,
    IUserDirectory directory, IAgentExportStore exports, IMemoryCache cache, IOptions<AgentOptions> options, TimeProvider clock,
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

    public async Task<AgentStartDto> StartAsync(CurrentUser user, CancellationToken ct)
    {
        EnsureEnabled();
        var current = CurrentYear();
        var years = (await FinancialYearsAsync(ct)).Keys.Append(current).Distinct().OrderByDescending(y => y).Select(y => new AgentNameDto(y, AgentQueryParser.FyLabel(y))).ToList();
        return new AgentStartDto(years, current, await MaySearchAsync(user, ct), _opt.ReadOnly);
    }

    private int CurrentYear() { var d = clock.GetLocalNow().DateTime; return d.Month >= 4 ? d.Year : d.Year - 1; }

    /// <summary>The role matrix (user type, rules, groups, individual rights) decides who may search: the same right as the page Find NFA.</summary>
    private Task<bool> MaySearchAsync(CurrentUser user, CancellationToken ct) => directory.HasAccessAsync(user, Forms.Logs, ct);
    private const string NoAccess = "Your role has no access to Find NFA, so I cannot show NFA data. Please ask your administrator. I can still answer questions on how to use the application.";

    public async Task<AgentReplyDto> ChatAsync(CurrentUser user, AgentChatRequest request, CancellationToken ct)
    {
        EnsureEnabled();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var year = request.FinancialYear ?? CurrentYear();
        var context = request.Context ?? new AgentFilterDto();
        context.FyStartYears = [];   // the selected year is added by RunAsync
        if (_opt.ReadOnly && AgentReadOnlyDb.AsksToChange(request.Message, _opt.BlockedCommands))
        {
            logger.LogWarning("NAFA refused a request to change data, user {User}", user.UserId);
            return new AgentReplyDto { Intent = "clarify", Filter = context, Chips = Chips(context), Suggestions = StartSuggestions(),
                Text = "I can only read NFA data. I cannot add, change, approve or delete anything. Please use the menu for that." };
        }
        var vocab = await VocabularyAsync(ct);

        var engine = parser.Name;
        AgentInterpretation? it = null;
        if (_opt.Llm.IsEnabled)
        {
            it = await llm.InterpretAsync(request.Message, vocab, today, ct);
            if (it is not null) { engine = llm.Name; AddColumns(it, parser.Parse(request.Message, vocab, today, year)); }
        }
        it ??= parser.Parse(request.Message, vocab, today, year);

        switch (it.Intent)
        {
            case "help": return Help(engine, context, request.Message);
            case "reset": return new AgentReplyDto { Intent = "reset", Engine = engine, Text = "Done – I've cleared the search. What would you like to find?", Suggestions = StartSuggestions() };
            case "unknown":
                return new AgentReplyDto
                {
                    Intent = "clarify", Engine = engine, Filter = context, Chips = Chips(context),
                    Text = "Sorry, I didn't catch that. You can ask for an NFA by its number, count NFAs, or list them by plant, department, type, cost, dates, creator, approver or status.",
                    Suggestions = context.IsEmpty ? StartSuggestions() : NarrowSuggestions(),
                };
        }

        AgentReplyDto Say(string text, List<string> suggestions) => new() { Intent = "clarify", Engine = engine, Filter = context, Chips = Chips(context), Text = text, Suggestions = suggestions };
        if (!await MaySearchAsync(user, ct)) return Say(NoAccess, ["Help"]);
        var otherYears = it.Filter.FyStartYears.Where(y => y != year).ToList();
        if (otherYears.Count > 0)
            return Say($"The selected financial year is {AgentQueryParser.FyLabel(year)}, and I only show NFAs of this year. To see FY {string.Join(", ", otherYears.Select(AgentQueryParser.FyLabel))}, please change the financial year at the top of this window.",
                otherYears.Count == 1 ? [$"Switch to FY {AgentQueryParser.FyLabel(otherYears[0])}"] : []);
        if (it.UnknownDepartment is { } unknown) return Say($"I couldn't find a department \"{unknown}\". Please use the name of the department master, for example: {string.Join(", ", vocab.Departments.Take(5).Select(d => d.Name))}.", ["Cost by department"]);

        var filter = it.Merge && !context.IsEmpty ? Merge(context, it.Filter) : it.Filter;
        if (it.AboutShown && it.Intent == "detail")
        {
            if (!context.HasDocument) return Say("Which NFA do you mean? Please give its number, for example \"cost of NFA 123\".", StartSuggestions());
            filter = context;
        }
        if (it.SameCreator)
        {
            var shown = context.HasDocument ? (await repo.ListAsync(user, WithYear(context, year), await FinancialYearsAsync(ct), 1, ct)).Rows.FirstOrDefault() : null;
            if (shown is null || shown.CreatedById <= 0) return Say("Please open one NFA first, for example \"NFA 123\". Then I can show the other NFAs of its creator.", StartSuggestions());
            filter = new AgentFilterDto { CreatedBy = shown.CreatedBy, CreatedByIds = [shown.CreatedById] };
        }
        if (it.MyDepartment) filter.Departments = [new(user.PrgId, vocab.Departments.FirstOrDefault(d => d.Id == user.PrgId)?.Name ?? user.DeptName)];
        if (it.MyUnit) { filter.PlantIds = [user.OuId]; filter.PlantNames = [user.OuName]; }
        if (it.CreatedByMe) { filter.CreatedBy = user.UserName; filter.CreatedByIds = [user.UserId]; }
        if (it.ApprovedByMe) { filter.ApprovedBy = user.UserName; filter.ApprovedByIds = [user.UserId]; }
        if (it.PendingWithMe) { filter.PendingWith = user.UserName; filter.PendingWithIds = [user.UserId]; }

        var problem = await ResolvePeopleAsync(filter, ct);
        if (problem is not null)
            return new AgentReplyDto { Intent = "clarify", Engine = engine, Filter = context, Chips = Chips(context), Text = problem, Suggestions = StartSuggestions() };

        var intent = it.Intent == "detail" && !filter.HasDocument ? "list" : it.Intent;
        var reply = await RunAsync(user, filter, intent, year, it.CostQuestion, it.Field, ct);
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
        if (!await MaySearchAsync(user, ct)) throw new ForbiddenException(NoAccess);
        return await RunAsync(user, filter, request.Intent, request.FinancialYear ?? CurrentYear(), false, null, ct);
    }

    public async Task<(byte[] Content, string FileName)> DownloadAsync(CurrentUser user, string exportId, CancellationToken ct) =>
        await exports.OpenAsync(user.UserId, exportId, ct)
        ?? throw new NotFoundException("This download has expired or belongs to another user. Ask NAFA to export again.");

    // ------------------------------------------------------------------ execution

    /// <summary>The only place where the year is set: every search is limited to the selected financial year.</summary>
    private static AgentFilterDto WithYear(AgentFilterDto f, int year) { f.FyStartYears = [year]; return f; }

    private async Task<AgentReplyDto> RunAsync(CurrentUser user, AgentFilterDto filter, string intent, int year, bool costQuestion, string? field, CancellationToken ct)
    {
        Sanitise(WithYear(filter, year));
        var fy = await FinancialYearsAsync(ct);
        var what = Describe(filter);
        var reply = new AgentReplyDto { Intent = intent, Filter = filter, Chips = Chips(filter) };

        switch (intent)
        {
            case "detail":
            {
                reply.Documents = await repo.DocumentsAsync(user, filter, fy, documents, ct);
                reply.Total = reply.Documents.Count;
                var nos = filter.DocumentNo ?? "no. " + string.Join(", ", filter.DocNumbers);
                var fyLabel = AgentQueryParser.FyLabel(year);
                reply.Text = reply.Documents.Count switch
                {
                    0 => $"I couldn't find NFA {nos} in FY {fyLabel} – it belongs to another year, doesn't exist, or you don't have access to it.",
                    1 => Answer(reply.Documents[0], field) ?? $"Here are the details of NFA {reply.Documents[0].Summary.DocumentNo}.",
                    _ => $"I found {reply.Documents.Count} NFAs with {nos} in FY {fyLabel}. Here they are:",
                };
                reply.Suggestions = reply.Documents.Count > 0 ? ["Download this in Excel", "Show other NFAs by the same creator", "What is its cost?"] : StartSuggestions();
                break;
            }
            case "count":
            {
                var (total, byStatus, byGroup, title, cost) = await repo.CountAsync(user, filter, fy, ct);
                reply.Total = total; reply.ByStatus = byStatus; reply.ByPlant = byGroup; reply.GroupTitle = title; reply.Cost = cost;
                reply.Text = total == 0
                    ? $"There are no NFAs{what}."
                    : costQuestion ? $"The total cost of {total.ToString("N0", In)} NFA{(total == 1 ? string.Empty : "s")}{what} is {Money(cost.Total)}. Average {Money(cost.Average)}, highest {Money(cost.Highest)}, lowest {Money(cost.Lowest)}."
                    : $"There {(total == 1 ? "is" : "are")} {total.ToString("N0", In)} NFA{(total == 1 ? string.Empty : "s")}{what}.";
                reply.Suggestions = total == 0 ? NarrowSuggestions() : ["Show the list", "Only approved", costQuestion ? "Cost by department" : "Total cost", "Download in Excel"];
                break;
            }
            case "export":
            {
                var more = await cache.GetOrCreateAsync("nafa:columns", e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10); return repo.MoreColumnsAsync(ct); }) ?? [];
                var rows = await repo.ExportRowsAsync(user, filter, fy, more, _opt.MaxExportRows + 1, ct);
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
                var bytes = XlsxWriter.Write("NFA Search", [.. AgentQueryRepository.ExportHeaders, .. more.Select(AgentQueryRepository.ColumnLabel)],
                    [.. AgentQueryRepository.ExportWidths, .. more.Select(_ => 20d)], rows, title);
                reply.Export = await exports.SaveAsync(user.UserId, $"NAFA_NFA_Search_{stamp:yyyyMMdd_HHmm}.xlsx", bytes, rows.Count, ct);
                reply.Text = $"Your Excel file is ready with {rows.Count.ToString("N0", In)} NFA{(rows.Count == 1 ? string.Empty : "s")}{what}." +
                             (truncated ? $" (Limited to the first {_opt.MaxExportRows:N0} rows – narrow the search for the rest.)" : string.Empty) +
                             $" The link is valid for {_opt.ExportTtlMinutes} minutes.";
                reply.Suggestions = ["Count by status", "Total cost", "Reset"];
                break;
            }
            default:
            {
                var (total, rows) = await repo.ListAsync(user, filter, fy, Math.Clamp(_opt.MaxChatRows, 5, 200), ct);
                reply.Intent = "list"; reply.Total = total; reply.Rows = rows;
                reply.Text = total switch
                {
                    0 => $"I found no NFAs{what}. Try removing a filter.",
                    _ when filter.Top is not null && filter.SortBy?.StartsWith("cost", StringComparison.Ordinal) == true => rows.Count == 1
                        ? $"The {(filter.SortBy == "cost_desc" ? "highest" : "lowest")} cost of {total.ToString("N0", In)} NFAs{what} has {rows[0].DocumentNo}: {Money(rows[0].Cost)}."
                        : $"Here are the {rows.Count} NFAs with the {(filter.SortBy == "cost_desc" ? "highest" : "lowest")} cost, of {total.ToString("N0", In)} NFAs{what}.",
                    _ when filter.Top is not null => $"Here are the {(filter.SortBy == "oldest" ? "first" : "latest")} {rows.Count} of {total.ToString("N0", In)} NFAs{what}.",
                    _ when total > rows.Count && filter.SortBy is not null => $"I found {total.ToString("N0", In)} NFAs{what}. Showing the first {rows.Count} – download Excel for all of them.",
                    _ when total > rows.Count => $"I found {total.ToString("N0", In)} NFAs{what}. Showing the latest {rows.Count} – download Excel for all of them.",
                    _ => $"I found {total.ToString("N0", In)} NFA{(total == 1 ? string.Empty : "s")}{what}.",
                };
                reply.Suggestions = total == 0 ? NarrowSuggestions() : ["Download in Excel", "Only approved", "Total cost", "How many by status?"];
                break;
            }
        }
        return reply;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>"₹ 54.05 Lacs", from 100 Lacs also in crore.</summary>
    public static string Money(decimal lacs) => $"₹ {lacs.ToString("N2", In)} Lacs{(Math.Abs(lacs) >= 100 ? $" ({(lacs / 100).ToString("N2", In)} Crore)" : string.Empty)}";

    /// <summary>One sentence for one value of an NFA; null = the whole card was asked for.</summary>
    public static string? Answer(AgentDocumentDto d, string? field)
    {
        var s = d.Summary;
        static string Day(DateTime? v) => v?.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture) ?? string.Empty;
        string Is(string label, string value) => value.Length == 0 ? $"NFA {s.DocumentNo} has no {label}." : $"The {label} of NFA {s.DocumentNo} is {value}.";
        return field switch
        {
            "cost" => Is("cost", Money(s.Cost)),
            "status" => Is("status", s.StatusText + (s.PendingWith.Length > 0 && s.Status is not (5 or 9) ? $"; it is with {s.PendingWith}" : string.Empty)),
            "pending" => s.PendingWith.Length > 0 && s.Status is not (5 or 9) ? $"NFA {s.DocumentNo} is with {s.PendingWith}." : $"NFA {s.DocumentNo} is with nobody; its status is {s.StatusText}.",
            "creator" => Is("creator", s.CreatedBy), "createdOn" => Is("creation date", Day(s.CreatedOn)),
            "approvedOn" => d.ApprovedOn is null ? $"NFA {s.DocumentNo} is not fully approved yet; its status is {s.StatusText}." : Is("final approval date", Day(d.ApprovedOn)),
            "department" => Is("department", s.Department), "plant" => Is("plant", s.Plant), "business" => Is("business", s.Business), "budget" => Is("budget", s.Budget),
            "type" => Is("NFA type", s.NfaType), "docType" => Is("document type", s.DocType), "subject" => Is("subject", $"\"{s.Title}\""), "year" => Is("financial year", s.FinancialYear),
            "attachments" => $"NFA {s.DocumentNo} has {d.Attachments} attachment{(d.Attachments == 1 ? string.Empty : "s")}.",
            _ => null,
        };
    }

    /// <summary>The language model does not know the newer filters; they always come from the built-in parser.</summary>
    private static void AddColumns(AgentInterpretation it, AgentInterpretation own)
    {
        it.Filter = Merge(own.Filter, it.Filter);
        it.CostQuestion = own.CostQuestion; it.Field = own.Field; it.MyDepartment = own.MyDepartment; it.MyUnit = own.MyUnit; it.SameCreator = own.SameCreator;
        it.UnknownDepartment = own.UnknownDepartment; it.AboutShown = own.AboutShown;
    }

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
            DocumentNo = add.DocumentNo ?? old.DocumentNo,
            Types = add.Types.Count > 0 ? [.. add.Types] : [.. old.Types],
            DocTypes = add.DocTypes.Count > 0 ? [.. add.DocTypes] : [.. old.DocTypes],
            Departments = add.Departments.Count > 0 ? [.. add.Departments] : [.. old.Departments],
            Businesses = add.Businesses.Count > 0 ? [.. add.Businesses] : [.. old.Businesses],
            Budget = add.Budget ?? old.Budget, Reference = add.Reference ?? old.Reference, Strategy = add.Strategy ?? old.Strategy,
            ByChangeDate = add.FromDate is not null || add.ToDate is not null ? add.ByChangeDate : old.ByChangeDate,
            SortBy = add.SortBy ?? old.SortBy, Top = add.Top ?? (add.SortBy is null ? old.Top : null),
            GroupBy = add.GroupBy,   // belongs to one question only
        };
        var limits = add.MinCost is not null || add.MaxCost is not null ? add : old;
        (f.MinCost, f.MaxCost, f.MinCostOver, f.MaxCostUnder) = (limits.MinCost, limits.MaxCost, limits.MinCostOver, limits.MaxCostUnder);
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
            case "docNo": f.DocumentNo = null; break;
            case "cost": f.MinCost = f.MaxCost = null; f.MinCostOver = f.MaxCostUnder = false; break;
            case "type": Without(f.Types, value); break;
            case "docType": Without(f.DocTypes, value); break;
            case "dept": Without(f.Departments, value); break;
            case "business": Without(f.Businesses, value); break;
            case "budget": f.Budget = null; break;
            case "ref": f.Reference = null; break;
            case "strategy": f.Strategy = null; break;
            case "sort": f.SortBy = null; f.Top = null; break;
        }
    }

    private static void Without(List<AgentNameDto> list, string id) => list.RemoveAll(x => x.Id.ToString(CultureInfo.InvariantCulture) == id);

    /// <summary>The financial year is no chip: it is selected at the top of the window and cannot be removed.</summary>
    public static List<AgentChipDto> Chips(AgentFilterDto f)
    {
        var c = new List<AgentChipDto>();
        if (f.DocumentNo is not null) c.Add(new("docNo", f.DocumentNo));
        if (f.DocNumbers.Count > 0) c.Add(new("doc", "NFA no. " + string.Join(", ", f.DocNumbers)));
        c.AddRange(f.PlantIds.Select((id, i) => new AgentChipDto($"plant:{id}", "Plant: " + (i < f.PlantNames.Count ? f.PlantNames[i] : id.ToString(CultureInfo.InvariantCulture)))));
        if (f.FromDate is not null || f.ToDate is not null) c.Add(new("dates", (f.ByChangeDate ? "Changed " : "Created ") + DateRange(f)));
        if (CostRange(f) is { } cost) c.Add(new("cost", "Cost " + cost));
        c.AddRange(f.Types.Select(x => new AgentChipDto($"type:{x.Id}", "Type: " + x.Name)));
        c.AddRange(f.DocTypes.Select(x => new AgentChipDto($"docType:{x.Id}", "Document type: " + x.Name)));
        c.AddRange(f.Departments.Select(x => new AgentChipDto($"dept:{x.Id}", "Department: " + x.Name)));
        c.AddRange(f.Businesses.Select(x => new AgentChipDto($"business:{x.Id}", "Business: " + x.Name)));
        if (f.Budget is not null) c.Add(new("budget", f.Budget == 1 ? "Budgeted" : "Unbudgeted"));
        if (f.Reference is not null) c.Add(new("ref", "Linked to " + f.Reference));
        if (f.Strategy is not null) c.Add(new("strategy", $"Release strategy {f.Strategy}"));
        if (f.SortBy is not null || f.Top is not null) c.Add(new("sort", SortText(f)));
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
        if (f.FromDate is not null || f.ToDate is not null) p.Add((f.ByChangeDate ? "changed " : "created ") + DateRange(f));
        if (CostRange(f) is { } cost) p.Add("with a cost " + cost);
        if (f.Types.Count > 0) p.Add("of type " + Names(f.Types));
        if (f.DocTypes.Count > 0) p.Add("of document type " + Names(f.DocTypes));
        if (f.Departments.Count > 0) p.Add("of department " + Names(f.Departments));
        if (f.Businesses.Count > 0) p.Add("of business " + Names(f.Businesses));
        if (f.Budget is not null) p.Add(f.Budget == 1 ? "budgeted" : "unbudgeted");
        if (f.Reference is not null) p.Add("linked to " + f.Reference);
        if (f.Strategy is not null) p.Add($"with release strategy {f.Strategy}");
        if (f.CreatedBy is not null) p.Add("created by " + f.CreatedBy);
        if (f.ApprovedBy is not null) p.Add("approved by " + f.ApprovedBy);
        if (f.PendingWith is not null) p.Add("pending with " + f.PendingWith);
        if (!string.IsNullOrWhiteSpace(f.Keyword)) p.Add($"about \"{f.Keyword}\"");
        return p.Count == 0 ? string.Empty : " " + string.Join(", ", p);
    }

    private static string Names(List<AgentNameDto> list) => string.Join(" or ", list.Select(x => x.Name).Distinct());

    private static string SortText(AgentFilterDto f)
    {
        var n = f.Top is { } top ? $"{top} " : string.Empty;
        return f.SortBy switch { "cost_desc" => $"{n}highest cost".Trim(), "cost_asc" => $"{n}lowest cost".Trim(), "oldest" => $"{n}oldest first".Trim(), _ => $"{n}latest" };
    }

    private static string? CostRange(AgentFilterDto f)
    {
        static string L(decimal v) => $"₹ {v.ToString("#,##0.##", In)} Lacs";
        return (f.MinCost, f.MaxCost) switch
        {
            (null, null) => null,
            ({ } a, { } b) when a == b => "of " + L(a),
            ({ } a, { } b) => $"from {L(a)} to {L(b)}",
            ({ } a, null) => (f.MinCostOver ? "above " : "from ") + L(a),
            (null, { } b) => (f.MaxCostUnder ? "below " : "up to ") + L(b),
        };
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
        if (f.DocumentNo is { Length: > 60 }) f.DocumentNo = f.DocumentNo[..60];
        if (f.Reference is { Length: > 60 }) f.Reference = f.Reference[..60];
        if (f.Budget is not (1 or 2)) f.Budget = null;
        if (f.Top is not (> 0 and <= 500)) f.Top = null;
        if (f.SortBy is not ("cost_desc" or "cost_asc" or "oldest")) f.SortBy = null;
        if (f.GroupBy is not ("plant" or "department" or "type" or "doctype" or "business" or "creator" or "budget" or "month" or "status")) f.GroupBy = null;
        if (AgentQueryParser.ParseDate(f.FromDate ?? string.Empty) is null) f.FromDate = null;
        if (AgentQueryParser.ParseDate(f.ToDate ?? string.Empty) is null) f.ToDate = null;
    }

    private Task<AgentVocabulary> VocabularyAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync("nafa:names", e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10); return repo.VocabularyAsync(ct); })!;

    private Task<Dictionary<int, List<string>>> FinancialYearsAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync("nafa:fy", e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10); return repo.FinancialYearsAsync(ct); })!;

    private static AgentReplyDto Help(string engine, AgentFilterDto context, string message) => new()
    {
        Intent = "help", Engine = engine, Filter = context, Chips = Chips(context),
        Text = (message.Trim().Length < 20 && !message.Contains("help", StringComparison.OrdinalIgnoreCase) ? "Hi! I'm NAFA, your NFA assistant. " : string.Empty) +
               "I can:\n• show an NFA by its number – just type the last digits, e.g. \"NFA 123\"\n" +
               "• count or list NFAs by plant, department, NFA type, document type, business, budget, dates, creator, approver or status\n" +
               "• answer on the cost – \"total cost of approved NFAs\", \"NFAs above 50 lakh\", \"top 5 by cost\", \"cost by department\"\n" +
               "• narrow the last result – \"only approved\", \"now for RGP plant\"\n" +
               "• give you the results in Excel – \"download in Excel\"\nI only show NFAs of the financial year selected at the top, and only those that you may see on Find NFA.",
        Suggestions = StartSuggestions(),
    };

    private static List<string> StartSuggestions() =>
        ["NFA 123", "How many NFAs are there?", "Total cost of approved NFAs", "NFAs above 50 lakh", "Cost by department", "My NFAs pending approval"];

    private static List<string> NarrowSuggestions() => ["Reset", "Total cost", "Last 30 days", "Help"];
}
