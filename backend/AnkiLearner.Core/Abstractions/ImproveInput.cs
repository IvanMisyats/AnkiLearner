namespace AnkiLearner.Core.Abstractions;

/// <summary>
/// An existing word as "Improve with AI" sends it to the provider (spec FR-W8). Every field is
/// plain text (<see cref="WordImprover.ToPlainText"/>), "" when empty. Dictionary keys are the
/// user's known-language codes, each present ("" = no translation yet).
/// </summary>
public record ImproveInput(
    string Term,
    string Transcription,
    string PartOfSpeech,
    string Gender,
    string Example,
    string Notes,
    Dictionary<string, string> Translations,
    Dictionary<string, string> ExampleTranslations);
