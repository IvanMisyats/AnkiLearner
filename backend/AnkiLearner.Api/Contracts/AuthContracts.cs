using System.ComponentModel.DataAnnotations;

namespace AnkiLearner.Api.Contracts;

// Note: validation attributes must target the record constructor parameters
// (MVC ignores [property:]-targeted metadata on positional records).
public record RegisterRequest(
    [Required, EmailAddress] string Email,
    [Required, MinLength(8)] string Password);

public record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password);

public record UserDto(Guid Id, string Email);

/// <param name="LearningLanguage">Deprecated: the primary course's language. Kept one release for
/// scripts that read it; use <paramref name="Courses"/>.</param>
/// <param name="KnownLanguages">Deprecated: the primary course's known languages.</param>
/// <param name="DailyNewLimit">Deprecated: the primary course's new-word limit.</param>
/// <param name="Courses">The user's learning languages, primary first.</param>
public record SettingsDto(
    string LearningLanguage, List<string> KnownLanguages, int DailyNewLimit, int MaxIntervalDays,
    double DesiredRetention,
    double[]? FsrsWeights, // null = the defaults
    List<CourseDto> Courses)
{
    /// <param name="courses">Ordered, primary first, never empty (<c>CourseService.ListAsync</c>).</param>
    public static SettingsDto From(Core.Entities.UserSettings s, List<Core.Entities.Course> courses)
    {
        var primary = courses[0];
        return new(primary.LanguageCode, primary.KnownLanguages, primary.DailyNewLimit, s.MaxIntervalDays,
            s.DesiredRetention, s.FsrsWeights, courses.Select(CourseDto.From).ToList());
    }
}

/// <summary>One learning language (spec FR-S1). Its place in the list is its order.</summary>
public record CourseDto(string LanguageCode, List<string> KnownLanguages, int DailyNewLimit)
{
    public static CourseDto From(Core.Entities.Course c) => new(c.LanguageCode, c.KnownLanguages, c.DailyNewLimit);
}

public record AuthResponse(string AccessToken, UserDto User);

public record MeResponse(UserDto User, SettingsDto Settings);

public record CreateApiTokenRequest(
    [Required, MaxLength(100)] string Name,
    [Range(1, 3650)] int? ExpiresInDays);

public record ApiTokenDto(
    Guid Id,
    string Name,
    DateTime CreatedAt,
    DateTime? LastUsedAt,
    DateTime? ExpiresAt);

/// <summary>The only response that ever carries the raw token — it cannot be retrieved again.</summary>
public record CreatedApiTokenResponse(ApiTokenDto Token, string Value);
