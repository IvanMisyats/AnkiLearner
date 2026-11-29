using AnkiLearner.Core;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Services;

/// <summary>Finds the user's saved words that AI-suggested cards already are (Translate FR-T5,
/// Improve FR-W8).</summary>
public class ExistingWordFinder(AppDbContext db, ICurrentUser currentUser)
{
    /// <summary>For each entry (one or more spellings of it), the user's matching word in
    /// <paramref name="learning"/>, with ONE query over the (UserId, LanguageCode, TermNormalized)
    /// index. Same rule as the duplicate check (FR-W7): a leading particle is ignored, an exact
    /// match wins, then the oldest word, then the lowest id. A word that exactly matches one entry
    /// is never a looser match for another: with only "en gift" (poison) saved, the card "gift"
    /// (married) stays unflagged, so the user can add it. <paramref name="excludeWordId"/> is never
    /// a match: Improve passes the word being improved, so its split-off homograph ("et sund"
    /// from "sund") is not reported as that same word.</summary>
    public async Task<Guid?[]> FindAsync(
        List<string[]> entries, string learning, Guid? excludeWordId, CancellationToken ct)
    {
        var candidates = entries
            .Select(forms => forms.SelectMany(f => TermNormalizer.MatchCandidates(f, learning)).ToHashSet())
            .ToList();
        var exact = entries
            .Select(forms => forms.Select(TermNormalizer.Normalize).ToHashSet())
            .ToList();

        var allCandidates = candidates.SelectMany(c => c).Distinct().ToList();
        if (allCandidates.Count == 0) return new Guid?[entries.Count];

        var userId = currentUser.UserId;
        var query = db.Words
            .Where(w => w.UserId == userId && w.LanguageCode == learning && allCandidates.Contains(w.TermNormalized));
        if (excludeWordId is { } excluded)
            query = query.Where(w => w.Id != excluded);
        var words = await query
            .Select(w => new { w.Id, w.TermNormalized, w.CreatedAt })
            .ToListAsync(ct);

        var takenExactly = words
            .Where(w => exact.Any(e => e.Contains(w.TermNormalized)))
            .Select(w => w.Id)
            .ToHashSet();

        return entries.Select((_, i) => words
                .Where(w => candidates[i].Contains(w.TermNormalized)
                    && (exact[i].Contains(w.TermNormalized) || !takenExactly.Contains(w.Id)))
                .OrderBy(w => exact[i].Contains(w.TermNormalized) ? 0 : 1)
                .ThenBy(w => w.CreatedAt)
                .ThenBy(w => w.Id) // imported words share one CreatedAt
                .Select(w => (Guid?)w.Id)
                .FirstOrDefault())
            .ToArray();
    }
}
