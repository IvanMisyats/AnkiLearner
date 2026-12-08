using AnkiLearner.Core.Entities;
using AnkiLearner.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Services;

/// <summary>Study queries shared by the study endpoints and In context sentence preparation.</summary>
public static class StudyQueries
{
    /// <summary>A word enters In context only once Produce is this stable (days): a word still
    /// being learned is better learned on its own (design record <c>fill-the-gap.md</c>).</summary>
    public const double MinProduceStabilityDays = 7;

    /// <summary>The same bar for an SM-2-era state that has no FSRS memory yet.</summary>
    public const int MinProduceIntervalDays = 7;

    /// <summary>Words stable in Produce that have no In context card yet, whatever the state of
    /// their sentences (spec §3.9).</summary>
    public static IQueryable<Word> InContextCandidates(IQueryable<Word> words) =>
        words.Where(w =>
            w.SrsStates.Any(s => s.Exercise == ExerciseType.KnownToTarget
                && (s.Stability >= MinProduceStabilityDays
                    || (s.Stability == null && s.IntervalDays >= MinProduceIntervalDays)))
            && !w.SrsStates.Any(s => s.Exercise == ExerciseType.InContext));

    /// <summary>How many new cards may still be introduced today (UTC day, per exercise).
    /// A limit of 0 means unlimited.</summary>
    public static async Task<int> NewAllowanceAsync(
        AppDbContext db, IQueryable<Word> words, ExerciseType exercise, int dailyLimit, DateTime now,
        CancellationToken ct)
    {
        if (dailyLimit <= 0) return int.MaxValue;
        var todayUtc = now.Date;
        var introducedToday = await db.SrsStates.CountAsync(s =>
            s.Exercise == exercise && s.CreatedAt >= todayUtc && words.Any(w => w.Id == s.WordId), ct);
        return Math.Max(0, dailyLimit - introducedToday);
    }
}
