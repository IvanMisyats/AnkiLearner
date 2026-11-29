using System.ComponentModel.DataAnnotations;

namespace AnkiLearner.Api.Contracts;

/// <summary>POST /api/lookup/improve (spec FR-W8): the edit form's current content, unsaved edits
/// included. HTML fields are sent as stored; the server turns them into plain text for the model.
/// Translations in languages the user doesn't know are ignored. <c>ExcludeWordId</c> is the word
/// being improved, so its own split-off homograph is not flagged as already saved.</summary>
public record ImproveRequest(
    [Required, MaxLength(4000)] string Term,
    [MaxLength(4000)] string? Transcription,
    [MaxLength(4000)] string? PartOfSpeech,
    [MaxLength(4000)] string? Gender,
    [MaxLength(4000)] string? Example,
    [MaxLength(4000)] string? Notes,
    [MaxLength(20)] List<ImproveTranslationDto>? Translations,
    Guid? ExcludeWordId);

/// <summary>One translation of the word being improved. Unlike a saved translation its text may be
/// empty: a thin word often has a blank language.</summary>
public record ImproveTranslationDto(
    [Required, MaxLength(20)] string LanguageCode,
    [MaxLength(4000)] string? Text,
    [MaxLength(4000)] string? ExampleTranslation);

/// <summary>The improved entries: <c>Cards[0]</c> is the word's own entry, any further card a
/// homograph with another citation form. <c>ExistingWordId</c> is set when another saved word
/// already is that entry (FR-W7 matching; the excluded word never counts).</summary>
public record ImproveResponse(List<TranslateCardDto> Cards);
