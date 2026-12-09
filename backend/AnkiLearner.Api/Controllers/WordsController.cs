using AnkiLearner.Api.Contracts;
using AnkiLearner.Api.Services;
using AnkiLearner.Core;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;
using AnkiLearner.Core.Srs;
using AnkiLearner.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Controllers;

[ApiController]
[Route("api/words")]
[Authorize]
public class WordsController(
    AppDbContext db,
    ICurrentUser currentUser,
    SettingsService settingsService,
    CourseService courses,
    IContentSanitizer sanitizer,
    FsrsInitializer fsrsInitializer) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<WordDto>>> List(
        [FromQuery] string? search,
        [FromQuery] string? tag,
        [FromQuery] bool incomplete = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var course = await courses.ResolveAsync(currentUser.UserId, ct);
        var query = ScopedWords(course);
        if (incomplete)
            query = WhereNeedsImproving(query, course.KnownLanguages);

        if (!string.IsNullOrWhiteSpace(search))
        {
            // Escape ILIKE metacharacters so "100%" doesn't match everything.
            var escaped = search.Trim()
                .Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
            var pattern = $"%{escaped}%";
            query = query.Where(w =>
                EF.Functions.ILike(w.Term, pattern) ||
                w.Translations.Any(t => EF.Functions.ILike(t.Text, pattern)));
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            // Comma-separated tag names combine with OR (spec FR-D1).
            var names = tag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            query = query.Where(w => w.WordTags.Any(wt => names.Contains(wt.Tag.Name)));
        }

        var total = await query.CountAsync(ct);
        var words = await InListOrder(query)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(w => w.Translations)
            .Include(w => w.WordTags).ThenInclude(wt => wt.Tag)
            .AsNoTracking()
            .ToListAsync(ct);

        return new PagedResponse<WordDto>(words.Select(ToDto).ToList(), total, page, pageSize);
    }

    /// <summary>The next word that needs improving after <paramref name="after"/>, in list order,
    /// wrapping round to the start (spec FR-D9). Never <paramref name="after"/> itself; null when
    /// no other word needs improving. Saving and skipping both move on, since the position is
    /// what counts, not whether <paramref name="after"/> is still incomplete. An unknown
    /// <paramref name="after"/> (deleted meanwhile) starts from the top.</summary>
    [HttpGet("incomplete/next")]
    public async Task<ActionResult<NextWordResponse>> NextIncomplete([FromQuery] Guid? after, CancellationToken ct)
    {
        var course = await courses.ResolveAsync(currentUser.UserId, ct);
        // Postgres orders the ids with `after` itself included, so its place is known even once it
        // is complete. (Comparing Guids in .NET would not match Postgres's uuid order.)
        var ids = await InListOrder(WhereNeedsImproving(ScopedWords(course), course.KnownLanguages, orId: after))
            .Select(w => w.Id)
            .ToListAsync(ct);

        var index = after is { } id ? ids.IndexOf(id) : -1;
        var next = ids.Skip(index + 1).Concat(ids.Take(Math.Max(index, 0)))
            .Select(i => (Guid?)i)
            .FirstOrDefault();
        return new NextWordResponse(next);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<WordDto>> Get(Guid id, CancellationToken ct)
    {
        var word = await LoadOwnedWordAsync(id, track: false, ct);
        return word is null ? NotFound() : ToDto(word);
    }

    /// <summary>Non-blocking duplicate check for the add/edit form (spec FR-W7). Ignores a
    /// leading article/particle ("aftale" finds "en aftale"); an exact match wins, then the oldest,
    /// then the lowest id.</summary>
    [HttpGet("duplicate")]
    public async Task<ActionResult<DuplicateCheckResponse>> CheckDuplicate(
        [FromQuery] string term, [FromQuery] Guid? excludeId, CancellationToken ct)
    {
        // Editing a word checks within its own course; a new word, within the request's.
        Course course;
        if (excludeId is { } id)
        {
            if (await courses.ForWordAsync(currentUser.UserId, id, ct) is not { } own) return NotFound();
            course = own;
        }
        else course = await courses.ResolveAsync(currentUser.UserId, ct);
        var candidates = TermNormalizer.MatchCandidates(term, course.LanguageCode);
        if (candidates.Count == 0) return new DuplicateCheckResponse(false, null);
        var normalized = TermNormalizer.Normalize(term);

        var query = ScopedWords(course).Where(w => candidates.Contains(w.TermNormalized));
        if (excludeId is not null)
            query = query.Where(w => w.Id != excludeId);

        var match = await query
            .OrderBy(w => w.TermNormalized == normalized ? 0 : 1)
            .ThenBy(w => w.CreatedAt)
            .ThenBy(w => w.Id) // imported words share one CreatedAt
            .Select(w => (Guid?)w.Id)
            .FirstOrDefaultAsync(ct);
        return new DuplicateCheckResponse(match is not null, match);
    }

    [HttpPost]
    public async Task<ActionResult<WordDto>> Create(SaveWordRequest request, CancellationToken ct)
    {
        var course = await courses.ResolveAsync(currentUser.UserId, ct);
        var error = ValidateTranslations(request, course.KnownLanguages);
        if (error is not null) return error;

        var word = new Word
        {
            UserId = currentUser.UserId,
            LanguageCode = course.LanguageCode,
            CreatedAt = DateTime.UtcNow,
        };
        await ApplyAsync(word, request, course.KnownLanguages, ct);
        if (word.TermNormalized.Length == 0)
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "The term is empty after sanitization.");
        db.Words.Add(word);
        await db.SaveChangesAsync(ct);

        var created = await LoadOwnedWordAsync(word.Id, track: false, ct);
        return CreatedAtAction(nameof(Get), new { id = word.Id }, ToDto(created!));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<WordDto>> Update(Guid id, SaveWordRequest request, CancellationToken ct)
    {
        var word = await LoadOwnedWordAsync(id, track: true, ct);
        if (word is null) return NotFound();
        // The word's own course, never the request's: a tab in another course must not reject or
        // drop this word's translations.
        var course = await courses.FindAsync(currentUser.UserId, word.LanguageCode, ct);
        if (course is null) return NotFound(); // its course was removed: the word is hidden
        var error = ValidateTranslations(request, course.KnownLanguages);
        if (error is not null) return error;

        var contextSource = ContextSource.Of(word);
        await ApplyAsync(word, request, course.KnownLanguages, ct);
        if (word.TermNormalized.Length == 0)
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "The term is empty after sanitization.");
        // In context sentences name the old word: throw them away, keep the progress (spec §3.9).
        // Cleared after the save, in its transaction: if sentence preparation holds the row, the
        // save waits for it, and this then also clears what it just wrote.
        var contextChanged = ContextSource.Of(word) != contextSource;
        await using var tx = contextChanged ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.SaveChangesAsync(ct);
        if (tx is not null)
        {
            await db.ContextSentences.Where(s => s.WordId == word.Id).ExecuteDeleteAsync(ct);
            await db.Words.Where(w => w.Id == word.Id).ExecuteUpdateAsync(u => u
                .SetProperty(w => w.ContextStatus, ContextStatus.None)
                .SetProperty(w => w.ContextAttempts, 0)
                .SetProperty(w => w.ContextForms, new List<string>()), ct);
            await tx.CommitAsync(ct);
        }

        var updated = await LoadOwnedWordAsync(id, track: false, ct);
        return ToDto(updated!);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var word = await courses.VisibleWords(currentUser.UserId).FirstOrDefaultAsync(w => w.Id == id, ct);
        if (word is null) return NotFound();

        db.Words.Remove(word); // translations, tag links, and SRS states cascade
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>Forgets this word's SRS progress in every direction, so it is offered as new
    /// again. The word itself, its translations and its tags are untouched (spec FR-D8).
    /// Each deleted state leaves a Reset row in the review log, which keeps the history (FR-R11).</summary>
    [HttpDelete("{id:guid}/progress")]
    public async Task<IActionResult> ResetProgress(Guid id, CancellationToken ct)
    {
        var owned = await courses.VisibleWords(currentUser.UserId).AnyAsync(w => w.Id == id, ct);
        if (!owned) return NotFound();

        var now = DateTime.UtcNow;
        // Log rows and the delete commit together. ExecuteDelete removes whatever exists when it
        // runs, so a concurrent reset deletes nothing instead of failing.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var states = await db.SrsStates.AsNoTracking().Where(s => s.WordId == id).ToListAsync(ct);
        foreach (var state in states)
            db.ReviewLog.Add(ReviewLogEntry.Create(
                id, state.Exercise, ReviewKind.Reset, grade: null, now, SrsSnapshot.Of(state), after: null));
        await db.SaveChangesAsync(ct);
        await db.SrsStates.Where(s => s.WordId == id).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    /// <summary>"Study again": the user forgot this word, so it becomes due now in every direction
    /// (spec FR-D8). Existing states are treated as a lapse; missing directions get a due state.
    /// Unlike a reset, the word does not go back into the new-card queue.</summary>
    [HttpPost("{id:guid}/relearn")]
    public async Task<IActionResult> Relearn(Guid id, CancellationToken ct)
    {
        var owned = await courses.VisibleWords(currentUser.UserId).AnyAsync(w => w.Id == id, ct);
        if (!owned) return NotFound();

        var now = DateTime.UtcNow;
        var p = (await settingsService.GetOrCreateAsync(currentUser.UserId, ct)).SchedulerParameters();
        var states = await db.SrsStates.Where(s => s.WordId == id).ToListAsync(ct);
        // A missing direction gets a state due now; created today, it counts toward the
        // daily-new allowance (FR-R7).
        foreach (var exercise in Enum.GetValues<ExerciseType>())
        {
            var state = states.FirstOrDefault(s => s.Exercise == exercise);
            // In context starts only once Produce is stable and sentences exist (spec §3.9):
            // relearning never opens it, it only resets a card that is already there.
            if (state is null && exercise == ExerciseType.InContext) continue;
            var card = state is null ? null : await fsrsInitializer.CurrentMemoryAsync(state, p, ct);
            var before = state is null ? null : SrsSnapshot.Of(state).WithMemory(card);
            double? retrievability = null;
            if (state is null)
            {
                state = new SrsState { WordId = id, Exercise = exercise, Due = now, CreatedAt = now };
                db.SrsStates.Add(state);
            }
            else
            {
                // Forgotten: Stability drops as for Again, Difficulty stays (no penalty), and the
                // review right after is a same-day one. A never-reviewed card has no memory to
                // drop, and nothing to count as a lapse.
                if (card is { } c)
                {
                    var elapsed = Fsrs.ElapsedDays(c.LastReviewed, now);
                    retrievability = Fsrs.Retrievability(c.Memory, elapsed, p.Weights);
                    var memory = Fsrs.Forget(c.Memory, elapsed, p.Weights);
                    state.Stability = memory.Stability;
                    state.Difficulty = memory.Difficulty;
                    state.LastReviewed = now;
                    // Already in an in-session repeat (interval 0) = not a forgotten review card.
                    if (state.IntervalDays > 0) state.Lapses += 1;
                }
                state.IntervalDays = 0;
                if (state.Due > now) state.Due = now; // an overdue card keeps its place
            }
            // "I forgot this word" is history too (FR-R11).
            db.ReviewLog.Add(ReviewLogEntry.Create(
                id, exercise, ReviewKind.Relearn, grade: null, now, before, state, retrievability));
        }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception e) when (e is DbUpdateConcurrencyException || DbErrors.IsUniqueViolation(e))
        {
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "This word was just updated elsewhere. Try again.");
        }
        return NoContent();
    }

    private IQueryable<Word> ScopedWords(Course course) =>
        db.Words.Where(w =>
            w.UserId == currentUser.UserId && w.LanguageCode == course.LanguageCode);

    /// <summary>The list's order: newest first, then by id, since imported words share one
    /// <c>CreatedAt</c> and paging must be stable.</summary>
    private static IQueryable<Word> InListOrder(IQueryable<Word> words) =>
        words.OrderByDescending(w => w.CreatedAt).ThenByDescending(w => w.Id);

    /// <summary>Words that need improving (spec FR-D1): no transcription, no example, or a current
    /// known language without a translation. The word <paramref name="orId"/> is kept regardless.</summary>
    private static IQueryable<Word> WhereNeedsImproving(IQueryable<Word> words, List<string> known, Guid? orId = null) =>
        words.Where(w => w.Id == orId
            || w.Transcription == null || w.Transcription == ""
            || w.Example == null || w.Example == ""
            || w.Translations.Count(t => known.Contains(t.LanguageCode) && t.Text != "") < known.Count);

    /// <summary>One of the user's words, unless its course was removed (then hidden, as 404).</summary>
    private async Task<Word?> LoadOwnedWordAsync(Guid id, bool track, CancellationToken ct)
    {
        var query = courses.VisibleWords(currentUser.UserId)
            .Include(w => w.Translations)
            .Include(w => w.WordTags).ThenInclude(wt => wt.Tag)
            .Where(w => w.Id == id);
        if (!track) query = query.AsNoTracking();
        return await query.FirstOrDefaultAsync(ct);
    }

    private ActionResult? ValidateTranslations(SaveWordRequest request, List<string> knownLanguages)
    {
        var codes = (request.Translations ?? []).Select(t => t.LanguageCode).ToList();
        if (codes.Distinct().Count() != codes.Count)
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "Duplicate translation language.");
        var unknown = codes.FirstOrDefault(c => !knownLanguages.Contains(c));
        return unknown is null
            ? null
            : Problem(statusCode: StatusCodes.Status400BadRequest,
                title: $"'{unknown}' is not one of your known languages.");
    }

    /// <summary>Applies a save request: sanitizes HTML, upserts translations, resolves tags.</summary>
    private async Task ApplyAsync(Word word, SaveWordRequest request, List<string> knownLanguages, CancellationToken ct)
    {
        word.Term = sanitizer.Sanitize(request.Term);
        word.TermNormalized = TermNormalizer.Normalize(word.Term);
        word.Transcription = string.IsNullOrWhiteSpace(request.Transcription) ? null : request.Transcription.Trim();
        word.PartOfSpeech = string.IsNullOrWhiteSpace(request.PartOfSpeech) ? null : request.PartOfSpeech.Trim();
        word.Gender = string.IsNullOrWhiteSpace(request.Gender) ? null : request.Gender.Trim();
        word.Example = sanitizer.SanitizeOrNull(request.Example);
        word.Notes = sanitizer.SanitizeOrNull(request.Notes);
        word.UpdatedAt = DateTime.UtcNow;

        // Translations: upsert those sent; remove currently-known languages that were omitted.
        // Translations in languages the user no longer knows are preserved untouched (spec FR-S6).
        var requested = request.Translations ?? [];
        var requestedCodes = requested.Select(t => t.LanguageCode).ToHashSet();
        word.Translations.RemoveAll(t =>
            knownLanguages.Contains(t.LanguageCode) && !requestedCodes.Contains(t.LanguageCode));
        foreach (var incoming in requested)
        {
            var existing = word.Translations.FirstOrDefault(t => t.LanguageCode == incoming.LanguageCode);
            if (existing is null)
            {
                existing = new WordTranslation { LanguageCode = incoming.LanguageCode };
                word.Translations.Add(existing);
            }
            existing.Text = sanitizer.Sanitize(incoming.Text);
            existing.ExampleTranslation = sanitizer.SanitizeOrNull(incoming.ExampleTranslation);
        }

        // Tags: replace the set; create missing tags for this user on the fly.
        var tagNames = (request.Tags ?? [])
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        // Load all of the user's tags (small set) so "Animals" vs "animals" reuses
        // the existing tag instead of creating a case-variant duplicate.
        var existingTags = await db.Tags
            .Where(t => t.UserId == currentUser.UserId)
            .ToListAsync(ct);
        var resolved = new List<Tag>();
        foreach (var name in tagNames)
        {
            var tagEntity = existingTags.FirstOrDefault(t =>
                string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            if (tagEntity is null)
            {
                tagEntity = new Tag { UserId = currentUser.UserId, Name = name };
                db.Tags.Add(tagEntity);
            }
            resolved.Add(tagEntity);
        }
        // Same DbContext → EF identity resolution makes reference comparison safe here.
        word.WordTags.RemoveAll(wt => !resolved.Contains(wt.Tag));
        foreach (var tagEntity in resolved)
        {
            if (!word.WordTags.Any(wt => wt.Tag == tagEntity))
                word.WordTags.Add(new WordTag { Tag = tagEntity });
        }
    }

    private static WordDto ToDto(Word w) => WordMapper.ToDto(w);
}
