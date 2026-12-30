using System.Collections;
using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace NFA.Api.Services;

/// <summary>
/// User-entered text is plain text: HTML is converted to text and the special characters below (above all the apostrophe) are removed.
/// Keep the list equal to BLOCKED_CHARS in Frontend/src/utils/plainText.js.
/// </summary>
public static partial class PlainText
{
    public const string Blocked = "'\"`<>\\^|~{}[];=*$!\u2018\u2019\u201A\u201B\u201C\u201D\u201E\u00B4\u2032\u2033";

    [GeneratedRegex(@"<\s*(script|style)\b[^>]*>.*?<\s*/\s*\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Hidden();
    [GeneratedRegex(@"<\s*li\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ListItem();
    [GeneratedRegex(@"<\s*/\s*t[dh]\s*>\s*(?=<\s*t[dh]\b)", RegexOptions.IgnoreCase)]
    private static partial Regex CellEnd();
    [GeneratedRegex(@"<\s*(br|/\s*(p|div|li|tr|h[1-6]|table|ul|ol|blockquote))\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineEnd();
    [GeneratedRegex(@"<\s*[/!]?[a-z][^>]*>|<!--.*?-->", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Tag();
    [GeneratedRegex(@"[^\S\n]+")]
    private static partial Regex Spaces();
    [GeneratedRegex(@" ?\n ?(\n ?)+")]
    private static partial Regex BlankLines();

    /// <summary>HTML (documents written with the old rich-text editor) → readable plain text. Text without markup is returned as it is.</summary>
    public static string FromHtml(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (!Tag().IsMatch(value) && !value.Contains('&')) return value;
        var s = value;
        if (Tag().IsMatch(s))
        {
            s = Hidden().Replace(s, string.Empty).Replace("\r", string.Empty).Replace('\n', ' ');
            s = ListItem().Replace(s, "\u2022 ");
            s = CellEnd().Replace(s, " / ");
            s = LineEnd().Replace(s, "\n");
            s = Tag().Replace(s, string.Empty);
        }
        s = WebUtility.HtmlDecode(s).Replace('\u00A0', ' ');
        return BlankLines().Replace(Spaces().Replace(s, " "), "\n").Trim();
    }

    /// <summary>What may be stored: plain text without the blocked characters.</summary>
    public static string Clean(string? value)
    {
        var s = FromHtml(value);
        if (s.Length == 0) return s;
        var b = new StringBuilder(s.Length);
        foreach (var c in s)
            if (Blocked.IndexOf(c) < 0 && (!char.IsControl(c) || c is '\n' or '\t')) b.Append(c);
        return b.ToString();
    }

    /// <summary>Plain text → HTML for the print preview.</summary>
    public static string ToHtml(string? value) => WebUtility.HtmlEncode(FromHtml(value)).Replace("\n", "<br>");
}

/// <summary>Marks a request (or one property) whose text must arrive unchanged: passwords, tokens, file content, mail templates.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property)]
public sealed class RawTextAttribute : Attribute;

/// <summary>Applies <see cref="PlainText.Clean"/> to every text of every request body, so the rule also holds when the UI is bypassed.</summary>
public sealed class PlainTextInputFilter : IActionFilter
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> Cache = new();

    public void OnActionExecuting(ActionExecutingContext context)
    {
        foreach (var p in context.ActionDescriptor.Parameters)
            if (p.BindingInfo?.BindingSource == BindingSource.Body && context.ActionArguments.TryGetValue(p.Name, out var body))
                CleanObject(body);
    }

    public void OnActionExecuted(ActionExecutedContext context) { }

    public static void CleanObject(object? value)
    {
        switch (value)
        {
            case null or string: return;
            case IDictionary: return;                       // master tables: cleaned per column type in MasterTableService
            case IList<string> texts:
                if (!texts.IsReadOnly) for (var i = 0; i < texts.Count; i++) texts[i] = PlainText.Clean(texts[i]);
                return;
            case IEnumerable items:
                foreach (var i in items) CleanObject(i);
                return;
        }
        var type = value.GetType();
        if (type.Assembly != typeof(PlainText).Assembly || type.IsDefined(typeof(RawTextAttribute), true)) return;
        foreach (var prop in Cache.GetOrAdd(type, t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(x => x.CanRead && x.GetIndexParameters().Length == 0 && !x.IsDefined(typeof(RawTextAttribute), true)
                                 && (x.PropertyType == typeof(string) ? x.CanWrite : !x.PropertyType.IsValueType)).ToArray()))
        {
            if (prop.PropertyType == typeof(string))
            {
                if (prop.GetValue(value) is string s && PlainText.Clean(s) is var clean && clean != s) prop.SetValue(value, clean);
            }
            else CleanObject(prop.GetValue(value));
        }
    }
}
