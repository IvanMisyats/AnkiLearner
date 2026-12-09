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

    /// <summary>The <see cref="Fsrs.WeightsVersion"/> this user's cards were last recalculated
    /// with. Below the current one, the after-startup run recalculates every card from its
    /// history once (<c>FsrsInitializer.RecalculateAllAsync</c>), then sets it.</summary>
    public int WeightsVersion { get; set; } = Fsrs.WeightsVersion;

    /// <summary>The scheduler settings these preferences describe. Every user schedules with the
    /// same weights (ADR-0019); retention and the interval cap are per user.</summary>
    public FsrsParameters SchedulerParameters() =>
        new(Fsrs.DefaultWeights, DesiredRetention, MaxIntervalDays);

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
