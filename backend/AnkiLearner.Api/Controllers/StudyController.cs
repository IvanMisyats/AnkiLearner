using System.Globalization;
using AnkiLearner.Api.Contracts;
using AnkiLearner.Api.Services;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;
using AnkiLearner.Core.Srs;
using AnkiLearner.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Controllers;

[ApiController]
[Route("api/study")]
[Authorize]
public class StudyController(
    AppDbContext db,
    ICurrentUser currentUser,
    SettingsService settingsService,
    CourseService courses,
    FsrsInitializer fsrsInitializer,
    IWordLookupProvider provider) : ControllerBase
{
    /// <summary>Serve "Again" cards up to this many minutes early when nothing else is left (FR-R9).</summary>
    private const int LearnAheadMinutes = 20;

    [HttpGet("counts")]
    public async Task<ActionResult<List<StudyCountsDto>>> Counts([FromQuery] string? tag, CancellationToken ct)
    {
        var scope = await ScopeAsync(tag, ct);
        var now = DateTime.UtcNow;

        // In context needs AI sentences: offered when the AI is configured, or when the user
        // already has In context cards (their stored sentences still work without it).
        var exercises = new List<ExerciseType> { ExerciseType.TargetToKnown, ExerciseType.KnownToTarget };
        if (provider.IsAvailable || await db.SrsStates.AnyAsync(s =>
                s.Exercise == ExerciseType.InContext && scope.AllWords.Any(w => w.Id == s.WordId), ct))
            exercises.Add(ExerciseType.InContext);

        var counts = new List<StudyCountsDto>();
        foreach (var exercise in exercises)
        {
            var due = await DueStates(scope.Words, exercise, now).CountAsync(ct);
            var newCount = await NewWords(scope.Words, exercise).CountAsync(ct);
            // The daily-new allowance is global per exercise, not per tag filter.
            var allowance = await NewAllowanceAsync(scope.AllWords, exercise, scope.Course.DailyNewLimit, now, ct);
            var reviewedToday = await ReviewedTodayAsync(scope.Words, exercise, now, ct);
            counts.Add(new StudyCountsDto(exercise, due, Math.Min(newCount, allowance), reviewedToday));
        }
        return counts;
    }

    [HttpGet("next")]
    public async Task<ActionResult<StudyNextResponse>> Next(
        [FromQuery] ExerciseType exercise, [FromQuery] string? tag, CancellationToken ct)
    {
        // The binder accepts any number for an enum.
        if (!Enum.IsDefined(exercise))
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown exercise.");
        var scope = await ScopeAsync(tag, ct);
        return await BuildNextAsync(scope, exercise, ct);
    }

    [HttpPost("grade")]
    public async Task<ActionResult<StudyNextResponse>> Grade(
        GradeRequest request, [FromQuery] string? tag, CancellationToken ct)
    {
        // JSON binding accepts any number for an enum.
        if (!Enum.IsDefined(request.Grade) || !Enum.IsDefined(request.Exercise))
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown grade or exercise.");

        // The next card's scope comes from the request's course; resolved first, so an unknown
        // course is refused before anything is saved.
        var nextScope = await ScopeAsync(tag, ct);
        var p = nextScope.Settings.SchedulerParameters();
        var now = DateTime.UtcNow;

        // Grading itself is never restricted by the tag filter — only the next card is. Nor by
        // the request's course: a card from a tab in another course still counts. A removed
        // course's words are hidden, though, so they can't gain progress.
        var word = await courses.VisibleWords(currentUser.UserId)
            .FirstOrDefaultAsync(w => w.Id == request.WordId, ct);
        if (word is null) return NotFound();

        var state = await db.SrsStates.FirstOrDefaultAsync(
            s => s.WordId == word.Id && s.Exercise == request.Exercise, ct);
        // An In context card starts only where next would serve one: a word stable in Produce,
        // with sentences (spec §3.9).
        if (state is null && request.Exercise == ExerciseType.InContext
            && !await NewWords(db.Words.Where(w => w.Id == word.Id), ExerciseType.InContext).AnyAsync(ct))
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "This word is not ready for In context.");
        var card = state is null ? null : await fsrsInitializer.CurrentMemoryAsync(state, p, ct);
        var before = state is null ? null : SrsSnapshot.Of(state).WithMemory(card);
        // A lapse = forgetting a card that had a day interval (not a new card, not a repeat).
        var lapse = request.Grade == ReviewGrade.Again && card is not null && state!.IntervalDays > 0;
        if (state is null)
        {
            state = new SrsState { WordId = word.Id, Exercise = request.Exercise, CreatedAt = now };
            db.SrsStates.Add(state);
        }

        // The same fuzz seed as the button hint (BuildCard), so the hint is what gets scheduled.
        var review = Fsrs.Review(card, request.Grade, now, p,
            Fsrs.FuzzUnit(word.Id, request.Exercise, card?.LastReviewed));
        state.Stability = review.Memory.Stability;
        state.Difficulty = review.Memory.Difficulty;
        state.IntervalDays = review.IntervalDays;
        state.Due = review.Due;
        state.LastReviewed = now;
        if (lapse) state.Lapses += 1;

        db.ReviewLog.Add(ReviewLogEntry.Create(
            word.Id, request.Exercise, ReviewKind.Review, request.Grade, now, before, state, review.Retrievability));
        try
        {
            await db.SaveChangesAsync(ct); // state + log row in one transaction
        }
        catch (Exception e) when (e is DbUpdateConcurrencyException || DbErrors.IsUniqueViolation(e))
        {
            // Graded on another device (or set up) since it was read, or two first grades of a
            // new card raced; nothing was saved.
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "This card was just updated elsewhere. Try again.");
        }

        // The answered sentence goes to the back of the word's rotation. A statement of its own:
        // a sentence deleted meanwhile (Bad sentence, an edit) is simply not updated.
        if (request.Exercise == ExerciseType.InContext && request.SentenceId is { } sentenceId)
            await db.ContextSentences
                .Where(s => s.Id == sentenceId && s.WordId == word.Id)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.LastShownAt, now), ct);

        return await BuildNextAsync(nextScope, request.Exercise, ct);
    }

    /// <summary>Study scope: <see cref="AllWords"/> is the user's full dictionary in the current
    /// learning language (used for the global daily-new allowance); <see cref="Words"/> is
    /// additionally narrowed by the optional comma-separated tag filter (OR semantics).</summary>
    private sealed record StudyScope(
        UserSettings Settings, Course Course, IQueryable<Word> AllWords, IQueryable<Word> Words);

    private async Task<StudyScope> ScopeAsync(string? tag, CancellationToken ct)
    {
        var settings = await settingsService.GetOrCreateAsync(currentUser.UserId, ct);
        var course = await courses.ResolveAsync(currentUser.UserId, ct);
        var allWords = db.Words.Where(w =>
            w.UserId == currentUser.UserId && w.LanguageCode == course.LanguageCode);
        var words = allWords;
        if (!string.IsNullOrWhiteSpace(tag))
        {
            var names = tag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            words = words.Where(w => w.WordTags.Any(wt => names.Contains(wt.Tag.Name)));
        }
        return new StudyScope(settings, course, allWords, words);
    }

    // --- selection logic (spec FR-R4/FR-R9, §5.6): due in-session repeats, then new words (newest
    // first, within a daily limit), then due reviews (highest recall first), then learn-ahead. With
    // no daily limit, new words come after the due reviews instead. New words and reviews are
    // picked first among words not reviewed today in another direction (sibling rule). ---

    private async Task<StudyNextResponse> BuildNextAsync(
        StudyScope scope, ExerciseType exercise, CancellationToken ct, int retries = 2)
    {
        var now = DateTime.UtcNow;
        var p = scope.Settings.SchedulerParameters();
        var due = await DueStates(scope.Words, exercise, now)
            .Select(s => new DueCard(s.WordId, s.Stability, s.LastReviewed, s.IntervalDays, s.Due))
            .ToListAsync(ct);
        var allowance = await NewAllowanceAsync(scope.AllWords, exercise, scope.Course.DailyNewLimit, now, ct);
        var limited = scope.Course.DailyNewLimit > 0;

        // An in-session repeat (Again, a new card's learning step, a Study again) is time-sensitive:
        // it comes first, sibling rule or not.
        var wordId = due.Where(s => s.IntervalDays == 0)
            .OrderBy(s => s.Due).Select(s => (Guid?)s.WordId).FirstOrDefault();

        // Sibling rule: a word already reviewed today in another direction goes to the back of the
        // queue, so the directions don't serve the same words one session after the other. Seeing
        // the answer in one direction would give away the other.
        var siblingsReviewedToday = await SiblingsReviewedTodayAsync(scope.Words, exercise, now, ct);
        wordId ??= await PickAsync(
            scope.Words.Where(w => !siblingsReviewedToday.Contains(w.Id)),
            due.Where(s => !siblingsReviewedToday.Contains(s.WordId)).ToList());
        // Only those are left: serve them anyway, so the session can be finished.
        if (wordId is null && siblingsReviewedToday.Count > 0)
            wordId = await PickAsync(
                scope.Words.Where(w => siblingsReviewedToday.Contains(w.Id)),
                due.Where(s => siblingsReviewedToday.Contains(s.WordId)).ToList());

        async Task<Guid?> PickAsync(IQueryable<Word> words, List<DueCard> dueCards)
        {
            // New words before the backlog, so a word added today (e.g. from Translate) is studied
            // today. Only with a daily limit: unlimited new words would starve every review.
            if (limited && allowance > 0 && await NewestNewWordAsync(words, exercise, ct) is { } newWord)
                return newWord;
            if (HighestRecall(dueCards, now, p) is { } review)
                return review;
            return limited ? null : await NewestNewWordAsync(words, exercise, ct);
        }

        wordId ??= await LearnAheadStates(scope.Words, exercise, now)
            .OrderBy(s => s.Due)
            .Select(s => (Guid?)s.WordId)
            .FirstOrDefaultAsync(ct);

        var remaining = await RemainingAsync(scope.Words, exercise, allowance, now, ct);
        if (wordId is null)
            return new StudyNextResponse(null, remaining);

        var word = await db.Words
            .Include(w => w.Translations)
            .Include(w => w.WordTags).ThenInclude(wt => wt.Tag)
            .AsNoTracking()
            .FirstAsync(w => w.Id == wordId, ct);

        var state = await db.SrsStates.AsNoTracking()
            .FirstOrDefaultAsync(s => s.WordId == word.Id && s.Exercise == exercise, ct);
        var card = state is null ? null : await fsrsInitializer.CurrentMemoryAsync(state, p, ct);
        // No memory = FSRS treats the first grade as a new card's (also a never-studied direction
        // that "Study again" made due).
        var isNew = card is null;

        ContextSentence? sentence = null;
        if (exercise == ExerciseType.InContext)
        {
            // The least recently answered sentence; never-answered ones first (Postgres would
            // sort nulls last).
            sentence = await db.ContextSentences.AsNoTracking()
                .Where(s => s.WordId == word.Id)
                .OrderBy(s => s.LastShownAt != null)
                .ThenBy(s => s.LastShownAt)
                .ThenBy(s => s.CreatedAt)
                .ThenBy(s => s.Id)
                .FirstOrDefaultAsync(ct);
            // Ready but no sentence left (a race with Bad sentence or an edit): send the word back
            // for new sentences, so it drops out of the pick, and pick again.
            if (sentence is null)
            {
                await db.Words
                    .Where(w => w.Id == word.Id && !w.ContextSentences.Any())
                    .ExecuteUpdateAsync(u => u
                        .SetProperty(w => w.ContextStatus, ContextStatus.None)
                        .SetProperty(w => w.ContextAttempts, 0)
                        .SetProperty(w => w.ContextForms, new List<string>()), ct);
                return retries > 0
                    ? await BuildNextAsync(scope, exercise, ct, retries - 1)
                    : new StudyNextResponse(null, remaining);
            }
        }

        return new StudyNextResponse(
            BuildCard(word, exercise, scope, card, isNew, now, sentence), remaining);
    }

    private sealed record DueCard(Guid WordId, double? Stability, DateTime? LastReviewed, int IntervalDays, DateTime Due);

    /// <summary>Newest first; Id breaks ties: an import stamps all its words with one CreatedAt.</summary>
    private static Task<Guid?> NewestNewWordAsync(IQueryable<Word> words, ExerciseType exercise, CancellationToken ct) =>
        NewWords(words, exercise)
            .OrderByDescending(w => w.CreatedAt)
            .ThenByDescending(w => w.Id)
            .Select(w => (Guid?)w.Id)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// The due card most likely still remembered. With a backlog, a card that just crossed the
    /// threshold is cheap to keep and losing recall fastest; a long-forgotten one loses little more
    /// by waiting. Cards without FSRS memory yet follow, oldest due first. Computed in memory: the
    /// due set is small.
    /// </summary>
    private static Guid? HighestRecall(List<DueCard> due, DateTime now, FsrsParameters p) =>
        due
            .OrderByDescending(s => s is { Stability: { } st, LastReviewed: { } last }
                ? Fsrs.Retrievability(new MemoryState(st, 5), Fsrs.ElapsedDays(last, now), p.Weights) // R ignores D
                : -1)
            .ThenBy(s => s.Due)
            .ThenBy(s => s.WordId)
            .Select(s => (Guid?)s.WordId)
            .FirstOrDefault();

    /// <summary>Words in scope already reviewed today (UTC day) in a direction other than
    /// <paramref name="exercise"/>. A few hundred ids at most: one day's reviews.</summary>
    private Task<List<Guid>> SiblingsReviewedTodayAsync(
        IQueryable<Word> words, ExerciseType exercise, DateTime now, CancellationToken ct)
    {
        var todayUtc = now.Date;
        return db.SrsStates
            .Where(s => s.Exercise != exercise && s.LastReviewed >= todayUtc && words.Any(w => w.Id == s.WordId))
            .Select(s => s.WordId)
            .Distinct()
            .ToListAsync(ct);
    }

    private IQueryable<SrsState> DueStates(IQueryable<Word> words, ExerciseType exercise, DateTime now) =>
        ServableStates(words, exercise).Where(s => s.Due <= now);

    private IQueryable<SrsState> LearnAheadStates(IQueryable<Word> words, ExerciseType exercise, DateTime now) =>
        ServableStates(words, exercise).Where(s => s.Due > now && s.Due <= now.AddMinutes(LearnAheadMinutes));

    /// <summary>The exercise's cards in scope. An In context card is served only while its word
    /// has sentences: after an edit threw them away, it waits for preparation to refill them.</summary>
    private IQueryable<SrsState> ServableStates(IQueryable<Word> words, ExerciseType exercise) =>
        db.SrsStates.Where(s => s.Exercise == exercise
            && words.Any(w => w.Id == s.WordId)
            && (exercise != ExerciseType.InContext || s.Word.ContextStatus == ContextStatus.Ready));

    /// <summary>Words with no card yet for the exercise. For In context, only words stable in
    /// Produce that have sentences (spec §3.9), so counts, remaining and next agree.</summary>
    private static IQueryable<Word> NewWords(IQueryable<Word> words, ExerciseType exercise) =>
        exercise == ExerciseType.InContext
            ? StudyQueries.InContextCandidates(words).Where(w => w.ContextStatus == ContextStatus.Ready)
            : words.Where(w => !w.SrsStates.Any(s => s.Exercise == exercise));

    private Task<int> NewAllowanceAsync(
        IQueryable<Word> words, ExerciseType exercise, int dailyLimit, DateTime now, CancellationToken ct) =>
        StudyQueries.NewAllowanceAsync(db, words, exercise, dailyLimit, now, ct);

    /// <summary>Distinct words reviewed today (UTC day, per exercise). Only the latest review is
    /// kept per state, so several presses on the same word count once, and resetting or deleting a
    /// word drops it out of today's number.</summary>
    private async Task<int> ReviewedTodayAsync(
        IQueryable<Word> words, ExerciseType exercise, DateTime now, CancellationToken ct)
    {
        var todayUtc = now.Date;
        return await db.SrsStates.CountAsync(s =>
            s.Exercise == exercise && s.LastReviewed >= todayUtc && words.Any(w => w.Id == s.WordId), ct);
    }

    private async Task<int> RemainingAsync(
        IQueryable<Word> words, ExerciseType exercise, int allowance, DateTime now, CancellationToken ct)
    {
        var due = await DueStates(words, exercise, now).CountAsync(ct);
        var learnAhead = await LearnAheadStates(words, exercise, now).CountAsync(ct);
        var fresh = await NewWords(words, exercise).CountAsync(ct);
        return due + learnAhead + Math.Min(fresh, allowance);
    }

    // --- card projection (spec FR-R2: combined known-language sides) ---

    private static StudyCardDto BuildCard(
        Word word, ExerciseType exercise, StudyScope scope, FsrsCard? card, bool isNew, DateTime now,
        ContextSentence? sentence = null)
    {
        var translationsHtml = TranslationsHtml(word, scope.Course.KnownLanguages);
        ContextCardDto? context = null;
        string prompt, answer;
        switch (exercise)
        {
            case ExerciseType.TargetToKnown:
                (prompt, answer) = (word.Term, translationsHtml);
                break;
            case ExerciseType.KnownToTarget:
                (prompt, answer) = (translationsHtml, word.Term);
                break;
            case ExerciseType.InContext: // the sentence's translation is the cue, the word the answer
                var s = sentence ?? throw new InvalidOperationException("An In context card needs a sentence.");
                var gapEnd = Math.Min(s.GapStart + s.Answer.Length, s.Sentence.Length);
                context = new ContextCardDto(
                    s.Id, s.Sentence[..s.GapStart], s.Answer, s.Sentence[gapEnd..],
                    s.Accepted, word.ContextForms, s.Form, s.Translation);
                // Plain text into an HTML field: escaped, like everything that reaches innerHTML.
                (prompt, answer) = (System.Net.WebUtility.HtmlEncode(s.Translation), word.Term);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(exercise), exercise, "No card layout for this exercise.");
        }

        // Each hint is exactly what that grade would schedule (same fuzz seed as Grade).
        var p = scope.Settings.SchedulerParameters();
        var unit = Fsrs.FuzzUnit(word.Id, exercise, card?.LastReviewed);
        string Hint(ReviewGrade grade)
        {
            var review = Fsrs.Review(card, grade, now, p, unit);
            // Interval 0 = back within the session (Again, or a new card's learning step).
            return review.IntervalDays > 0
                ? FormatDays(review.IntervalDays)
                : $"{(int)Math.Round((review.Due - now).TotalMinutes)} min";
        }
        var intervals = new StudyIntervalsDto(
            Hint(ReviewGrade.Again), Hint(ReviewGrade.Hard), Hint(ReviewGrade.Good), Hint(ReviewGrade.Easy));

        return new StudyCardDto(WordMapper.ToDto(word), prompt, answer, isNew, intervals, context);
    }

    /// <summary>All known-language translations combined, in the user's language order.</summary>
    private static string TranslationsHtml(Word word, List<string> knownLanguages)
    {
        var visible = knownLanguages
            .Select(code => word.Translations.FirstOrDefault(t => t.LanguageCode == code))
            .Where(t => t is not null)
            .Cast<WordTranslation>()
            .ToList();
        if (visible.Count == 0) return string.Empty;
        if (visible.Count == 1) return visible[0].Text;
        return string.Join("", visible.Select(t =>
            $"""<div class="translation"><span class="lang">{t.LanguageCode.ToUpperInvariant()}</span> {t.Text}</div>"""));
    }

    /// <summary>"12 d", "3.5 mo", "1.3 y" — FSRS intervals get long.</summary>
    internal static string FormatDays(int days) => days switch
    {
        < 31 => $"{days} d",
        < 365 => string.Create(CultureInfo.InvariantCulture, $"{days / 30.44:0.#} mo"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{days / 365.25:0.#} y"),
    };
}
