using AnkiLearner.Core.Srs;
using AnkiLearner.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Services;

/// <summary>
/// After the API has started, sets up FSRS memory for every state not yet studied under FSRS
/// (spec §5): the real work happens once after the FSRS deploy; later runs only redo what an
/// earlier trigger failed to finish (unchanged states are skipped, so they cost a read). Runs in
/// the background, one user at a time, and only logs failures: it must never stop the API from
/// serving. Study works meanwhile — a card without memory is set up on the spot when graded.
/// A user whose cards were scheduled with older weights (<c>UserSettings.WeightsVersion</c>) gets
/// every card recalculated from its history instead, once (ADR-0019).
/// </summary>
public class FsrsSetupOnStartup(IServiceScopeFactory scopes, ILogger<FsrsSetupOnStartup> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        List<Guid> userIds;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            userIds = await db.SrsStates
                .Join(db.Words, s => s.WordId, w => w.Id, (s, w) => w.UserId)
                .Distinct()
                .ToListAsync(stoppingToken);
        }
        catch (Exception e) when (!stoppingToken.IsCancellationRequested)
        {
            log.LogError(e, "FSRS setup: could not list users");
            return;
        }

        // A user without cards has nothing to recalculate: mark them current, so their first
        // cards, scheduled with the current weights, are not recalculated at a later startup.
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.UserSettings
                .Where(s => s.WeightsVersion < Fsrs.WeightsVersion && !userIds.Contains(s.UserId))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.WeightsVersion, Fsrs.WeightsVersion), stoppingToken);
        }
        catch (Exception e) when (!stoppingToken.IsCancellationRequested)
        {
            log.LogError(e, "FSRS: could not mark users without cards as recalculated");
        }

        foreach (var userId in userIds)
        {
            try
            {
                using var scope = scopes.CreateScope(); // a fresh DbContext per user
                var initializer = scope.ServiceProvider.GetRequiredService<FsrsInitializer>();
                var settings = await scope.ServiceProvider.GetRequiredService<SettingsService>()
                    .GetOrCreateAsync(userId, stoppingToken);
                if (settings.WeightsVersion < Fsrs.WeightsVersion)
                {
                    var (count, done) = await initializer.RecalculateAllAsync(userId, stoppingToken);
                    if (done)
                        log.LogInformation("FSRS: {Count} states recalculated with new weights for user {UserId}", count, userId);
                    else
                        log.LogWarning("FSRS: recalculation for user {UserId} not finished ({Count} states saved); retried at the next startup", userId, count);
                }
                else
                {
                    var count = await initializer.SetUpAsync(userId, onlyUnset: false, stoppingToken);
                    if (count > 0) log.LogInformation("FSRS setup: {Count} states for user {UserId}", count, userId);
                }
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(e, "FSRS setup failed for user {UserId}", userId);
            }
        }
    }
}
