using System.ComponentModel.DataAnnotations;
using AnkiLearner.Core.Entities;
using AnkiLearner.Core.Srs;

namespace AnkiLearner.Api.Contracts;

public record TranslationDto(
    [Required, MaxLength(20)] string LanguageCode,
    [Required] string Text,
    string? ExampleTranslation);

public record WordDto(
    Guid Id,
    string LanguageCode,
    string Term,
    string? Transcription,
    string? PartOfSpeech,
    string? Gender,
    string? Example,
    string? Notes,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    List<TranslationDto> Translations,
    List<string> Tags);

public record SaveWordRequest(
    [Required] string Term,
    [MaxLength(Word.TranscriptionMaxLength)] string? Transcription,
    [MaxLength(Word.PartOfSpeechMaxLength)] string? PartOfSpeech,
    [MaxLength(Word.GenderMaxLength)] string? Gender,
    string? Example,
    string? Notes,
    List<TranslationDto>? Translations,
    List<string>? Tags);

public record PagedResponse<T>(List<T> Items, int Total, int Page, int PageSize);

public record DuplicateCheckResponse(bool Exists, Guid? WordId);

/// <summary>GET /api/words/incomplete/next: the next word to improve, or null.</summary>
public record NextWordResponse(Guid? WordId);

/// <param name="Count">Words of the request's course with this tag.</param>
/// <param name="TotalCount">Words of every course with this tag: what deleting it touches.</param>
public record TagDto(Guid Id, string Name, int Count, int TotalCount);

public record SaveTagRequest([Required, MaxLength(100)] string Name);

/// <summary>Per-user scheduler settings. The learning and known languages and the new-word limit
/// are per course now (<see cref="CreateCourseRequest"/>); if sent, they are ignored.</summary>
public record UpdateSettingsRequest(
    [Range(1, 36500)] int? MaxIntervalDays = null,
    [Range(Fsrs.MinDesiredRetention, Fsrs.MaxDesiredRetention)] double? DesiredRetention = null,
    // null = unchanged, [] = back to the defaults, otherwise exactly 21 weights.
    double[]? FsrsWeights = null);

/// <summary>Starts learning another language. The limit defaults to the secondary-course one.</summary>
public record CreateCourseRequest(
    [Required, MaxLength(20)] string LanguageCode,
    [Required, MinLength(1)] List<string> KnownLanguages,
    [Range(0, 1000)] int? DailyNewLimit = null);

/// <param name="DailyNewLimit">Null = unchanged (0 means unlimited, so an omitted field must not
/// bind to it).</param>
public record UpdateCourseRequest(
    [Required, MinLength(1)] List<string> KnownLanguages,
    [Range(0, 1000)] int? DailyNewLimit = null);

/// <summary>Every course's language, in the new order; the first becomes the primary course.</summary>
public record ReorderCoursesRequest([Required, MinLength(1)] List<string> LanguageCodes);
