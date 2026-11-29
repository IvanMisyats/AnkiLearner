using System.Net;
using System.Text.RegularExpressions;

namespace AnkiLearner.Core;

/// <summary>
/// Rules for "Improve with AI" on an existing word (spec FR-W8). The provider sees the word as
/// plain text; its cards are cleaned by <see cref="TranslateShaper.CleanCards"/>.
/// </summary>
public static partial class WordImprover
{
    /// <summary>The word's own entry plus at most two homographs with other citation forms.</summary>
    public const int MaxCards = 3;

    /// <summary>Cap per field sent to the provider: generous for a messy Anki field, and it keeps
    /// one request's input small.</summary>
    public const int MaxFieldLength = 500;

    /// <summary>A stored HTML field as plain text for the prompt. Block boundaries (<c>br</c>,
    /// <c>hr</c>, paragraphs, list items) become line breaks, so an Anki term like
    /// "at tage med&lt;br&gt;&lt;hr&gt;&lt;i&gt;Kan du …&lt;/i&gt;" reaches the model as two lines, not
    /// one run-on term. A line break in the HTML source is only a space on screen, so it stays one.
    /// Inline tags vanish without a space ("spis&lt;b&gt;er&lt;/b&gt;" stays "spiser"), entities are
    /// decoded, each line is cleaned like Translate input (<see cref="TranslateShaper.CleanText"/>),
    /// empty lines are dropped and the result is capped at <see cref="MaxFieldLength"/>.
    /// Null or blank → "".</summary>
    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;

        var text = html.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
        text = BlockTagRegex().Replace(text, "\n");
        text = TagRegex().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text);
        var lines = text.Split('\n')
            .Select(TranslateShaper.CleanText) // also turns a decoded &nbsp; into a plain space
            .Where(line => line.Length > 0);

        var plain = string.Join("\n", lines);
        if (plain.Length <= MaxFieldLength) return plain;
        // Never cut a surrogate pair (an emoji) in half.
        var cut = char.IsHighSurrogate(plain[MaxFieldLength - 1]) ? MaxFieldLength - 1 : MaxFieldLength;
        return plain[..cut].TrimEnd();
    }

    // Opening or closing block-level tags, and the void <br> / <hr>.
    [GeneratedRegex(@"<\s*/?\s*(br|hr|p|div|li|ol|ul|tr|td|th|dd|dt|h[1-6]|blockquote)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockTagRegex();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex TagRegex();
}
