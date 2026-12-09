using AnkiLearner.Core.Entities;
using AnkiLearner.Core.Srs;
using AnkiLearner.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Services;

/// <summary>
/// Sets up FSRS memory for states that predate FSRS, and reschedules them (spec §5, "Setting up
/// FSRS"). A state can be set up again as long as it has no FSRS-era review, so this runs after
/// deploy, after an Anki history import and after a change of weights or retention — and never
/// touches a card the user has studied since.
/// </summary>
public class FsrsInitializer(AppDbContext db, SettingsService settingsService, ILogger<FsrsInitializer> log)
{
    /// <summary>
    /// <see cref="SetUpAsync"/> for a trigger whose own change is already saved (an import, a
    /// settings change): a failure is logged, not thrown, and a client disconnect doesn't cancel
    /// it. The after-startup run redoes whatever this didn't finish.
    /// </summary>
    public async Task TrySetUpAsync(Guid userId, bool onlyUnset)
    {
        try
        {
            await SetUpAsync(userId, onlyUnset, CancellationToken.None);
        }
        catch (Exception e)
        {
            log.LogError(e, "FSRS setup failed for user {UserId}", userId);
        }
    }

    /// <summary>The log facts setup needs about one card.</summary>
    private sealed record CardLog(
        long Id, ReviewKind Kind, ReviewSource Source, DateTime ReviewedAt, ReviewGrade? Grade,
        int? IntervalBefore, DateTime? DueBefore, DateTime? PreviousReviewAt, bool HasStability);

    /// <summary>
    /// Sets up the user's eligible states and saves them, one transaction. With
    /// <paramref name="onlyUnset"/> only states without memory are considered; otherwise also
    /// states set up before (history import, new retention, the after-startup run). A state whose
    /// result is unchanged is left alone. Returns how many states changed.
    /// </summary>
    public async Task<int> SetUpAsync(Guid userId, bool onlyUnset, CancellationToken ct)
    {
        var p = (await settingsService.GetOrCreateAsync(userId, ct)).SchedulerParameters();
        var (changed, _) = await ApplyAsync(userId, onlyUnset,
            (state, log, wordCreated, now) => SetUp(state, log, wordCreated, p, now), ct);
        return changed;
    }

    /// <summary>
    /// Recalculates every one of the user's cards from its whole history with the current weights
    /// and reschedules it (ADR-0019), unlike setup also the cards studied under FSRS. Run by the
    /// after-startup run while <see cref="UserSettings.WeightsVersion"/> is behind
    /// <see cref="Fsrs.WeightsVersion"/>; sets it when every card was saved. Returns how many
    /// states changed.
    /// </summary>
    public async Task<(int Changed, bool Done)> RecalculateAllAsync(Guid userId, CancellationToken ct)
    {
        var p = (await settingsService.GetOrCreateAsync(userId, ct)).SchedulerParameters();
        var changed = 0;
        // A card graded while this ran is left out of the save: run again, which redoes only it
        // (every other card now comes out unchanged). Still not done: the next startup tries again.
        var done = false;
        for (var attempt = 0; attempt < 3 && !done; attempt++)
        {
            // Forget what the last attempt loaded: a tracked state would come back with its old
            // values and row version, not as it is now.
            db.ChangeTracker.Clear();
            var (count, allSaved) = await ApplyAsync(userId, onlyUnset: false,
                (state, log, wordCreated, now) => Recalculate(state, log, wordCreated, p, now), ct);
            changed += count;
            done = allSaved;
        }
        if (done)
        {
            var settings = await settingsService.GetOrCreateAsync(userId, ct);
            if (settings.WeightsVersion < Fsrs.WeightsVersion)
            {
                settings.WeightsVersion = Fsrs.WeightsVersion;
                await db.SaveChangesAsync(ct);
            }
        }
        return (changed, done);
    }

    /// <summary>
    /// Loads the user's states (only those without memory, with <paramref name="onlyUnset"/>) with
    /// their logs, lets <paramref name="change"/> update each one in place, and saves the changed
    /// states with their log rows in one transaction. Returns how many changed, and whether all of
    /// them were saved.
    /// </summary>
    private async Task<(int Changed, bool AllSaved)> ApplyAsync(
        Guid userId, bool onlyUnset, Func<SrsState, List<CardLog>, DateTime, DateTime, ReviewLogEntry?> change,
        CancellationToken ct)
    {
        var query = db.SrsStates.Where(s => db.Words.Any(w => w.Id == s.WordId && w.UserId == userId));
        if (onlyUnset) query = query.Where(s => s.Stability == null);
        var states = await query.ToListAsync(ct);
        if (states.Count == 0) return (0, true);

        var wordIds = states.Select(s => s.WordId).Distinct().ToList();
        var wordCreated = await db.Words.Where(w => wordIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => w.CreatedAt, ct);
        var logs = (await db.ReviewLog.AsNoTracking()
                .Where(r => wordIds.Contains(r.WordId))
                .Select(r => new
                {
                    r.WordId, r.Exercise,
                    Log = new CardLog(r.Id, r.Kind, r.Source, r.ReviewedAt, r.Grade,
                        r.IntervalBefore, r.DueBefore, r.PreviousReviewAt, r.StabilityAfter != null),
                })
                .ToListAsync(ct))
            .ToLookup(x => (x.WordId, x.Exercise), x => x.Log);

        var now = DateTime.UtcNow;
        var rows = new Dictionary<SrsState, ReviewLogEntry>();
        foreach (var state in states)
        {
            var log = logs[(state.WordId, state.Exercise)].ToList();
            if (change(state, log, wordCreated[state.WordId], now) is { } entry)
            {
                db.ReviewLog.Add(entry);
                rows[state] = entry;
            }
        }

        // One transaction. A state graded (or set up by another run) since it was loaded fails
        // its row-version check: drop that state and its log row, and save the rest.
        var allSaved = true;
        while (true)
        {
            try
            {
                await db.SaveChangesAsync(ct);
                return (rows.Count, allSaved);
            }
            catch (DbUpdateConcurrencyException e)
            {
                var conflicts = e.Entries.Select(x => x.Entity).OfType<SrsState>().ToList();
                if (conflicts.Count == 0) throw;
                allSaved = false;
                foreach (var state in conflicts)
                {
                    db.Entry(state).State = EntityState.Detached;
                    if (rows.Remove(state, out var row)) db.Entry(row).State = EntityState.Detached;
                }
            }
        }
    }

    /// <summary>
    /// A state's FSRS memory: the stored one, or — for a card graded, previewed or relearned
    /// before the after-deploy run reached it — the one setup would give it now (nothing saved).
    /// Null when the card has never been reviewed.
    /// </summary>
    public async Task<FsrsCard?> CurrentMemoryAsync(SrsState state, FsrsParameters p, CancellationToken ct)
    {
        if (state is { Stability: { } s, Difficulty: { } d, LastReviewed: { } last })
            return new FsrsCard(new MemoryState(s, d), last);

        var log = await db.ReviewLog.AsNoTracking()
            .Where(r => r.WordId == state.WordId && r.Exercise == state.Exercise)
            .Select(r => new CardLog(r.Id, r.Kind, r.Source, r.ReviewedAt, r.Grade,
                r.IntervalBefore, r.DueBefore, r.PreviousReviewAt, r.StabilityAfter != null))
            .ToListAsync(ct);
        var wordCreated = await db.Words.Where(w => w.Id == state.WordId).Select(w => w.CreatedAt).FirstAsync(ct);
        return Compute(state, CurrentLife(log, state, wordCreated), p.Weights);
    }

    /// <summary>Sets up one state in place; returns the Setup log row, or null if the state is
    /// not eligible or was never reviewed.</summary>
    private static ReviewLogEntry? SetUp(
        SrsState state, List<CardLog> log, DateTime wordCreated, FsrsParameters p, DateTime now)
    {
        var life = CurrentLife(log, state, wordCreated);
        // Studied under FSRS already: its memory comes from real reviews now.
        if (life.Any(r => r.HasStability && r.Kind is ReviewKind.Review or ReviewKind.Relearn)) return null;

        if (Compute(state, life, p.Weights) is not { } card) return null;

        var before = SrsSnapshot.Of(state);
        var interval = Fsrs.Fuzz(Fsrs.NextInterval(card.Memory.Stability, p),
            Fsrs.FuzzUnit(state.WordId, state.Exercise, card.LastReviewed), p.MaxIntervalDays);
        var due = card.LastReviewed.AddDays(interval);
        // Same result as last time (a re-run, a setting that changes nothing here): no new row.
        if (state.Stability == card.Memory.Stability && state.Difficulty == card.Memory.Difficulty
            && state.LastReviewed == card.LastReviewed && state.IntervalDays == interval && state.Due == due)
            return null;

        state.Stability = card.Memory.Stability;
        state.Difficulty = card.Memory.Difficulty;
        state.LastReviewed = card.LastReviewed;
        state.IntervalDays = interval;
        state.Due = due; // in the past = due now

        return ReviewLogEntry.Create(state.WordId, state.Exercise, ReviewKind.Setup, grade: null, now, before, state);
    }

    /// <summary>
    /// Recalculates one state in place from its whole history; returns its log row, or null if
    /// nothing changed or the card was never reviewed. A card not studied under FSRS is simply set
    /// up again. A studied one starts from the memory setup gives it before its first site review,
    /// then replays every later review (site or Anki) and Study again in time order, each as its
    /// button computed it, with today's retention and interval cap. So a card graded under the same
    /// weights, retention and cap comes out exactly as it is.
    /// </summary>
    private static ReviewLogEntry? Recalculate(
        SrsState state, List<CardLog> log, DateTime wordCreated, FsrsParameters p, DateTime now)
    {
        var life = CurrentLife(log, state, wordCreated);
        var site = life.Where(r => r.HasStability
            && (r.Kind == ReviewKind.Relearn || r.Kind == ReviewKind.Review && r.Grade is not null)).ToList();
        if (site.Count == 0) return SetUp(state, log, wordCreated, p, now);

        var first = site[0];
        var anki = life.Where(r => r.Source == ReviewSource.Anki && r.Kind == ReviewKind.Review && r.Grade is not null).ToList();
        var card = StartingMemory(state, life, site, anki.Where(r => r.ReviewedAt < first.ReviewedAt).ToList(), p.Weights);

        // Site events and any Anki review after the first one (a "history only" import of reviews
        // done in Anki meanwhile), in time order.
        var events = site.Concat(anki.Where(r => r.ReviewedAt >= first.ReviewedAt))
            .OrderBy(r => r.ReviewedAt).ThenBy(r => r.Id).ToList();
        var (interval, due) = (state.IntervalDays, state.Due);
        DateTime? replayedDue = null; // the due date the replay has given the card so far
        foreach (var e in events)
        {
            if (e.Kind == ReviewKind.Relearn)
            {
                // Study again, as its button does: forgotten, as if Again were pressed, and due now
                // unless it was already due earlier (an overdue card keeps its place).
                if (card is { } c)
                    card = new FsrsCard(Fsrs.Forget(c.Memory, Fsrs.ElapsedDays(c.LastReviewed, e.ReviewedAt), p.Weights),
                        e.ReviewedAt);
                var dueBefore = replayedDue ?? e.DueBefore ?? e.ReviewedAt;
                (interval, due) = (0, dueBefore < e.ReviewedAt ? dueBefore : e.ReviewedAt);
                replayedDue = due;
                continue;
            }
            // The same call, fuzz seed included, as the grade button (StudyController.Grade).
            var review = Fsrs.Review(card, e.Grade!.Value, e.ReviewedAt, p,
                Fsrs.FuzzUnit(state.WordId, state.Exercise, card?.LastReviewed));
            card = new FsrsCard(review.Memory, e.ReviewedAt);
            (interval, due) = (review.IntervalDays, review.Due);
            replayedDue = due;
        }
        if (card is not { } result) return null;

        if (state.Stability == result.Memory.Stability && state.Difficulty == result.Memory.Difficulty
            && state.LastReviewed == result.LastReviewed && state.IntervalDays == interval && state.Due == due)
            return null;

        var before = SrsSnapshot.Of(state);
        state.Stability = result.Memory.Stability;
        state.Difficulty = result.Memory.Difficulty;
        state.LastReviewed = result.LastReviewed;
        state.IntervalDays = interval;
        state.Due = due;
        // A Setup row, not a kind of its own: an image from before this one must still read the
        // log after a rollback. It is written after the card's site reviews, so it is never a
        // starting point: StartingMemory reads only a Setup row before them, and Compute only
        // runs for cards never studied. (For a card graded before any setup, it is the first
        // Setup row; its "before" columns then hold FSRS values, not SM-2 ones.)
        return ReviewLogEntry.Create(state.WordId, state.Exercise, ReviewKind.Setup, grade: null, now, before, state);
    }

    /// <summary>
    /// The memory a studied card had just before its first site review, worked out with the
    /// current weights: from the first Setup row's SM-2 snapshot and the Anki history before it,
    /// or, for a card graded before any setup reached it, from the snapshot that review saw. Null
    /// for a card that was new then.
    /// </summary>
    private static FsrsCard? StartingMemory(
        SrsState state, List<CardLog> life, List<CardLog> site, List<CardLog> ankiBefore, IReadOnlyList<double> w)
    {
        var first = site[0];
        var setup = life.TakeWhile(r => r != first).FirstOrDefault(r => r.Kind == ReviewKind.Setup);
        // Lapses counted on the site since are replayed, so they don't also raise the starting D.
        var siteLapses = site.Count(r => r.IntervalBefore > 0 && (r.Kind == ReviewKind.Relearn || r.Grade == ReviewGrade.Again));
        var lapses = Math.Max(0, state.Lapses - siteLapses);
        var history = ankiBefore.Select(r => new HistoryReview(r.ReviewedAt, r.Grade!.Value, r.IntervalBefore)).ToList();

        if (setup is not null)
            return FsrsSetup.MemoryFor(new LegacyCard(setup.IntervalBefore ?? 0, lapses, state.Repetitions,
                setup.PreviousReviewAt, setup.DueBefore ?? state.Due), history, w);

        // Worked out on the spot: that review's "before" date is the memory's own date, which is
        // the last Anki review's when the history was the newer story. Then the history is the start.
        var siteReviewed = first.PreviousReviewAt;
        if (history.Count > 0 && siteReviewed == history.Max(h => h.At)) siteReviewed = null;
        return FsrsSetup.MemoryFor(new LegacyCard(first.IntervalBefore ?? 0, lapses, state.Repetitions,
            siteReviewed, first.DueBefore ?? first.ReviewedAt), history, w);
    }

    /// <summary>
    /// The card's log since its state last started over: after the latest reset. For a state
    /// created on the site, Anki history older than the state is stale too (the word was reset or
    /// re-added before the log existed). An imported state is dated back to the Anki collection's
    /// creation, before its word — its whole Anki history belongs to it.
    /// </summary>
    private static List<CardLog> CurrentLife(List<CardLog> log, SrsState state, DateTime wordCreated)
    {
        var lastReset = log.Where(r => r.Kind == ReviewKind.Reset).Select(r => (DateTime?)r.ReviewedAt).Max();
        var historyFrom = state.CreatedAt < wordCreated ? DateTime.MinValue : state.CreatedAt;
        return log
            .Where(r => lastReset is null || r.ReviewedAt > lastReset)
            .Where(r => r.Source != ReviewSource.Anki || r.ReviewedAt >= historyFrom)
            .OrderBy(r => r.ReviewedAt).ThenBy(r => r.Id)
            .ToList();
    }

    private static FsrsCard? Compute(SrsState state, List<CardLog> life, IReadOnlyList<double> w)
    {
        // A state set up before has its SM-2 values in the first Setup row.
        var firstSetup = life.FirstOrDefault(r => r.Kind == ReviewKind.Setup);
        var legacy = firstSetup is null
            ? new LegacyCard(state.IntervalDays, state.Lapses, state.Repetitions, state.LastReviewed, state.Due)
            : new LegacyCard(firstSetup.IntervalBefore ?? 0, state.Lapses, state.Repetitions,
                firstSetup.PreviousReviewAt, firstSetup.DueBefore ?? state.Due);

        var history = life
            .Where(r => r.Source == ReviewSource.Anki && r.Kind == ReviewKind.Review && r.Grade is not null)
            .Select(r => new HistoryReview(r.ReviewedAt, r.Grade!.Value, r.IntervalBefore))
            .ToList();
        return FsrsSetup.MemoryFor(legacy, history, w);
    }
}
