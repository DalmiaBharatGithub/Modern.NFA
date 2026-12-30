using NFA.Api.Data;
using NFA.Api.Interfaces;
using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// Finds the NFA master codes for the texts of one HR4U employee (dbo.employee_master):
///   business_unit_name → NFA_BUSINESS.NB_DESC → NB_CODE              line_name   → NFA_LINE_MASTER.NLM_DESC → NLM_CODE (of the user's unit, only when NOU_MULTI_LINE &gt; 0)
///   OU                 → NFA_OPERATING_UNITS.NOU_OU_DESC → NOU_CODE  designation → NFA_DESIGNATION.ND_DESC  → ND_CODE
///   department         → NFA_FUNCTIONS.NF_FUNCTION_HRNM → NF_GROUP = COMMON_FUNCTION_GROUP.CFG_CODE (NUM_USER_PRG)
/// Upper / lower case and spaces do not matter. When there is no such name, the letters and digits alone are compared ("Civil &amp; Mech." = "Civil and Mech"),
/// but only when that leads to one single master record.
/// </summary>
public sealed class Hr4uMasterMap
{
    private Dictionary<string, int> _business = [], _units = [], _designations = [];
    private Dictionary<string, List<int>> _departments = [];
    private HashSet<string> _withoutGroup = [], _inactive = [];
    private List<string> _names = [];   // active departments as written in the master, for the hint
    private HashSet<int> _multiLine = [];   // units with NOU_MULTI_LINE > 0
    private ILookup<string, (int Code, int Ou)> _lines = Array.Empty<(string, (int, int))>().ToLookup(x => x.Item1, x => x.Item2);

    public static async Task<Hr4uMasterMap> LoadAsync(IDbSession db, CancellationToken ct)
    {
        async Task<Dictionary<string, int>> Load(string sql) =>
            (await db.QueryAsync(sql, r => (Code: r.Int("C"), Desc: r.Str("D")), ct: ct)).Where(x => x.Code > 0 && x.Desc.Length > 0)
            .GroupBy(x => Norm(x.Desc)).ToDictionary(g => g.Key, g => g.Min(x => x.Code)).WithLoose();

        var map = new Hr4uMasterMap
        {
            _business = await Load("SELECT NB_CODE C, NB_DESC D FROM NFA_BUSINESS"),
            _units = await Load("SELECT NOU_CODE C, NOU_OU_DESC D FROM NFA_OPERATING_UNITS"),
            _designations = await Load("SELECT ND_CODE C, ND_DESC D FROM NFA_DESIGNATION"),
        };
        map._lines = (await db.QueryAsync("SELECT NLM_CODE, NLM_OU, NLM_DESC FROM NFA_LINE_MASTER WHERE ISNULL(NLM_ACTIVE, 1) = 1",
                r => (Code: r.Int("NLM_CODE"), Ou: r.Int("NLM_OU"), Desc: r.Str("NLM_DESC")), ct: ct))
            .SelectMany(x => new[] { (Key: Norm(x.Desc), x.Code, x.Ou), (Key: Loose(x.Desc), x.Code, x.Ou) }).ToLookup(x => x.Key, x => (x.Code, x.Ou));
        map._multiLine = (await db.QueryAsync("SELECT NOU_CODE FROM NFA_OPERATING_UNITS WHERE NOU_MULTI_LINE > 0", r => r.Int("NOU_CODE"), ct: ct)).ToHashSet();

        // The HR name decides; the initials are the second choice, for a text such as "CPM" in HR4U.
        var departments = await db.QueryAsync("SELECT ISNULL(G.CFG_CODE, 0) CFG_CODE, CAST(F.NF_FUNCTION_HRNM AS NVARCHAR(250)) NF_NAME, G.CFG_DESC FROM NFA_FUNCTIONS F LEFT JOIN COMMON_FUNCTION_GROUP G ON G.CFG_CODE = F.NF_GROUP WHERE F.NF_ACTIVE = 1 ORDER BY F.NF_CODE",
            r => (Code: r.Int("CFG_CODE"), Name: r.Str("NF_NAME"), Initials: r.Str("CFG_DESC")), ct: ct);
        foreach (var by in new Func<(int Code, string Name, string Initials), string>[] { d => d.Name, d => d.Initials })
            foreach (var g in departments.Where(d => d.Code > 0 && by(d).Length > 0).GroupBy(d => Norm(by(d))))
                map._departments.TryAdd(g.Key, g.Select(x => x.Code).Distinct().ToList());
        foreach (var g in map._departments.Where(x => !IsLoose(x.Key)).GroupBy(x => Loose(x.Key)).Where(g => g.Key.Length > 1).ToList())
            map._departments.TryAdd(g.Key, g.SelectMany(x => x.Value).Distinct().ToList());
        map._names = departments.Where(d => d.Code > 0 && d.Name.Length > 0).Select(d => d.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        map._inactive = (await db.QueryAsync("SELECT CAST(NF_FUNCTION_HRNM AS NVARCHAR(250)) NF_NAME FROM NFA_FUNCTIONS WHERE ISNULL(NF_ACTIVE, 0) <> 1", r => r.Str("NF_NAME"), ct: ct)).Select(Loose).Where(k => k.Length > 1).ToHashSet();
        map._withoutGroup = departments.Where(d => d.Code == 0 && d.Name.Length > 0).Select(d => Loose(d.Name)).Where(n => !map._departments.ContainsKey(n)).ToHashSet();
        return map;
    }

    /// <summary>0 = no text, or not found.</summary>
    public int Business(string? text) => Find(_business, text);
    public int Unit(string? text) => Find(_units, text);
    public int Designation(string? text) => Find(_designations, text);

    /// <summary>Departments with this name; more than one = not unique, the administrator has to choose.</summary>
    public IReadOnlyList<int> PrGroups(string? text) => string.IsNullOrWhiteSpace(text) ? [] : _departments.TryGetValue(Norm(text), out var codes) || _departments.TryGetValue(Loose(text), out codes) ? codes : [];

    /// <summary>The unit has the multi-line flag: the line of its users comes from HR4U.</summary>
    public bool MultiLine(int ou) => _multiLine.Contains(ou);

    /// <summary>Line of the given Operating Unit; other units use the same line names. "Line-1" and "LINE 1" are the same, when only one line of the unit fits.</summary>
    public int Line(string? text, int ou)
    {
        if (string.IsNullOrWhiteSpace(text) || !MultiLine(ou)) return 0;
        List<int> Of(string key) => _lines[key].Where(l => l.Ou == ou).Select(l => l.Code).Distinct().ToList();
        return Of(Norm(text)) is { Count: > 0 } exact ? exact.Min() : Of(Loose(text)) is { Count: 1 } loose ? loose[0] : 0;
    }

    private static int Find(Dictionary<string, int> map, string? text) => !string.IsNullOrWhiteSpace(text) && (map.TryGetValue(Norm(text), out var code) || map.TryGetValue(Loose(text), out code)) ? code : 0;

    /// <summary>Upper case, one space between words.</summary>
    internal static string Norm(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    /// <summary>Only letters and digits, after a "~" that no normalised name of a master starts with: dashes, dots, brackets, invisible characters and "&amp;" / "and" do not matter.</summary>
    internal static string Loose(string s)
    {
        var text = System.Net.WebUtility.HtmlDecode(s).Normalize(System.Text.NormalizationForm.FormKD).ToUpperInvariant().Replace("&", " AND ");
        return "~" + string.Concat(text.Where(char.IsLetterOrDigit));
    }
    internal static bool IsLoose(string key) => key.StartsWith('~');

    /// <summary>Why a department of HR4U gives no code, and what to do.</summary>
    private string DepartmentProblem(EmployeeMasterRecord e)
    {
        var text = e.Department!.Trim();
        var key = Loose(text);
        if (_withoutGroup.Contains(key)) return "The department has no function group, or a group that does not exist (Master Maintenance, Department)";
        if (_inactive.Contains(key)) return "The department is not active in the master (Master Maintenance, Department)";
        var problem = "Not found in NFA_FUNCTIONS.NF_FUNCTION_HRNM. Add this name in Master Maintenance, Department";
        if (Nearest(key) is { } near) problem += $", or correct '{near}' if it is the same department";
        // Some HR4U tables hold the name used by NFA in another column; it is only named here, because a wrong department sends an NFA to the wrong approvers.
        var other = e.Values.FirstOrDefault(v => (v.Key.Contains("function", StringComparison.OrdinalIgnoreCase) || v.Key.Contains("dep", StringComparison.OrdinalIgnoreCase))
            && v.Value is string s && s.Trim().Length > 0 && !s.Trim().Equals(text, StringComparison.OrdinalIgnoreCase) && PrGroups(s).Count == 1);
        return other.Key is null ? problem : $"{problem}. The HR4U column '{other.Key}' has '{((string)other.Value!).Trim()}', which is in the master (setting EmployeeMaster:Columns:Department)";
    }

    /// <summary>The master name with the fewest different letters, when at most a quarter differs.</summary>
    private string? Nearest(string key)
    {
        string? best = null;
        var limit = Math.Max(1, (key.Length - 1) / 4) + 1;
        foreach (var name in _names)
        {
            var k = Loose(name);
            if (Math.Abs(k.Length - key.Length) >= limit) continue;
            var d = Distance(k, key);
            if (d < limit) { limit = d; best = name; }
        }
        return best;
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++) (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[b.Length];
    }

    public Hr4uMatch Match(EmployeeMasterRecord e, int currentUnit = 0, int currentGroup = 0)
    {
        var missing = new List<(string Field, string Value, string Problem)>();
        int Check(string field, string? text, int code, string reference)
        {
            if (code == 0 && !string.IsNullOrWhiteSpace(text)) missing.Add((field, text.Trim(), $"Not found in {reference}"));
            return code;
        }
        var business = Check("Business", e.Business, Business(e.Business), "NFA_BUSINESS.NB_DESC");
        var unit = Check("Operating unit", e.OperatingUnit, Unit(e.OperatingUnit), "NFA_OPERATING_UNITS.NOU_OU_DESC");
        var groups = PrGroups(e.Department);
        var group = groups.Count == 1 ? groups[0] : groups.Contains(currentGroup) ? currentGroup : 0;
        if (groups.Count > 1 && group == 0) missing.Add(("Department", e.Department!.Trim(), $"Several departments have this name (codes {string.Join(", ", groups.Take(10))})"));
        else if (group == 0 && !string.IsNullOrWhiteSpace(e.Department)) missing.Add(("Department", e.Department.Trim(), DepartmentProblem(e)));
        var designation = Check("Designation", e.Designation, Designation(e.Designation), "NFA_DESIGNATION.ND_DESC");
        // Without the multi-line flag the line of HR4U is not looked at: no match, no message, and the present line of the user stays.
        var ou = unit > 0 ? unit : currentUnit;
        var line = MultiLine(ou) ? Check("Line", e.Line, Line(e.Line, ou), "NFA_LINE_MASTER.NLM_DESC for the operating unit") : 0;
        return new Hr4uMatch(business, unit, group, designation, line, missing);
    }
}

internal static class LooseKeys
{
    /// <summary>Adds the names without punctuation, when only one master record has them.</summary>
    public static Dictionary<string, int> WithLoose(this Dictionary<string, int> map)
    {
        foreach (var g in map.GroupBy(x => Hr4uMasterMap.Loose(x.Key)).Where(g => g.Key.Length > 1 && g.Select(x => x.Value).Distinct().Count() == 1).ToList()) map.TryAdd(g.Key, g.First().Value);
        return map;
    }
}

/// <summary>Codes of one employee (0 = not found) and the texts that are not in a master table.</summary>
public sealed record Hr4uMatch(int Business, int Unit, int PrGroup, int Designation, int Line, IReadOnlyList<(string Field, string Value, string Problem)> Missing);
