using AnkiLearner.Core.Entities;
using AnkiLearner.Core.Srs;

namespace AnkiLearner.Api.Contracts;

/// <summary>Human-readable interval hints for the four grade buttons (e.g. "10 min", "6 d").</summary>
public record StudyIntervalsDto(string Again, string Hard, string Good, string Easy);

/// <summary>A study card. For In context, <see cref="Context"/> holds the sentence; Prompt is its
/// translation and Answer the word's term.</summary>
public record StudyCardDto(
    WordDto Word,
    string Prompt,
    string Answer,
    bool IsNew,
    StudyIntervalsDto Intervals,
    ContextCardDto? Context = null);

/// <summary>An In context sentence (spec §3.9): <c>Before</c> + gap + <c>After</c> is the
/// sentence, and the gap is <c>Answer</c>. A typed answer in <c>Accepted</c> is right too; one in
/// <c>Forms</c> is the right word in the wrong form. Plain text, never HTML.</summary>
public record ContextCardDto(
    Guid SentenceId,
    string Before,
    string Answer,
    string After,
    List<string> Accepted,
    List<string> Forms,
    string Form,
    string Translation);

/// <summary>Card is null when there is nothing left to study right now.</summary>
public record StudyNextResponse(StudyCardDto? Card, int Remaining);

/// <summary>Dashboard counters for one direction. <c>ReviewedToday</c> counts distinct words
/// reviewed since 00:00 UTC — the same day boundary the daily new-word limit uses.</summary>
public record StudyCountsDto(ExerciseType Exercise, int Due, int New, int ReviewedToday);

/// <summary><c>SentenceId</c>: for In context, the sentence that was answered (it goes to the back
/// of the word's rotation).</summary>
public record GradeRequest(Guid WordId, ExerciseType Exercise, ReviewGrade Grade, Guid? SentenceId = null);
