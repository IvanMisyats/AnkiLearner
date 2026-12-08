namespace AnkiLearner.Core.Entities;

/// <summary>
/// A dictionary entry: a word or phrase in the target language plus metadata and
/// per-known-language translations (spec §4.1). All HTML fields are sanitized on save.
/// </summary>
public class Word
{
    // Column limits, shared by the EF model, the API's [MaxLength] checks and TranslateShaper.
    public const int TranscriptionMaxLength = 200;
    public const int PartOfSpeechMaxLength = 50;
    public const int GenderMaxLength = 30;

    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    /// <summary>The word's target language (the user's learning language at creation).
    /// Switching the learning language hides words of other languages, never deletes them.</summary>
    public string LanguageCode { get; set; } = string.Empty;

    /// <summary>Target-language word/phrase. Sanitized HTML.</summary>
    public string Term { get; set; } = string.Empty;

    /// <summary>Plain-text lowercase form of <see cref="Term"/> used for duplicate detection.</summary>
    public string TermNormalized { get; set; } = string.Empty;

    /// <summary>IPA, e.g. [ˈhunˀ].</summary>
    public string? Transcription { get; set; }

    public string? PartOfSpeech { get; set; }

    /// <summary>Article/gender marker, target-language specific (e.g. "en"/"et" for Danish).</summary>
    public string? Gender { get; set; }

    /// <summary>Example sentence in the target language. Sanitized HTML.</summary>
    public string? Example { get; set; }

    /// <summary>Free-form notes. Sanitized HTML.</summary>
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Whether the In context exercise has sentences for this word (spec §3.9).</summary>
    public ContextStatus ContextStatus { get; set; } = ContextStatus.None;

    /// <summary>Failed sentence generations since the last success; at
    /// <see cref="ContextSentenceShaper.MaxAttempts"/> the word becomes <see cref="ContextStatus.Unsuitable"/>.</summary>
    public int ContextAttempts { get; set; }

    /// <summary>Every form of the word, lower case (the term with and without its particle, the
    /// inflections). In context grades a typed known form that isn't the sentence's answer as a
    /// wrong form instead of a typo.</summary>
    public List<string> ContextForms { get; set; } = [];

    public List<WordTranslation> Translations { get; set; } = [];
    public List<WordTag> WordTags { get; set; } = [];
    public List<SrsState> SrsStates { get; set; } = [];
    public List<ContextSentence> ContextSentences { get; set; } = [];
}

/// <summary>State of a word's In context sentences.</summary>
public enum ContextStatus
{
    /// <summary>No sentences: never generated, or thrown away after an edit.</summary>
    None,

    /// <summary>Has at least one sentence.</summary>
    Ready,

    /// <summary>Never offered in context: the term is a whole sentence or not a real word, or
    /// generation kept failing.</summary>
    Unsuitable,
}
