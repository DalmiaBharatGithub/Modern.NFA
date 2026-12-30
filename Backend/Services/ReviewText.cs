using NFA.Api.Models;

namespace NFA.Api.Services;

/// <summary>
/// "Proper" text for a peer / SME review, a return and the reply to a return: at least 10 characters and two words, made of letters.
/// The screens apply the same rule (utils/validators.js reviewTextError); the API is the one that decides.
/// </summary>
public static class ReviewText
{
    public const int MinLength = 10;

    public static bool IsProper(string? value)
    {
        var text = PlainText.FromHtml(value).Trim();
        if (text.Length < MinLength || text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length < 2) return false;
        var letters = text.Where(char.IsLetter).Select(char.ToLowerInvariant).ToList();
        return letters.Count >= 5 && letters.Distinct().Count() >= 3;     // "..........", "aaaa aaaaa" and "123 456 7890" are no review text
    }

    /// <summary>Trimmed text, or a 400 that tells the user what is missing. <paramref name="what"/>: "review text", "return text", …</summary>
    public static string Require(string? value, string what) =>
        IsProper(value) ? value!.Trim() : throw new BadRequestException($"Please enter a proper {what} (at least {MinLength} characters and two words).");
}
