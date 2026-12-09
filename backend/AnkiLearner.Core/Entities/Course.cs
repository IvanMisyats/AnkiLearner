namespace AnkiLearner.Core.Entities;

/// <summary>
/// One learning language of a user, with the languages its cards are explained in (spec FR-S1).
/// A user has one or more; the one at <see cref="Position"/> 0 is the primary course, used by
/// requests that don't name a course (design record <c>multi-language.md</c>).
/// </summary>
public class Course
{
    /// <summary>Today's defaults for a new account, same as before courses existed.</summary>
    public const string DefaultLanguage = "da";
    public const int DefaultNewLimit = 20;

    /// <summary>A course added after the first starts lower, so it can't double the daily load.</summary>
    public const int SecondaryNewLimit = 5;

    public Guid UserId { get; set; }

    /// <summary>BCP-47 code of the language learned, e.g. "da". The course's identity: it is never
    /// changed, and words carry the same code in <see cref="Word.LanguageCode"/>.</summary>
    public string LanguageCode { get; set; } = string.Empty;

    /// <summary>Ordered BCP-47 codes the cards are explained in; the first is the main one.
    /// Never contains <see cref="LanguageCode"/>.</summary>
    public List<string> KnownLanguages { get; set; } = [];

    /// <summary>Max new words introduced per day per exercise. 0 = unlimited.</summary>
    public int DailyNewLimit { get; set; } = DefaultNewLimit;

    /// <summary>Order on the dashboard; the lowest is the primary course.</summary>
    public int Position { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>The course a new account starts with.</summary>
    public static Course CreateDefault(Guid userId, DateTime now) => new()
    {
        UserId = userId,
        LanguageCode = DefaultLanguage,
        KnownLanguages = ["en"],
        DailyNewLimit = DefaultNewLimit,
        Position = 0,
        CreatedAt = now,
        UpdatedAt = now,
    };
}
