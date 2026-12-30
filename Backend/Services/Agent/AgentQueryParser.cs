using System.Globalization;
using System.Text.RegularExpressions;
using NFA.Api.DTOs;
using NFA.Api.Interfaces;

namespace NFA.Api.Services.Agent;

/// <summary>What NAFA understood from one message.</summary>
public sealed class AgentInterpretation
{
    /// <summary>detail | count | list | export | help | reset | unknown</summary>
    public string Intent { get; set; } = "unknown";
    /// <summary>true = apply on top of the previous result (narrowing); false = new search.</summary>
    public bool Merge { get; set; }
    public AgentFilterDto Filter { get; set; } = new();
    /// <summary>"me" was used for creator / approver / pending-with.</summary>
    public bool CreatedByMe { get; set; }
    public bool ApprovedByMe { get; set; }
    public bool PendingWithMe { get; set; }
    public bool MyDepartment { get; set; }
    public bool MyUnit { get; set; }
    /// <summary>"by the same creator": the creator of the NFA shown before.</summary>
    public bool SameCreator { get; set; }
    /// <summary>The question is about money: total, average, or cost by something.</summary>
    public bool CostQuestion { get; set; }
    public bool Grouped { get; set; }
    /// <summary>The one value asked for an NFA ("cost of NFA 123"); empty = the whole card.</summary>
    public string? Field { get; set; }
    public string? UnknownDepartment { get; set; }
    /// <summary>"What is its cost?": about the NFA shown before.</summary>
    public bool AboutShown { get; set; }
}

/// <summary>Names the parser can recognise (loaded from the database by the service).</summary>
public sealed record AgentVocabulary(IReadOnlyList<(int Id, string Name)> Plants)
{
    public IReadOnlyList<AgentNameDto> Departments { get; init; } = [];
    /// <summary>The names of the departments in HR4U (NF_FUNCTION_HRNM) with the code of the department.</summary>
    public IReadOnlyList<AgentNameDto> DepartmentAliases { get; init; } = [];
    public IReadOnlyList<AgentNameDto> Types { get; init; } = [];
    public IReadOnlyList<AgentNameDto> DocTypes { get; init; } = [];
    public IReadOnlyList<AgentNameDto> Businesses { get; init; } = [];
}

/// <summary>
/// Built-in, offline language understanding for NAFA. Deterministic and unit-tested; no data leaves the server.
/// Supports: NFA number (running number only), counts, lists, Excel export, FY, plant, date / month ranges,
/// created by, approved by, pending with, status, keyword, cost, department, types, business, budget, linked proposal, release strategy,
/// highest / lowest, totals by group, and narrowing of the previous result.
/// </summary>
public sealed partial class AgentQueryParser : IAgentInterpreter
{
    public string Name => "built-in";

    private const string Mon = "jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?";
    private const string DatePattern =
        @"\d{4}-\d{1,2}-\d{1,2}|\d{1,2}[-/.]\d{1,2}[-/.]\d{2,4}|\d{1,2}(?:st|nd|rd|th)?[\s-]+(?:" + Mon + @")[\s,-]+\d{4}|(?:" + Mon + @")\s+\d{1,2}(?:st|nd|rd|th)?,?\s+\d{4}";
    private const string NameStop =
        @"(?=\s+(?:and|in|for|at|from|between|during|on|with|which|that|who|where|approved|created|raised|initiated|pending|plant|unit|fy|financial|this|last|since|after|before|till|until|upto|status|whose|only|of|to|excel|export|download)\b|[,.?!;]|$)";

    private static readonly string[] GenericPlantWords =
        ["plant", "unit", "cement", "cements", "works", "work", "limited", "ltd", "dalmia", "bharat", "office", "the", "and", "of", "corporate", "india", "private", "pvt"];

    [GeneratedRegex(@"\b(reset|clear|start over|new search|forget)\b")] private static partial Regex ResetRx();
    [GeneratedRegex(@"^\s*(hi|hello|hey|namaste|good (morning|afternoon|evening))\b[\s!.]*$")] private static partial Regex GreetRx();
    [GeneratedRegex(@"\b(help|what can you do|how to use|examples?)\b")] private static partial Regex HelpRx();
    [GeneratedRegex(@"\b(excel|xlsx|export|download|spreadsheet|sheet)\b")] private static partial Regex ExportRx();
    [GeneratedRegex(@"\b(how many|count|number of|total|no\. of|no of|sum|average|avg)\b")] private static partial Regex CountRx();
    [GeneratedRegex(@"\b(list|show|find|search|which|give|display|get|fetch|all)\b")] private static partial Regex ListRx();
    [GeneratedRegex(@"^\s*(only|just|and|also|now|narrow|filter|then|of these|among|within|out of)\b|\b(these|them|those|this list|the above|above results|current results|same)\b")] private static partial Regex NarrowRx();
    /// <summary>"Show the list" after a count: the list of what was counted.</summary>
    [GeneratedRegex(@"^\s*(?:(?:show|give|see|open|display|get)\s+)?(?:me\s+)?(?:the\s+|this\s+|that\s+)?list\s*[.!?]*$")] private static partial Regex ShowListRx();
    [GeneratedRegex(@"\bsame\s+(?:creator|owner|initiator|person|user)\b")] private static partial Regex SameCreatorRx();

    [GeneratedRegex(@"\b(?:this|current)\s+(?:fy|financial year)\b")] private static partial Regex FyThisRx();
    [GeneratedRegex(@"\b(?:last|previous|prev)\s+(?:fy|financial year)\b")] private static partial Regex FyLastRx();
    [GeneratedRegex(@"\b(?:fy|financial year|f\.y\.)\s*'?\s*(\d{2,4})(?:\s*[-/]\s*(\d{2,4}))?")] private static partial Regex FyRx();
    [GeneratedRegex(@"\b(20\d{2})\s*[-/]\s*(\d{2}|20\d{2})\b")] private static partial Regex FyBareRx();

    public Task<AgentInterpretation?> InterpretAsync(string message, AgentVocabulary vocabulary, DateOnly today, CancellationToken ct) =>
        Task.FromResult<AgentInterpretation?>(Parse(message, vocabulary, today));

    /// <param name="financialYear">Start of the selected financial year: a month without a year is a month of this one.</param>
    public AgentInterpretation Parse(string message, AgentVocabulary vocabulary, DateOnly today, int? financialYear = null)
    {
        var original = Regex.Replace(message ?? string.Empty, @"\s+", " ").Trim();
        var m = Regex.Replace((message ?? string.Empty).ToLowerInvariant(), @"\s+", " ").Trim();
        var r = new AgentInterpretation();
        if (m.Length == 0 || GreetRx().IsMatch(m)) { r.Intent = "help"; return r; }
        if (ResetRx().IsMatch(m)) { r.Intent = "reset"; return r; }

        var f = r.Filter;
        var rest = m;

        ExtractFinancialYears(ref rest, f, today);
        if (SameCreatorRx().IsMatch(m)) return new AgentInterpretation { Intent = "list", SameCreator = true };
        ExtractNumbersAndBudget(ref rest, f);
        ExtractCost(ref rest, f);
        ExtractDates(ref rest, f, today, financialYear);
        ExtractOrderAndGroup(ref rest, r);
        // "my department" first: "my" alone means that I created the NFA.
        var mine = Regex.Replace(rest, @"\bmy (department|dept|plant|unit|operating unit|ou)\b", "MY $1");
        ExtractPeople(ref mine, r);
        rest = mine.Replace("MY ", "my ");
        ExtractStatuses(ref rest, f);
        ExtractKeyword(ref rest, f);
        ExtractNames(ref rest, original, r, vocabulary);
        ExtractPlants(rest, f, vocabulary);
        ExtractDocNumbers(rest, f);
        if (f.HasDocument && !ExportRx().IsMatch(m) && !CountRx().IsMatch(m))
        {
            // "Is NFA 123 approved?" asks for the status; it does not search approved NFAs only.
            r.Field = AskedField(m);
            f.Statuses.Clear(); f.Budget = null; f.SortBy = null; f.Top = null; f.GroupBy = null;
            r.CostQuestion = r.Grouped = false;
        }
        else if (Regex.IsMatch(m, @"\b(?:its|this nfa|that nfa|this one|that one)\b")) { r.AboutShown = true; r.Field = AskedField(m); }

        var hasFilters = !f.IsEmpty || r.CreatedByMe || r.ApprovedByMe || r.PendingWithMe || r.MyDepartment || r.MyUnit || r.UnknownDepartment is not null;
        if (ExportRx().IsMatch(m)) r.Intent = "export";
        else if (r.AboutShown && !hasFilters) r.Intent = "detail";
        else if (CountRx().IsMatch(m) || r.Grouped || r.CostQuestion) r.Intent = "count";
        else if (f.HasDocument) r.Intent = "detail";
        else if (hasFilters || ListRx().IsMatch(m)) r.Intent = "list";
        else if (HelpRx().IsMatch(m)) r.Intent = "help";
        else r.Intent = "unknown";

        // Narrowing: explicit words, or an export / count / list with no new search words at all.
        r.Merge = NarrowRx().IsMatch(m) || (r.Intent is "export" && !hasFilters) || (r.Intent is "count" && !hasFilters && !Regex.IsMatch(m, @"\bnfas?\b")) || (r.Intent is "list" && !hasFilters && ShowListRx().IsMatch(m));
        return r;
    }

    // ------------------------------------------------------------------ financial year

    private static void ExtractFinancialYears(ref string s, AgentFilterDto f, DateOnly today)
    {
        var current = today.Month >= 4 ? today.Year : today.Year - 1;
        if (FyThisRx().IsMatch(s)) { Add(f.FyStartYears, current); s = FyThisRx().Replace(s, " "); }
        if (FyLastRx().IsMatch(s)) { Add(f.FyStartYears, current - 1); s = FyLastRx().Replace(s, " "); }
        s = FyRx().Replace(s, x =>
        {
            var y = FyStart(x.Groups[1].Value, x.Groups[2].Success ? x.Groups[2].Value : null);
            if (y is { } v) Add(f.FyStartYears, v);
            return " ";
        });
        s = FyBareRx().Replace(s, x =>
        {
            var a = int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture);
            var b = int.Parse(x.Groups[2].Value, CultureInfo.InvariantCulture) % 100;
            if ((a + 1) % 100 != b) return x.Value; // e.g. 2026-05 is not a FY
            Add(f.FyStartYears, a);
            return " ";
        });
    }

    /// <summary>"2025-26" / "25-26" / "2526" → 2025; "FY26" / "FY 2026" (single year = year in which the FY ends) → 2025.</summary>
    public static int? FyStart(string first, string? second)
    {
        if (!int.TryParse(first, out var a)) return null;
        if (second is not null && int.TryParse(second, out var b))
        {
            if (a < 100) a += 2000;
            return (a + 1) % 100 == b % 100 ? a : null;
        }
        if (first.Length == 4 && (a / 100 + 1) % 100 == a % 100) // compact "2526" / "2223" (legacy NFA numbers)
            return 2000 + a / 100;
        if (a < 100) return 2000 + a - 1;            // FY26 → 2025-26
        return a is > 2000 and < 2100 ? a - 1 : null; // FY 2026 → 2025-26
    }

    /// <summary>Start year of a stored NDM_DOC_YEAR value ("2025-26", "2526", "FY26", "25-26").</summary>
    public static int? FyStartFromStored(string stored)
    {
        var v = stored.Trim().ToLowerInvariant();
        var bare = FyBareRx().Match(v);
        if (bare.Success) return FyStart(bare.Groups[1].Value, bare.Groups[2].Value);
        var two = Regex.Match(v, @"^(\d{2})\s*-\s*(\d{2})$");
        if (two.Success) return FyStart(two.Groups[1].Value, two.Groups[2].Value);
        var fy = Regex.Match(v, @"fy\s*(\d{2,4})");
        if (fy.Success) return FyStart(fy.Groups[1].Value, null);
        return Regex.IsMatch(v, @"^\d{4}$") ? FyStart(v, null) : null;
    }

    public static string FyLabel(int start) => $"{start}-{(start + 1) % 100:00}";

    // ------------------------------------------------------------------ dates

    private static void ExtractDates(ref string s, AgentFilterDto f, DateOnly today, int? fy = null)
    {
        // "changed in May", "modified since 1 June": the date of the last change
        var byChange = Regex.IsMatch(s, @"\b(?:changed|modified|updated|edited)\s+(?:in|on|during|between|from|since|after|before|till|until|today|yesterday|this|last)\b");
        int GuessYear(int month, DateOnly day) => fy is { } start ? (month >= 4 ? start : start + 1) : month <= day.Month ? day.Year : day.Year - 1;
        DateOnly? from = null, to = null;

        // explicit date range
        s = Regex.Replace(s, $@"\b(?:between|from)\s+({DatePattern})\s+(?:and|to|till|until|upto|-)\s+({DatePattern})", x =>
        {
            from = ParseDate(x.Groups[1].Value); to = ParseDate(x.Groups[2].Value); return " ";
        });
        // month range: "between april and june 2026", "from apr 2026 to jun 2026"
        s = Regex.Replace(s, $@"\b(?:between|from)\s+({Mon})(?:\s+(\d{{4}}))?\s+(?:and|to|till|until|upto|-)\s+({Mon})(?:\s+(\d{{4}}))?\b", x =>
        {
            var m1 = MonthNo(x.Groups[1].Value); var m2 = MonthNo(x.Groups[3].Value);
            int? y1 = x.Groups[2].Success ? int.Parse(x.Groups[2].Value) : null;
            int? y2 = x.Groups[4].Success ? int.Parse(x.Groups[4].Value) : null;
            var endYear = y2 ?? y1 ?? GuessYear(m2, today);
            var startYear = y1 ?? (m1 <= m2 ? endYear : endYear - 1);
            from = new DateOnly(startYear, m1, 1);
            to = new DateOnly(endYear, m2, DateTime.DaysInMonth(endYear, m2));
            return " ";
        });
        // open ranges
        s = Regex.Replace(s, $@"\b(?:since|after|from)\s+({DatePattern})", x => { from = ParseDate(x.Groups[1].Value); return " "; });
        s = Regex.Replace(s, $@"\b(?:before|till|until|upto|up to)\s+({DatePattern})", x => { to = ParseDate(x.Groups[1].Value); return " "; });
        s = Regex.Replace(s, $@"\bon\s+({DatePattern})", x => { from = to = ParseDate(x.Groups[1].Value); return " "; });
        // single month: "in may 2026", "during june"
        s = Regex.Replace(s, $@"\b(?:in|during|for|of)\s+({Mon})(?:\s+(\d{{4}}))?\b", x =>
        {
            var mo = MonthNo(x.Groups[1].Value);
            var y = x.Groups[2].Success ? int.Parse(x.Groups[2].Value) : GuessYear(mo, today);
            from = new DateOnly(y, mo, 1); to = new DateOnly(y, mo, DateTime.DaysInMonth(y, mo));
            return " ";
        });
        // relative
        if (Regex.IsMatch(s, @"\btoday\b")) { from = to = today; s = Regex.Replace(s, @"\btoday\b", " "); }
        if (Regex.IsMatch(s, @"\byesterday\b")) { from = to = today.AddDays(-1); s = Regex.Replace(s, @"\byesterday\b", " "); }
        if (Regex.IsMatch(s, @"\bthis month\b")) { from = new DateOnly(today.Year, today.Month, 1); to = today; s = Regex.Replace(s, @"\bthis month\b", " "); }
        if (Regex.IsMatch(s, @"\b(?:last|previous) month\b"))
        {
            var p = today.AddMonths(-1);
            from = new DateOnly(p.Year, p.Month, 1); to = new DateOnly(p.Year, p.Month, DateTime.DaysInMonth(p.Year, p.Month));
            s = Regex.Replace(s, @"\b(?:last|previous) month\b", " ");
        }
        if (Regex.IsMatch(s, @"\bthis week\b")) { from = today.AddDays(-(((int)today.DayOfWeek + 6) % 7)); to = today; s = Regex.Replace(s, @"\bthis week\b", " "); }
        if (Regex.IsMatch(s, @"\bthis year\b")) { from = new DateOnly(today.Year, 1, 1); to = today; s = Regex.Replace(s, @"\bthis year\b", " "); }
        s = Regex.Replace(s, @"\b(?:last|past|previous)\s+(\d{1,3})\s+days?\b", x =>
        {
            from = today.AddDays(-int.Parse(x.Groups[1].Value) + 1); to = today; return " ";
        });

        if (from is { } a && to is { } b && b < a) (from, to) = (b, a);
        if (from is not null) f.FromDate = from.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (to is not null) f.ToDate = to.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        f.ByChangeDate = byChange && (from is not null || to is not null);
    }

    private static int MonthNo(string m) => m[..3] switch
    {
        "jan" => 1, "feb" => 2, "mar" => 3, "apr" => 4, "may" => 5, "jun" => 6,
        "jul" => 7, "aug" => 8, "sep" => 9, "oct" => 10, "nov" => 11, _ => 12,
    };

    /// <summary>Indian day-first formats plus ISO and "1 Apr 2026" / "Apr 1, 2026".</summary>
    public static DateOnly? ParseDate(string v)
    {
        v = Regex.Replace(v.Trim(), @"(\d)(st|nd|rd|th)\b", "$1").Replace(",", " ");
        v = Regex.Replace(v, @"\s+", " ");
        var iso = Regex.Match(v, @"^(\d{4})-(\d{1,2})-(\d{1,2})$");
        if (iso.Success) return Safe(int.Parse(iso.Groups[1].Value), int.Parse(iso.Groups[2].Value), int.Parse(iso.Groups[3].Value));
        var dmy = Regex.Match(v, @"^(\d{1,2})[-/.](\d{1,2})[-/.](\d{2,4})$");
        if (dmy.Success)
        {
            var y = int.Parse(dmy.Groups[3].Value); if (y < 100) y += 2000;
            return Safe(y, int.Parse(dmy.Groups[2].Value), int.Parse(dmy.Groups[1].Value));
        }
        var dMonY = Regex.Match(v, $@"^(\d{{1,2}})[\s-]+({Mon})[a-z]*[\s-]+(\d{{4}})$");
        if (dMonY.Success) return Safe(int.Parse(dMonY.Groups[3].Value), MonthNo(dMonY.Groups[2].Value), int.Parse(dMonY.Groups[1].Value));
        var monDY = Regex.Match(v, $@"^({Mon})[a-z]*\s+(\d{{1,2}})\s+(\d{{4}})$");
        if (monDY.Success) return Safe(int.Parse(monDY.Groups[3].Value), MonthNo(monDY.Groups[1].Value), int.Parse(monDY.Groups[2].Value));
        return null;
    }

    private static DateOnly? Safe(int y, int m, int d) =>
        m is >= 1 and <= 12 && d >= 1 && y is > 1990 and < 2100 && d <= DateTime.DaysInMonth(y, m) ? new DateOnly(y, m, d) : null;

    // ------------------------------------------------------------------ people, status, keyword

    private static void ExtractPeople(ref string s, AgentInterpretation r)
    {
        var f = r.Filter;
        s = Regex.Replace(s, $@"\b(?:created|raised|initiated|submitted|prepared|made|composed|owned)\s+by\s+([a-z][a-z .'\-]{{0,40}}?){NameStop}", x =>
        {
            var n = CleanName(x.Groups[1].Value); if (IsMe(n)) r.CreatedByMe = true; else if (n.Length > 1) f.CreatedBy = n; return " ";
        });
        s = Regex.Replace(s, $@"\bapproved\s+by\s+([a-z][a-z .'\-]{{0,40}}?){NameStop}", x =>
        {
            var n = CleanName(x.Groups[1].Value); if (IsMe(n)) r.ApprovedByMe = true; else if (n.Length > 1) f.ApprovedBy = n; return " ";
        });
        s = Regex.Replace(s, $@"\bpending\s+(?:with|at|on)\s+([a-z][a-z .'\-]{{0,40}}?){NameStop}", x =>
        {
            var n = CleanName(x.Groups[1].Value); if (IsMe(n)) r.PendingWithMe = true; else if (n.Length > 1) f.PendingWith = n; return " ";
        });
        if (Regex.IsMatch(s, @"\b(my|mine)\b") && !r.ApprovedByMe && !r.PendingWithMe && f.CreatedBy is null)
        {
            r.CreatedByMe = true; s = Regex.Replace(s, @"\b(my|mine)\b", " ");
        }
    }

    private static bool IsMe(string n) => n is "me" or "myself" or "i";
    private static string CleanName(string n) => Regex.Replace(n.Trim(' ', '.', '\'', '-'), @"\s+", " ");

    private static void ExtractStatuses(ref string s, AgentFilterDto f)
    {
        (string Pattern, int Code)[] rules =
        [
            (@"\b(?:final(?:ly)?\s+)?approved\b", 9),
            (@"\brejected\b", 5),
            (@"\breturned\b", 7),
            (@"\b(?:pending|under approval|in progress|in transit|open|awaiting approval)\b", 1),
            (@"\bdrafts?\b", 0),
        ];
        foreach (var (pattern, code) in rules)
        {
            if (!Regex.IsMatch(s, pattern)) continue;
            Add(f.Statuses, code);
            s = Regex.Replace(s, pattern, " ");
        }
    }

    private static void ExtractKeyword(ref string s, AgentFilterDto f)
    {
        var x = Regex.Match(s, @"\b(?:about|regarding|related to|containing|subject|titled|with title)\s+[""']?([a-z0-9][^""',.?!;]{2,60}?)[""']?(?=$|[,.?!;]|\s+(?:in|for|at|from|between|created|approved|pending|during|since|before|after)\b)");
        if (!x.Success) return;
        f.Keyword = x.Groups[1].Value.Trim();
        s = s.Remove(x.Index, x.Length).Insert(x.Index, " ");
    }

    // ------------------------------------------------------------------ plants & numbers

    private static void ExtractPlants(string s, AgentFilterDto f, AgentVocabulary v)
    {
        var words = Regex.Matches(s, @"[a-z0-9]+").Select(w => w.Value).ToHashSet();
        foreach (var (id, name) in v.Plants)
        {
            var full = name.Trim().ToLowerInvariant();
            if (full.Length == 0) continue;
            var hit = full.Length >= 3 && Regex.IsMatch(s, $@"(?<![a-z0-9]){Regex.Escape(full)}(?![a-z0-9])");
            if (!hit)
            {
                var tokens = Regex.Matches(full, @"[a-z0-9]+").Select(t => t.Value)
                    .Where(t => t.Length >= 3 && !GenericPlantWords.Contains(t) && !t.All(char.IsDigit)).ToList();
                hit = tokens.Count > 0 && tokens.Any(words.Contains);
            }
            if (hit && !f.PlantIds.Contains(id)) { f.PlantIds.Add(id); f.PlantNames.Add(name.Trim()); }
        }
    }

    private static void ExtractDocNumbers(string s, AgentFilterDto f)
    {
        var lists = new List<string>();
        var a = Regex.Match(s, @"\b(?:nfa|document|doc)\s*(?:no\.?|number|num|#)?\s*[:#]?\s*(\d{1,7}(?:\s*(?:,|and|&)\s*\d{1,7})*)\b");
        if (a.Success) lists.Add(a.Groups[1].Value);
        var b = Regex.Match(s, @"\b(?:details?|detail of|show|open|find|get|status|info|information|cost|value|amount|department|plant|unit|business|budget|type|owner|creator|subject|created|approve|approved|is)\s+(?:of|for|on|about)?\s*#?(\d{1,7})\b");
        if (b.Success) lists.Add(b.Groups[1].Value);
        var c = Regex.Match(s, @"^\s*#?\s*(\d{1,7}(?:\s*(?:,|and|&)\s*\d{1,7})*)\s*\??\s*$");
        if (c.Success) lists.Add(c.Groups[1].Value);
        foreach (var n in lists.SelectMany(l => Regex.Matches(l, @"\d+").Select(x => long.Parse(x.Value, CultureInfo.InvariantCulture))))
            if (n > 0 && !f.DocNumbers.Contains(n) && f.DocNumbers.Count < 20) f.DocNumbers.Add(n);
    }

    private static void Add(List<int> list, int v) { if (!list.Contains(v)) list.Add(v); }
}
