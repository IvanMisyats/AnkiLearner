using System.Collections.Concurrent;
using AnkiLearner.Core;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;
using AnkiLearner.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Services;

/// <summary>
/// Writes In context sentences ahead of time (spec §3.9), so studying never waits on the AI. Each
/// run makes at most one AI call. It refills invalidated words that already have an In context
/// card first, then keeps a small buffer of new cards ready. A word whose generation keeps failing
/// is given up on after <see cref="ContextSentenceShaper.MaxAttempts"/>, so it can't block the
/// queue.
/// </summary>
public class ContextSentenceService(
    AppDbContext db,
    IWordLookupProvider provider,
    SettingsService settingsService,
    ContextPrepareGate gate,
    ILogger<ContextSentenceService> logger)
{
    /// <summary>Words per AI call: about 10–20 s on Haiku.</summary>
    public const int BatchSize = 4;

    /// <summary>New In context cards kept ready ahead of the learner (capped by today's allowance).</summary>
    public const int ReadyBuffer = 10;

    public async Task PrepareAsync(Guid userId, CancellationToken ct)
    {
        if (!provider.IsAvailable) return;
        // One run per user at a time, paced (see ContextPrepareGate). A caller turned away has
        // nothing to add: the UI calls again after the next card.
        using var turn = gate.TryEnter(userId);
        if (turn is null) return;

        var settings = await settingsService.GetOrCreateAsync(userId, ct);
        var language = settings.LearningLanguage;
        var translationLanguage = settings.KnownLanguages.FirstOrDefault() ?? "en";
        var now = DateTime.UtcNow;
        var words = db.Words.Where(w => w.UserId == userId && w.LanguageCode == language);

        var batch = await PickBatchAsync(words, settings.DailyNewLimit, now, ct);
        if (batch.Count == 0) return;

        var inputs = batch.Select((w, i) => new ContextWordInput(
            i,
            WordImprover.ToPlainText(w.Term),
            WordImprover.ToPlainText(w.PartOfSpeech),
            WordImprover.ToPlainText(w.Gender),
            Meanings(w, settings.KnownLanguages, translationLanguage))).ToList();

        List<RawContextWord>? raw = null;
        try
        {
            raw = await provider.GenerateContextSentencesAsync(inputs, language, translationLanguage, ct);
            turn.CallMade(failed: false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ProviderAnswerException ex)
        {
            // The AI answered, unusably: maybe because of these words. Each gets an attempt, and
            // later runs retry them one at a time, so one bad word can't sink the others. The AI
            // itself works, so only the usual spacing applies: the attempts bound the cost.
            turn.CallMade(failed: false);
            logger.LogError(ex, "In context sentences: unusable answer for {Count} words", batch.Count);
        }
        catch (Exception ex)
        {
            // An outage, a timeout, a bad key: not the words' fault. Nothing is counted against
            // them; the user's preparation pauses and tries again later.
            turn.CallMade(failed: true);
            logger.LogError(ex, "In context sentences: the AI call failed for {Count} words", batch.Count);
            return;
        }

        // The AI call took seconds: apply to fresh copies, and leave alone a word edited meanwhile.
        // The rows stay locked until the commit. WordsController.Update either finished first (its
        // new term no longer matches, so the word is skipped) or waits, then clears what this wrote.
        var ids = batch.Select(w => w.Id).ToArray();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var current = await db.Words
            .FromSql($"""SELECT * FROM "Words" WHERE "Id" = ANY({ids}) AND "UserId" = {userId} FOR UPDATE""")
            .ToDictionaryAsync(w => w.Id, ct);
        for (var key = 0; key < batch.Count; key++)
        {
            var sent = batch[key];
            if (!current.TryGetValue(sent.Id, out var word)
                || word.ContextStatus != ContextStatus.None
                || ContextSource.Of(word) != ContextSource.Of(sent))
                continue;

            var answer = raw?.FirstOrDefault(r => r.Key == key);
            if (answer is null)
            {
                Fail(word);
                continue;
            }

            var shaped = ContextSentenceShaper.Shape(answer, word.Term, word.LanguageCode);
            if (!shaped.Suitable)
            {
                word.ContextStatus = ContextStatus.Unsuitable;
                continue;
            }
            if (shaped.Sentences.Count == 0)
            {
                Fail(word);
                continue;
            }

            foreach (var s in shaped.Sentences)
                db.ContextSentences.Add(new ContextSentence
                {
                    WordId = word.Id,
                    Sentence = s.Sentence,
                    Answer = s.Answer,
                    GapStart = s.GapStart,
                    Accepted = s.Accepted,
                    Form = s.Form,
                    Translation = s.Translation,
                    CreatedAt = now,
                });
            word.ContextForms = shaped.Forms;
            word.ContextStatus = ContextStatus.Ready;
            word.ContextAttempts = 0;
        }

        // A word given up on loses its In context card: it could never be served again, and a
        // card that silently never comes back is worse. Logged like a reset; the history stays.
        var givenUp = current.Values.Where(w => w.ContextStatus == ContextStatus.Unsuitable).Select(w => w.Id).ToList();
        if (givenUp.Count > 0)
        {
            var cards = await db.SrsStates
                .Where(s => givenUp.Contains(s.WordId) && s.Exercise == ExerciseType.InContext)
                .ToListAsync(ct);
            foreach (var card in cards)
            {
                db.ReviewLog.Add(ReviewLogEntry.Create(
                    card.WordId, card.Exercise, ReviewKind.Reset, grade: null, now, SrsSnapshot.Of(card), after: null));
                db.SrsStates.Remove(card);
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// The words for this run (read-only copies). First, words with an In context card whose
    /// sentences were thrown away. Then, newest first, new candidates while fewer than
    /// min(today's allowance, <see cref="ReadyBuffer"/>) are ready. Words that never failed go in
    /// one batch; when only failed ones are left, one of them is retried alone, so a word the AI
    /// keeps rejecting can't sink the others.
    /// </summary>
    private async Task<List<Word>> PickBatchAsync(
        IQueryable<Word> words, int dailyLimit, DateTime now, CancellationToken ct)
    {
        var withTranslations = words.AsNoTracking().Include(w => w.Translations);

        var invalidated = await withTranslations
            .Where(w => w.ContextStatus == ContextStatus.None
                && w.SrsStates.Any(s => s.Exercise == ExerciseType.InContext))
            .OrderBy(w => w.ContextAttempts)
            .ThenBy(w => w.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        var candidates = StudyQueries.InContextCandidates(words);
        var allowance = await StudyQueries.NewAllowanceAsync(
            db, words, ExerciseType.InContext, dailyLimit, now, ct);
        var ready = await candidates.CountAsync(w => w.ContextStatus == ContextStatus.Ready, ct);
        var needed = Math.Min(allowance, ReadyBuffer) - ready;

        var fresh = needed <= 0
            ? []
            : await StudyQueries.InContextCandidates(withTranslations)
                .Where(w => w.ContextStatus == ContextStatus.None)
                .OrderBy(w => w.ContextAttempts > 0)
                .ThenByDescending(w => w.CreatedAt)
                .ThenByDescending(w => w.Id)
                .Take(Math.Min(needed, BatchSize))
                .ToListAsync(ct);

        var all = invalidated.Concat(fresh).ToList();
        var neverFailed = all.Where(w => w.ContextAttempts == 0).Take(BatchSize).ToList();
        return neverFailed.Count > 0 ? neverFailed : all.Take(1).ToList();
    }

    private static void Fail(Word word)
    {
        word.ContextAttempts += 1;
        if (word.ContextAttempts >= ContextSentenceShaper.MaxAttempts)
            word.ContextStatus = ContextStatus.Unsuitable;
    }

    /// <summary>The word's meanings as plain text, preferably in the translation language.</summary>
    private static string Meanings(Word word, List<string> knownLanguages, string translationLanguage)
    {
        var translation = word.Translations.FirstOrDefault(t => t.LanguageCode == translationLanguage)
            ?? knownLanguages
                .Select(code => word.Translations.FirstOrDefault(t => t.LanguageCode == code))
                .FirstOrDefault(t => t is not null);
        return WordImprover.ToPlainText(translation?.Text);
    }
}

/// <summary>
/// Paces sentence preparation per user: one run at a time, AI calls at least
/// <see cref="CallSpacing"/> apart, and a pause of <see cref="FailureCooldown"/> after a failed
/// call. The spacing caps what a client calling prepare in a loop can spend; the pause keeps an
/// AI outage from using up every word's attempts. In memory, as the API is a single instance; a
/// singleton.
/// </summary>
public sealed class ContextPrepareGate(TimeSpan callSpacing, TimeSpan failureCooldown)
{
    public ContextPrepareGate() : this(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(10)) { }

    public TimeSpan CallSpacing { get; } = callSpacing;
    public TimeSpan FailureCooldown { get; } = failureCooldown;

    internal sealed class UserGate
    {
        public readonly SemaphoreSlim Lock = new(1, 1);
        public DateTime NotBefore; // UTC; only read and written while holding Lock
    }

    private readonly ConcurrentDictionary<Guid, UserGate> _gates = new();

    /// <summary>The user's turn, or null when a run is under way or the user must wait. Dispose
    /// to release; <see cref="Turn.CallMade"/> starts the wait before the next call.</summary>
    public Turn? TryEnter(Guid userId)
    {
        var gate = _gates.GetOrAdd(userId, _ => new UserGate());
        if (!gate.Lock.Wait(0)) return null;
        if (DateTime.UtcNow < gate.NotBefore)
        {
            gate.Lock.Release();
            return null;
        }
        return new Turn(this, gate);
    }

    public sealed class Turn : IDisposable
    {
        private readonly ContextPrepareGate _owner;
        private readonly UserGate _gate;
        private bool _released;

        internal Turn(ContextPrepareGate owner, UserGate gate)
        {
            _owner = owner;
            _gate = gate;
        }

        /// <summary>Records an AI call: the next one may start after the spacing, or after the
        /// cooldown when this one failed.</summary>
        public void CallMade(bool failed) =>
            _gate.NotBefore = DateTime.UtcNow + (failed ? _owner.FailureCooldown : _owner.CallSpacing);

        public void Dispose()
        {
            if (_released) return;
            _released = true;
            _gate.Lock.Release();
        }
    }
}
