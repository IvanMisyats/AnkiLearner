using System.Text.RegularExpressions;
using AnkiLearner.Core.Abstractions;

namespace AnkiLearner.Core;

/// <summary>A sentence that passed <see cref="ContextSentenceShaper.Shape"/>.</summary>
public record ShapedContextSentence(
    string Sentence, string Answer, int GapStart, List<string> Accepted, string Form, string Translation);

/// <summary>What a word's In context sentences depend on. When it changes, the sentences are
/// thrown away. The term is compared without its article or infinitive marker, so Improve turning
/// "aftale" into "en aftale" keeps them; gender and part of speech ignore case ("Noun" = "noun").
/// The meanings are not part of it: a corrected translation keeps the sentences, and Bad sentence
/// removes one that no longer fits.</summary>
public record ContextSource(string TermKey, string Gender, string PartOfSpeech)
{
    public static ContextSource Of(Entities.Word word) => new(
        TermNormalizer.MatchKey(word.Term, word.LanguageCode),
        (word.Gender ?? string.Empty).Trim().ToLowerInvariant(),
        (word.PartOfSpeech ?? string.Empty).Trim().ToLowerInvariant());
}

/// <summary>One word's sentences after shaping. <see cref="Suitable"/> false = the AI said the
/// word can't be practised in context (then both lists are empty).</summary>
public record ShapedContext(bool Suitable, List<string> Forms, List<ShapedContextSentence> Sentences);

/// <summary>
/// Rules for the In context exercise's AI sentences (spec §3.9). The model's output is untrusted:
/// every field is cleaned to plain text and clamped, and a sentence is kept only when its answer
/// stands in it exactly once, as whole words, so the gap is unambiguous.
/// </summary>
public static class ContextSentenceShaper
{
    /// <summary>Sentences kept per word: enough to rotate, few enough to stay cheap.</summary>
    public const int MaxSentences = 3;

    /// <summary>Failed generations before a word is given up on (Unsuitable).</summary>
    public const int MaxAttempts = 3;

    public const int MaxSentenceLength = 300;
    public const int MaxTranslationLength = 400;
    public const int MaxAnswerLength = 80;

    /// <summary>A multi-word expression may fill the gap, but no more words than this.</summary>
    public const int MaxAnswerWords = 4;

    public const int MaxFormLabelLength = 60;
    public const int MaxAccepted = 5;
    public const int MaxForms = 40;

    /// <param name="raw">The provider's answer for one word.</param>
    /// <param name="termHtml">The word's stored term (HTML).</param>
    /// <param name="languageCode">The word's language, for its article/infinitive marker.</param>
    public static ShapedContext Shape(RawContextWord raw, string termHtml, string languageCode)
    {
        if (!raw.Suitable) return new ShapedContext(false, [], []);

        var sentences = new List<ShapedContextSentence>();
        foreach (var candidate in raw.Sentences ?? [])
        {
            if (sentences.Count == MaxSentences) break;
            var shaped = ShapeSentence(candidate);
            if (shaped is null) continue;
            if (sentences.Any(s => string.Equals(s.Sentence, shaped.Sentence, StringComparison.OrdinalIgnoreCase)))
                continue;
            sentences.Add(shaped);
        }

        // The term itself (with and without its particle) comes first, then the sentences'
        // answers, then the model's list: a known form that isn't the answer is a wrong form.
        var term = TermNormalizer.Normalize(termHtml);
        var forms = new[] { term, TermNormalizer.MatchKey(termHtml, languageCode) }
            .Concat(sentences.SelectMany(s => s.Accepted.Prepend(s.Answer)))
            .Concat(raw.Forms ?? [])
            .Select(f => Clean(f).ToLowerInvariant())
            .Where(f => f.Length > 0 && f.Length <= MaxAnswerLength)
            .Distinct()
            .Take(MaxForms)
            .ToList();

        return new ShapedContext(true, forms, sentences);
    }

    private static ShapedContextSentence? ShapeSentence(RawContextSentence raw)
    {
        var sentence = Clean(raw.Sentence);
        var answer = Clean(raw.Answer);
        var translation = Clean(raw.Translation);
        if (sentence.Length == 0 || sentence.Length > MaxSentenceLength) return null;
        if (translation.Length == 0 || translation.Length > MaxTranslationLength) return null;
        if (answer.Length > MaxAnswerLength || !answer.Any(char.IsLetter)) return null;
        if (answer.Split(' ').Length > MaxAnswerWords) return null;

        // Exactly one whole-word occurrence, ignoring case: a second one would show the answer.
        var matches = WholeWords(answer).Matches(sentence);
        if (matches.Count != 1) return null;
        var gapStart = matches[0].Index;
        // The sentence's own spelling, so "Aftalen" at the start keeps its capital.
        var exact = matches[0].Value;

        var accepted = (raw.Accepted ?? [])
            .Select(Clean)
            .Where(a => a.Length > 0 && a.Length <= MaxAnswerLength
                && !string.Equals(a, exact, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxAccepted)
            .ToList();

        var form = Clean(raw.Form);
        if (form.Length > MaxFormLabelLength) form = form[..MaxFormLabelLength].TrimEnd();

        return new ShapedContextSentence(sentence, exact, gapStart, accepted, form, translation);
    }

    /// <summary>The text as whole words: no letter, mark or digit directly before or after.</summary>
    private static Regex WholeWords(string text) => new(
        $@"(?<![\p{{L}}\p{{M}}\p{{N}}]){Regex.Escape(text)}(?![\p{{L}}\p{{M}}\p{{N}}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Plain text on one line: tags stripped, entities decoded, invisible characters
    /// removed, whitespace collapsed, trimmed. Null → "".</summary>
    private static string Clean(string? text) =>
        TranslateShaper.CleanText(TermNormalizer.PlainText(text ?? string.Empty));
}
