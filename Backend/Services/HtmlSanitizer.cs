using System.Text.RegularExpressions;

namespace NFA.Api.Services;

/// <summary>
/// Conservative clean-up of rich-text HTML stored by the legacy editor before it is returned for rendering:
/// removes script/style/iframe/object/embed/form elements, inline event handlers and javascript:/data: URLs.
/// (The React client renders these fields; the server never trusts stored HTML.)
/// </summary>
public static partial class HtmlSanitizer
{
    [GeneratedRegex(@"<\s*(script|style|iframe|object|embed|form|link|meta|base)\b[^>]*>.*?<\s*/\s*\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Blocks();

    [GeneratedRegex(@"<\s*/?\s*(script|style|iframe|object|embed|form|link|meta|base)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+on[a-z]+\s*=\s*(""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Events();

    [GeneratedRegex(@"(href|src|xlink:href|action|formaction)\s*=\s*([""']?)\s*(javascript|vbscript|data):[^""'>\s]*\2", RegexOptions.IgnoreCase)]
    private static partial Regex BadUrls();

    public static string Sanitize(string? html)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;
        var s = Blocks().Replace(html, string.Empty);
        s = Tags().Replace(s, string.Empty);
        s = Events().Replace(s, string.Empty);
        return BadUrls().Replace(s, "$1=\"#\"");
    }
}
