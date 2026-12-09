using AnkiLearner.Api.Contracts;
using AnkiLearner.Api.Services;
using AnkiLearner.Core;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;
using AnkiLearner.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Controllers;

/// <summary>
/// The user's learning languages (spec FR-S1/S2, design record <c>multi-language.md</c>). Every
/// change answers with the whole list, primary first, so the client can just replace its copy.
/// </summary>
[ApiController]
[Route("api/courses")]
[Authorize]
public class CoursesController(AppDbContext db, ICurrentUser currentUser, CourseService courses) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<CourseDto>>> List(CancellationToken ct) => await ListDtosAsync(ct);

    /// <summary>Starts learning another language, at the end of the list. Words already stamped
    /// with that language (a course removed earlier) show again.</summary>
    [HttpPost]
    public async Task<ActionResult<List<CourseDto>>> Create(CreateCourseRequest request, CancellationToken ct)
    {
        var code = request.LanguageCode.Trim().ToLowerInvariant();
        if (!LanguageCatalog.IsValid(code))
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: $"Unknown language code '{request.LanguageCode}'.");
        if (ValidateKnown(code, request.KnownLanguages, out var known) is { } error) return error;

        var existing = await courses.ListAsync(currentUser.UserId, ct);
        if (existing.Any(c => c.LanguageCode == code))
            return AlreadyLearning(code);

        var now = DateTime.UtcNow;
        db.Courses.Add(new Course
        {
            UserId = currentUser.UserId,
            LanguageCode = code,
            KnownLanguages = known,
            DailyNewLimit = request.DailyNewLimit ?? Course.SecondaryNewLimit,
            Position = existing.Max(c => c.Position) + 1,
            CreatedAt = now,
            UpdatedAt = now,
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e))
        {
            return AlreadyLearning(code); // added by a parallel request
        }
        return await ListDtosAsync(ct);
    }

    [HttpPut("{code}")]
    public async Task<ActionResult<List<CourseDto>>> Update(string code, UpdateCourseRequest request, CancellationToken ct)
    {
        var course = await courses.FindAsync(currentUser.UserId, code.ToLowerInvariant(), ct);
        if (course is null) return NotFound();
        if (ValidateKnown(course.LanguageCode, request.KnownLanguages, out var known) is { } error) return error;

        course.KnownLanguages = known;
        if (request.DailyNewLimit is { } limit) course.DailyNewLimit = limit;
        course.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return await ListDtosAsync(ct);
    }

    /// <summary>Puts the courses in a new order; the first becomes the primary course.</summary>
    [HttpPut("order")]
    public async Task<ActionResult<List<CourseDto>>> Reorder(ReorderCoursesRequest request, CancellationToken ct)
    {
        var existing = await courses.ListAsync(currentUser.UserId, ct);
        var codes = request.LanguageCodes.Select(Clean).ToList();
        if (codes.Count != existing.Count || !codes.ToHashSet().SetEquals(existing.Select(c => c.LanguageCode)))
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "Send every course's language exactly once.");

        var now = DateTime.UtcNow;
        foreach (var course in existing)
        {
            course.Position = codes.IndexOf(course.LanguageCode);
            course.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        return await ListDtosAsync(ct);
    }

    /// <summary>Stops learning a language. Its words and progress are kept, hidden, and come back
    /// if the course is added again (spec FR-S7). The last course can't be removed.</summary>
    [HttpDelete("{code}")]
    public async Task<ActionResult<List<CourseDto>>> Delete(string code, CancellationToken ct)
    {
        var existing = await courses.ListAsync(currentUser.UserId, ct);
        var course = existing.FirstOrDefault(c => c.LanguageCode == code.ToLowerInvariant());
        if (course is null) return NotFound();
        if (existing.Count == 1)
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "You need at least one language to learn.");

        db.Courses.Remove(course);
        await db.SaveChangesAsync(ct);
        return await ListDtosAsync(ct);
    }

    private async Task<List<CourseDto>> ListDtosAsync(CancellationToken ct) =>
        (await courses.ListAsync(currentUser.UserId, ct)).Select(CourseDto.From).ToList();

    /// <summary>Known languages: from the catalog, without repeats, never the learned one.</summary>
    private ObjectResult? ValidateKnown(string learning, List<string> requested, out List<string> known)
    {
        known = requested.Select(Clean).Distinct().ToList();
        var invalid = known.FirstOrDefault(c => !LanguageCatalog.IsValid(c));
        if (invalid is not null)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: $"Unknown language code '{invalid}'.");
        if (known.Contains(learning))
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "The learning language cannot also be a known language.");
        return null;
    }

    /// <summary>A language code as sent, normalized. JSON allows null in a list: it becomes "",
    /// which no check accepts.</summary>
    private static string Clean(string? code) => code?.Trim().ToLowerInvariant() ?? string.Empty;

    private ObjectResult AlreadyLearning(string code) =>
        Problem(statusCode: StatusCodes.Status409Conflict,
            title: $"You are already learning {LanguageCatalog.DisplayName(code)}.");
}
