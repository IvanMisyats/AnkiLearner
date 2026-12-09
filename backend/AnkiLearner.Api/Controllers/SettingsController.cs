using AnkiLearner.Api.Contracts;
using AnkiLearner.Api.Services;
using AnkiLearner.Core;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Srs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AnkiLearner.Api.Controllers;

[ApiController]
[Route("api/settings")]
[Authorize]
public class SettingsController(
    Infrastructure.Data.AppDbContext db,
    ICurrentUser currentUser,
    SettingsService settingsService,
    CourseService courses,
    FsrsInitializer fsrsInitializer) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SettingsDto>> Get(CancellationToken ct)
    {
        var settings = await settingsService.GetOrCreateAsync(currentUser.UserId, ct);
        return SettingsDto.From(settings, await courses.ListAsync(currentUser.UserId, ct));
    }

    /// <summary>The per-user scheduler settings. Languages and limits are per course
    /// (<see cref="CoursesController"/>).</summary>
    [HttpPut]
    public async Task<ActionResult<SettingsDto>> Update(UpdateSettingsRequest request, CancellationToken ct)
    {
        var settings = await settingsService.GetOrCreateAsync(currentUser.UserId, ct);
        var before = settings.SchedulerParameters();
        if (request.MaxIntervalDays is { } max) settings.MaxIntervalDays = max;
        if (request.DesiredRetention is { } retention) settings.DesiredRetention = retention;
        settings.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        // New retention or cap: redo the setup of every card not yet studied under FSRS (spec §5).
        if (!SameScheduler(before, settings.SchedulerParameters()))
            await fsrsInitializer.TrySetUpAsync(currentUser.UserId, onlyUnset: false);

        return SettingsDto.From(settings, await courses.ListAsync(currentUser.UserId, ct));
    }

    private static bool SameScheduler(FsrsParameters a, FsrsParameters b) =>
        a.DesiredRetention == b.DesiredRetention && a.MaxIntervalDays == b.MaxIntervalDays;
}

[ApiController]
[Route("api/languages")]
public class LanguagesController : ControllerBase
{
    /// <summary>Static catalog (spec FR-S5). Anonymous: it is not user data.</summary>
    [HttpGet]
    public ActionResult<IReadOnlyList<Language>> List() => Ok(LanguageCatalog.All);
}
