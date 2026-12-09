using AnkiLearner.Core.Srs;

namespace AnkiLearner.Core.Entities;

/// <summary>Per-user preferences. Created with defaults at registration (spec §3.2). The learning
/// language, known languages and new-word limit are per <see cref="Course"/>.</summary>
public class UserSettings
{
    public Guid UserId { get; set; }

    /// <summary>Ceiling on the SRS interval, in days. Caps runaway intervals on mature cards.</summary>
    public int MaxIntervalDays { get; set; } = Fsrs.DefaultMaxIntervalDays;

    /// <summary>Target probability of recalling a card when it comes due (FSRS). Lower = fewer
    /// reviews, more forgetting.</summary>
    public double DesiredRetention { get; set; } = Fsrs.DefaultDesiredRetention;

    /// <summary>The user's own 21 FSRS weights (e.g. fitted by Anki's optimizer); null = defaults.</summary>
    public double[]? FsrsWeights { get; set; }

    /// <summary>The scheduler settings these preferences describe.</summary>
    public FsrsParameters SchedulerParameters() =>
        new(FsrsWeights ?? Fsrs.DefaultWeights, DesiredRetention, MaxIntervalDays);

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
