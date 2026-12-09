using AnkiLearner.Core.Entities;
using AnkiLearner.Infrastructure.Data;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Api.Services;

/// <summary>
/// Finds the course a request works in (design record <c>multi-language.md</c>). The client names
/// it in the <see cref="HeaderName"/> header; without the header it is the primary course, so
/// token clients and curl keep working unchanged. Operations on one existing word use the word's
/// own course instead (<see cref="FindAsync"/>), never the header.
/// </summary>
public class CourseService(AppDbContext db, IHttpContextAccessor http)
{
    public const string HeaderName = "X-Learning-Language";

    /// <summary>The user's courses, primary first. A user without any (registration is not atomic
    /// with creating it) gets the default course, as <see cref="SettingsService"/> does for settings.</summary>
    public async Task<List<Course>> ListAsync(Guid userId, CancellationToken ct)
    {
        var courses = await OrderedAsync(userId, ct);
        if (courses.Count > 0) return courses;

        var course = Course.CreateDefault(userId, DateTime.UtcNow);
        db.Courses.Add(course);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e))
        {
            // A parallel request created it first: use theirs.
            db.Entry(course).State = EntityState.Detached;
            return await OrderedAsync(userId, ct);
        }
        return [course];
    }

    /// <summary>The request's course: the one the header names, or the primary course.</summary>
    /// <exception cref="UnknownCourseException">The header names a language the user doesn't learn.</exception>
    public async Task<Course> ResolveAsync(Guid userId, CancellationToken ct)
    {
        var courses = await ListAsync(userId, ct);
        var requested = RequestedLanguage();
        if (requested is null) return courses[0];
        return courses.FirstOrDefault(c => c.LanguageCode == requested)
            ?? throw new UnknownCourseException(requested);
    }

    /// <summary>The user's course for a language (a word's own course), or null when the user no
    /// longer learns it: its words are hidden, so callers answer 404.</summary>
    public Task<Course?> FindAsync(Guid userId, string languageCode, CancellationToken ct) =>
        db.Courses.FirstOrDefaultAsync(c => c.UserId == userId && c.LanguageCode == languageCode, ct);

    /// <summary>The user's words whose course still exists. A removed course's words are hidden
    /// (FR-S7): operations on one word answer 404 for them, as for another user's word.</summary>
    public IQueryable<Word> VisibleWords(Guid userId) =>
        db.Words.Where(w => w.UserId == userId
            && db.Courses.Any(c => c.UserId == userId && c.LanguageCode == w.LanguageCode));

    /// <summary>The course of one of the user's words; null when the word isn't theirs or its
    /// course is gone.</summary>
    public async Task<Course?> ForWordAsync(Guid userId, Guid wordId, CancellationToken ct)
    {
        var language = await db.Words
            .Where(w => w.Id == wordId && w.UserId == userId)
            .Select(w => w.LanguageCode)
            .FirstOrDefaultAsync(ct);
        return language is null ? null : await FindAsync(userId, language, ct);
    }

    /// <summary>The header's language code, lower-cased; null when absent or blank.</summary>
    private string? RequestedLanguage()
    {
        var value = http.HttpContext?.Request.Headers[HeaderName].ToString().Trim();
        return string.IsNullOrEmpty(value) ? null : value.ToLowerInvariant();
    }

    private Task<List<Course>> OrderedAsync(Guid userId, CancellationToken ct) =>
        db.Courses.Where(c => c.UserId == userId)
            .OrderBy(c => c.Position).ThenBy(c => c.LanguageCode)
            .ToListAsync(ct);
}

/// <summary>A request named a course the user doesn't have. Answered 400 by
/// <see cref="UnknownCourseExceptionHandler"/>; a course is never created on the fly.</summary>
public class UnknownCourseException(string languageCode)
    : Exception($"You are not learning '{languageCode}'.")
{
    public string LanguageCode { get; } = languageCode;
}

/// <summary>Turns <see cref="UnknownCourseException"/> into a 400 ProblemDetails, so controllers
/// can resolve the course in one line. Its <c>type</c>, <see cref="ProblemType"/>, lets a client
/// tell this from other 400s: a tab whose course was removed elsewhere reloads its list.</summary>
public class UnknownCourseExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public const string ProblemType = "unknown-course";

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not UnknownCourseException unknown) return false;

        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails =
            {
                Status = StatusCodes.Status400BadRequest, Type = ProblemType, Title = unknown.Message,
            },
        });
    }
}
