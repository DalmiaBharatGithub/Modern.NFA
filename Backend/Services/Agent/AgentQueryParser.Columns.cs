using System.Globalization;
using System.Text.RegularExpressions;
using NFA.Api.DTOs;

namespace NFA.Api.Services.Agent;

/// <summary>The part of the parser for the cost and the other columns of NFA_DOCUMENT_MASTER.</summary>
public sealed partial class AgentQueryParser
{
    private const string CostWord = @"(?:costs?|costing|value|valued|amount|price|worth|spend|expenditure)";
    private const string Num = @"(?:(₹|rs\.?|inr)\s*)?(\d[\d,]*(?:\.\d+)?)\s*(lakhs?|lacs?|lac|l|crores?|cr|thousands?|k)?(?![\w/]|[-.]\d|\s+(?:" + Mon + @")\b)(?:\s*(?:rupees|rs\.?|inr))?";

    [GeneratedRegex(@"\b" + CostWord + @"\b|₹|\b(?:lakhs?|lacs?|crores?|rupees)\b")] private static partial Regex MoneyRx();
    [GeneratedRegex(@"\b(?:total|sum|average|avg|mean|overall)\b.*\b" + CostWord + @"\b|\b" + CostWord + @"\b.*\b(?:total|sum|average|avg)\b|\b(?:maximum|minimum|max|min)\s+(?:nfa\s+)?" + CostWord + @"\b")] private static partial Regex CostSumRx();

    private static string Take(string s, string pattern, Action<Match> found)
    {
        var x = Regex.Match(s, pattern);
        if (!x.Success) return s;
        found(x);
        return s.Remove(x.Index, x.Length).Insert(x.Index, " ");
    }

    /// <summary>Full NFA number, linked proposal, release strategy, budget.</summary>
    private static void ExtractNumbersAndBudget(ref string s, AgentFilterDto f)
    {
        s = Take(s, @"\b(?:linked\s+(?:to|with)|linked proposal|reference(?:\s+(?:to|no\.?|number))?|ref\.?(?:\s+no\.?)?)\s+(?:nfa\s+)?(?:no\.?\s+)?([a-z0-9&\-]*[/\d][a-z0-9&/\-]*)", x => f.Reference = x.Groups[1].Value.ToUpperInvariant());
        s = Take(s, @"(?<![\w/])([a-z][a-z0-9&\-]*(?:/[a-z0-9&\-]+)+/\d+)(?![\w/])", x => f.DocumentNo = x.Groups[1].Value.ToUpperInvariant());
        s = Take(s, @"\b(?:release\s+)?strategy\s*(?:id|code|no\.?|number)?\s*[:#]?\s*(\d{1,9})\b", x => f.Strategy = long.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture));
        s = Take(s, @"\b(?:un[\s-]?budgeted|non[\s-]?budgeted|not budgeted|without budget)\b", _ => f.Budget = 2);
        if (f.Budget is null) s = Take(s, @"\b(?:budgeted|in budget|with budget)\b", _ => f.Budget = 1);
    }

    // ------------------------------------------------------------------ cost (the table holds Lacs)

    /// <summary>"above 50 lakh", "between 10 and 50 lacs", "less than 1.5 crore", "cost = 25", "worth 2 cr".</summary>
    private static void ExtractCost(ref string s, AgentFilterDto f)
    {
        if (!MoneyRx().IsMatch(s) && !Regex.IsMatch(s, @"\d\s*(?:l|cr|k)\b")) return;
        s = Regex.Replace(s, @"(?<![\w/-])(\d+(?:\.\d+)?)-(\d+(?:\.\d+)?)\s*(lakhs?|lacs?|crores?|cr)\b", "between $1 and $2 $3");   // "10-50 lakh"
        s = Regex.Replace(s, @"\b(between|from)\s+between\b", "between");
        var lead = $@"(?:\b(?:nfa\s+)?{CostWord}\s+(?:is\s+|are\s+)?|\bof\s+)?";
        var done = false;
        s = Take(s, $@"{lead}\b(?:between|from)\s+{Num}\s*(?:and|to|till|-)\s*{Num}", x =>
        {
            var unit = x.Groups[6].Value;
            decimal a = Lacs(x.Groups[1].Value, x.Groups[2].Value, x.Groups[3].Success ? x.Groups[3].Value : unit), b = Lacs(x.Groups[4].Value, x.Groups[5].Value, unit);
            (f.MinCost, f.MaxCost) = a <= b ? (a, b) : (b, a);
            done = true;
        });
        if (done) return;

        s = Take(s, $@"{lead}(?:\b(?:not|no)\s+less\s+than|\bat\s*least|\bminimum(?:\s+of)?|\bmin\b|\bstarting\s+from|>=|\bfrom)\s*{Num}", x => { f.MinCost = Lacs(x); });
        s = Take(s, $@"{lead}(?:\b(?:not|no)\s+(?:more|greater)\s+than|\bat\s*most|\bmaximum(?:\s+of)?|\bmax\b|\bup\s*to|\bwithin|<=)\s*{Num}", x => { f.MaxCost = Lacs(x); });
        if (f.MinCost is null)
            s = Take(s, $@"{lead}(?:\babove|\bover|\b(?:more|greater|higher|bigger)\s+than|\bexceed(?:s|ing)?|\bbeyond|>)\s*{Num}", x => { f.MinCost = Lacs(x); f.MinCostOver = true; });
        if (f.MaxCost is null)
            s = Take(s, $@"{lead}(?:\bbelow|\bunder|\b(?:less|lower|smaller)\s+than|<)\s*{Num}", x => { f.MaxCost = Lacs(x); f.MaxCostUnder = true; });
        if (f.MinCost is not null || f.MaxCost is not null) return;

        // One value: "cost 25", "worth 2 crore", "NFAs of 50 lakh". "cost of 123" is a question about NFA 123, so "of" needs a unit.
        void Exactly(Match x) { f.MinCost = f.MaxCost = Lacs(x); }
        s = Take(s, $@"\b(?:nfa\s+)?{CostWord}\s*(?:is\s+|are\s+|=\s*|:\s*|equal\s+to\s+|equals\s+|exactly\s+)?{Num}", Exactly);
        if (f.MinCost is null)
            s = Take(s, @"\b(?:of|for|with|exactly|" + CostWord + @"\s+of)\s+(₹|rs\.?|inr)?\s*(\d[\d,]*(?:\.\d+)?)\s*(lakhs?|lacs?|lac|crores?|cr)\b", Exactly);
    }

    private static decimal Lacs(Match x) => Lacs(x.Groups[1].Value, x.Groups[2].Value, x.Groups[3].Value);

    /// <summary>In Lacs. Without a unit the number is in Lacs, as on the screens; 100,000 and more, or 1,000 and more with a rupee sign, are rupees.</summary>
    public static decimal Lacs(string currency, string number, string unit)
    {
        if (!decimal.TryParse(number.Replace(",", string.Empty), NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) return 0;
        var factor = unit.Trim() switch
        {
            { Length: > 0 } u when u.StartsWith("cr", StringComparison.Ordinal) => 100m,
            { Length: > 0 } u when u.StartsWith('l') => 1m,
            { Length: > 0 } => 0.01m,
            _ => v >= 100_000m || (currency.Length > 0 && v >= 1_000m) ? 0.00001m : 1m,
        };
        return Math.Round(Math.Min(v, 1_000_000_000_000m) * factor, 5);
    }

    // ------------------------------------------------------------------ order, first rows, groups

    private static void ExtractOrderAndGroup(ref string s, AgentInterpretation r)
    {
        var f = r.Filter;
        var groups = new (string Words, string Key)[]
        {
            (@"(?:nfa\s+)?doc(?:ument)?\s*types?", "doctype"), (@"departments?|dept", "department"), (@"plants?|units?|operating\s+units?|ou", "plant"), (@"(?:nfa\s+)?(?:types?|groups?)", "type"),
            (@"business(?:es)?", "business"), (@"creators?|owners?|initiators?|users?", "creator"), (@"budget", "budget"), (@"months?|monthly", "month"), (@"status(?:es)?", "status"),
        };
        foreach (var (words, key) in groups)
        {
            var hit = false;
            s = Take(s, $@"\b(?:(?:{words})[\s-]*wise|(?<!\b(?:approved|created|raised|initiated|submitted|prepared|made|composed|owned|pending|changed)\s+)(?:by|per|for each|each|for every|every)\s+(?:the\s+)?(?:{words}))\b", _ => hit = true);
            if (hit) { f.GroupBy = key; break; }
        }

        const string high = "highest|costliest|most expensive|expensive|largest|biggest|maximum|max", low = "lowest|cheapest|least|smallest|minimum|min", late = "latest|newest|recent|last", early = "oldest|earliest|first";
        var sum = CostSumRx().IsMatch(s);
        s = Take(s, $@"\b(?:top\s+(\d{{1,3}})(?:\s+(?:{high}))?|(\d{{1,3}})\s+(?:{high})|(?:{high})\s+(\d{{1,3}}))\b(?!\s*(?:lakh|lac|crore|cr\b|days?))", x => { f.SortBy = "cost_desc"; f.Top = First(x); });
        s = Take(s, $@"\b(?:(\d{{1,3}})\s+(?:{low})|(?:{low})\s+(\d{{1,3}}))\b(?!\s*(?:lakh|lac|crore|cr\b|days?))", x => { f.SortBy = "cost_asc"; f.Top = First(x); });
        s = Take(s, $@"\b(?:(\d{{1,3}})\s+(?:{late})|(?:{late})\s+(\d{{1,3}}))\s+(?:nfas?|documents?|ones?|proposals?)\b", x => f.Top = First(x));
        s = Take(s, $@"\b(?:(\d{{1,3}})\s+(?:{early})|(?:{early})\s+(\d{{1,3}}))\s+(?:nfas?|documents?|ones?|proposals?)\b", x => { f.SortBy = "oldest"; f.Top = First(x); });
        if (f.SortBy is null && !sum)
        {
            var single = Regex.IsMatch(s, @"\b(?:which|what)\s+(?:is|was|nfa|one|proposal|document)\b");
            s = Take(s, $@"\b(?:{high})\b", _ => f.SortBy = "cost_desc");
            if (f.SortBy is null) s = Take(s, @"\btop\b", _ => f.SortBy = "cost_desc");
            if (f.SortBy is null) s = Take(s, $@"\b(?:{low})\b", _ => f.SortBy = "cost_asc");
            if (f.SortBy is not null && single) f.Top = 1;
            if (f.SortBy is null) s = Take(s, @"\b(?:oldest|earliest)\b", _ => f.SortBy = "oldest");
        }
        if (f.Top is <= 0) f.Top = null;
        r.CostQuestion = sum || (f.SortBy is null && !f.HasDocument && f.MinCost is null && f.MaxCost is null && Regex.IsMatch(s, $@"\b{CostWord}\b") && !Regex.IsMatch(s, @"\blist\b")) || (f.GroupBy is not null && MoneyRx().IsMatch(s));
        r.Grouped = f.GroupBy is not null;
    }

    private static int First(Match x) => x.Groups.Cast<Group>().Skip(1).Where(g => g.Success).Select(g => int.Parse(g.Value, CultureInfo.InvariantCulture)).First();

    // ------------------------------------------------------------------ names of the masters

    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "it", "in", "all", "other", "others", "general", "new", "nfa", "nfas", "note", "and", "or", "of", "for", "no", "not", "my", "me", "us", "is", "on", "by", "to", "the", "open", "cost", "value", "status", "approval", "document", "documents", "budget", "plant", "unit", "type", "na", "none",
    };

    /// <summary>
    /// Departments, NFA types, document types and businesses by their name in the master, the longest name first ("CAPEX IT" before "CAPEX").
    /// A short or common name counts only next to its word ("IT department") or in capitals as written ("NFAs of IT").
    /// </summary>
    private static void ExtractNames(ref string s, string original, AgentInterpretation r, AgentVocabulary v)
    {
        var f = r.Filter;
        s = Take(s, @"\bmy\s+(?:department|dept)\b", _ => r.MyDepartment = true);
        s = Take(s, @"\bmy\s+(?:plant|unit|operating unit|ou)\b", _ => r.MyUnit = true);

        const string typeWord = @"(?<!\bdoc(?:ument)?\s*)(?:nfa\s+)?(?:types?|category)", docWord = @"doc(?:ument)?\s*types?", deptWord = "(?:department|dept)", businessWord = "business";
        var names = v.DocTypes.Select(x => (x, Word: docWord, Into: f.DocTypes, Order: 1)).Concat(v.Types.Select(x => (x, Word: typeWord, Into: f.Types, Order: 0)))
            .Concat(v.Departments.Concat(v.DepartmentAliases).Select(x => (x, Word: deptWord, Into: f.Departments, Order: 2))).Concat(v.Businesses.Select(x => (x, Word: businessWord, Into: f.Businesses, Order: 3)))
            .Select(x => (Name: Regex.Replace(x.x.Name.Trim().ToLowerInvariant(), @"\s+", " "), Written: x.x.Name.Trim(), x.x.Id, x.Word, x.Into, x.Order))
            .Where(x => x.Name.Length > 0 && x.Id > 0).OrderByDescending(x => x.Name.Length).ThenBy(x => x.Order).ToList();
        var taken = new Dictionary<string, (string Word, bool Near)>();   // the same name can stand for several codes, but only in one master
        foreach (var n in names)
        {
            var e = Regex.Escape(n.Name).Replace(@"\ ", @"\s+");
            var near = $@"(?:(?<![\w]){e}(?!\w)\s+{n.Word}\b|\b{n.Word}\s*(?:is|=|:|of|as)?\s*(?<![\w]){e}(?!\w))";
            if (taken.TryGetValue(n.Name, out var t)) { if (t.Word == n.Word) Put(n.Into, n.Id, n.Written); continue; }
            var hit = false;
            s = Take(s, near, _ => hit = true);
            // A business needs its word: "cement" is also a part of many plant names.
            if (!hit && n.Word != businessWord && !names.Any(o => o.Name == n.Name && o.Word != n.Word && Regex.IsMatch(original, $@"(?i)(?<!\w){e}(?!\w)\s+{o.Word}\b|\b{o.Word}\s*(?<!\w){e}(?!\w)"))
                && (n.Name.Length > 3 && !CommonWords.Contains(n.Name) || Regex.IsMatch(original, $@"(?<!\w){Regex.Escape(n.Written.ToUpperInvariant())}(?!\w)") && original != original.ToUpperInvariant()))
                s = Take(s, $@"(?<!\w){e}(?:s)?(?!\w)", _ => hit = true);
            if (!hit) continue;
            taken[n.Name] = (n.Word, true);
            Put(n.Into, n.Id, n.Written);
        }
        // A department that nobody knows must not be left out silently: the answer would be about all departments.
        if (f.Departments.Count == 0 && !r.MyDepartment && f.GroupBy != "department" &&
            Regex.Match(s, @"\b(?:for|in|of|from|by)\s+(?:the\s+)?((?:[a-z&]+\s+){1,3}?)(?:department|dept)\b") is { Success: true } x
            && !x.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => CommonWords.Contains(w) || w is "same" or "each" or "every" or "which" or "this"))
            r.UnknownDepartment = x.Groups[1].Value.Trim();
    }

    private static void Put(List<AgentNameDto> list, int id, string name) { if (list.All(x => x.Id != id) && list.Count < 50) list.Add(new AgentNameDto(id, name)); }

    // ------------------------------------------------------------------ one value of one NFA

    private static readonly (string Pattern, string Field)[] FieldWords =
    [
        (@"\b(?:cost|value|amount|price|worth)\b", "cost"), (@"\bpending\s+with|\bwho\s+(?:has|is|will|should)\b|\bwhose\b|\bwhere\s+is\b", "pending"),
        (@"\bwho\s+(?:created|raised|initiated|made|submitted)|\b(?:owner|creator|initiator|created by)\b", "creator"), (@"\bwhen\b.*\bapproved\b|\bapproval\s+date\b|\bapproved\s+on\b", "approvedOn"),
        (@"\bwhen\b.*\b(?:created|raised|submitted)\b|\b(?:creation|created)\s+(?:date|on)\b", "createdOn"),
        (@"\bdoc(?:ument)?\s*type\b", "docType"), (@"\btype\b", "type"), (@"\b(?:department|dept)\b", "department"), (@"\b(?:plant|unit|ou)\b", "plant"), (@"\bbusiness\b", "business"),
        (@"\b(?:un)?budget(?:ed)?\b", "budget"), (@"\b(?:subject|title|proposal)\b", "subject"), (@"\battachments?|\bfiles?\b", "attachments"), (@"\b(?:financial year|fy)\b", "year"),
        (@"\bstatus\b|\bis\b.*\b(?:approved|pending|rejected|returned)\b", "status"),
    ];

    private static string? AskedField(string m) => Regex.IsMatch(m, @"\b(?:details?|everything|all)\b") ? null
        : FieldWords.Where(x => Regex.IsMatch(m, x.Pattern)).Select(x => x.Field).FirstOrDefault();
}
