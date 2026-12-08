namespace AnkiLearner.Core.Abstractions;

/// <summary>
/// AI lookup result for a target-language term (spec §3.4). Dictionary keys are the
/// known-language BCP-47 codes the lookup was requested for.
/// </summary>
public record WordLookupResult(
    string Term,
    string Transcription,
    string PartOfSpeech,
    string Gender,
    Dictionary<string, List<string>> Meanings,
    string Example,
    Dictionary<string, string> ExampleTranslations);

/// <summary>
/// Looks up a word/phrase in the target language and returns structured dictionary
/// data. Implementations degrade gracefully: when not configured, <see cref="IsAvailable"/>
/// is false and callers must not invoke <see cref="LookupAsync"/> or <see cref="TranslateAsync"/>
/// (spec FR-P3).
/// </summary>
public interface IWordLookupProvider
{
    string Name { get; }
    bool IsAvailable { get; }

    Task<WordLookupResult> LookupAsync(
        string term,
        string targetLanguage,
        IReadOnlyList<string> knownLanguages,
        CancellationToken ct);

    /// <summary>Translates a word, phrase or sentence in the target or a known language and
    /// suggests target-language cards (spec §3.8). <paramref name="sourceLanguage"/> null =
    /// detect. The raw result is shaped by <see cref="TranslateShaper"/> before use.</summary>
    Task<TranslateResult> TranslateAsync(
        string text,
        string? sourceLanguage,
        string targetLanguage,
        IReadOnlyList<string> knownLanguages,
        CancellationToken ct);

    /// <summary>Rewrites an existing, possibly incomplete or messy word as clean target-language
    /// entries (spec FR-W8): the word's own entry first, then one card per further citation form
    /// the word mixes in ("sund" and "et sund"). The raw cards are cleaned by
    /// <see cref="TranslateShaper.CleanCards"/> before use.</summary>
    Task<List<TranslateCard>> ImproveAsync(
        ImproveInput word,
        string targetLanguage,
        IReadOnlyList<string> knownLanguages,
        CancellationToken ct);

    /// <summary>Writes fill-the-gap sentences for a few words (In context, spec §3.9): per word
    /// its forms and up to three sentences, each translated into
    /// <paramref name="translationLanguage"/>. The raw answer is shaped by
    /// <see cref="ContextSentenceShaper"/> before use.</summary>
    Task<List<RawContextWord>> GenerateContextSentencesAsync(
        IReadOnlyList<ContextWordInput> words,
        string targetLanguage,
        string translationLanguage,
        CancellationToken ct);
}
