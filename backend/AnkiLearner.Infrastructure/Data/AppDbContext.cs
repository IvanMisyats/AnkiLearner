using AnkiLearner.Core;
using AnkiLearner.Core.Entities;
using AnkiLearner.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AnkiLearner.Infrastructure.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<UserSettings> UserSettings => Set<UserSettings>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<Word> Words => Set<Word>();
    public DbSet<WordTranslation> WordTranslations => Set<WordTranslation>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<WordTag> WordTags => Set<WordTag>();
    public DbSet<SrsState> SrsStates => Set<SrsState>();
    public DbSet<ReviewLogEntry> ReviewLog => Set<ReviewLogEntry>();
    public DbSet<ContextSentence> ContextSentences => Set<ContextSentence>();

    // UserSettings columns from before courses (shadow properties, see OnModelCreating).
    public const string LegacyLearningLanguage = "LearningLanguage";
    public const string LegacyKnownLanguages = "KnownLanguages";
    public const string LegacyDailyNewLimit = "DailyNewLimit";
    // Per-user FSRS weights, replaced by one hardcoded set (ADR-0019). Nullable: nothing to fill.
    public const string LegacyFsrsWeights = "FsrsWeights";

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<UserSettings>(e =>
        {
            e.HasKey(s => s.UserId);
            // Moved to Course (design record multi-language.md). The columns stay one release
            // as shadow properties, so a rollback to the previous image still finds them; the
            // code can't read them. Database defaults (the old ones) fill new rows, since nothing
            // sets a shadow property. Optional in the model: EF refuses to save a required
            // collection that has no value, and it leaves a null one to the default. A later
            // release drops them.
            e.Property<string>(LegacyLearningLanguage).HasMaxLength(20).IsRequired().HasDefaultValue("da");
            e.PrimitiveCollection<List<string>>(LegacyKnownLanguages).HasDefaultValueSql("'{en}'");
            e.Property<int>(LegacyDailyNewLimit).HasDefaultValue(20);
            e.PrimitiveCollection<double[]>(LegacyFsrsWeights);
            e.HasOne<AppUser>().WithOne().HasForeignKey<UserSettings>(s => s.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Course>(e =>
        {
            // One course per user and learning language; the key also serves "this user's courses".
            e.HasKey(c => new { c.UserId, c.LanguageCode });
            e.Property(c => c.LanguageCode).HasMaxLength(20);
            e.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RefreshToken>(e =>
        {
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.Property(t => t.TokenHash).HasMaxLength(88);
            e.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ApiToken>(e =>
        {
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.Property(t => t.TokenHash).HasMaxLength(88);
            e.Property(t => t.Name).HasMaxLength(100);
            e.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Word>(e =>
        {
            e.Property(w => w.LanguageCode).HasMaxLength(20);
            e.Property(w => w.Transcription).HasMaxLength(Word.TranscriptionMaxLength);
            e.Property(w => w.PartOfSpeech).HasMaxLength(Word.PartOfSpeechMaxLength);
            e.Property(w => w.Gender).HasMaxLength(Word.GenderMaxLength);
            // Stored as a string for database readability, like SrsState.Exercise.
            e.Property(w => w.ContextStatus).HasConversion<string>().HasMaxLength(20);
            // Dictionary and study views always filter by user + current learning language.
            e.HasIndex(w => new { w.UserId, w.LanguageCode });
            e.HasIndex(w => new { w.UserId, w.LanguageCode, w.TermNormalized });
            e.HasOne<AppUser>().WithMany().HasForeignKey(w => w.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WordTranslation>(e =>
        {
            e.Property(t => t.LanguageCode).HasMaxLength(20);
            e.HasIndex(t => new { t.WordId, t.LanguageCode }).IsUnique();
            e.HasOne(t => t.Word).WithMany(w => w.Translations).HasForeignKey(t => t.WordId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Tag>(e =>
        {
            e.Property(t => t.Name).HasMaxLength(100);
            e.HasIndex(t => new { t.UserId, t.Name }).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WordTag>(e =>
        {
            e.HasKey(wt => new { wt.WordId, wt.TagId });
            e.HasOne(wt => wt.Word).WithMany(w => w.WordTags).HasForeignKey(wt => wt.WordId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(wt => wt.Tag).WithMany(t => t.WordTags).HasForeignKey(wt => wt.TagId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SrsState>(e =>
        {
            // Stored as a string for database readability.
            e.Property(s => s.Exercise).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(s => new { s.WordId, s.Exercise }).IsUnique();
            // Study-next scans by exercise + due date.
            e.HasIndex(s => new { s.Exercise, s.Due });
            // Maps to the xmin system column: optimistic concurrency, no extra column.
            e.Property(s => s.Version).IsRowVersion();
            e.HasOne(s => s.Word).WithMany(w => w.SrsStates).HasForeignKey(s => s.WordId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReviewLogEntry>(e =>
        {
            // Enums stored as strings for database readability, like SrsState.Exercise.
            e.Property(r => r.Exercise).HasConversion<string>().HasMaxLength(30);
            e.Property(r => r.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Source).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Grade).HasConversion<string>().HasMaxLength(20);
            // A card's history, in order.
            e.HasIndex(r => new { r.WordId, r.Exercise, r.ReviewedAt });
            // An Anki revlog row can be imported once per card (re-uploads and retries).
            e.HasIndex(r => new { r.WordId, r.Exercise, r.AnkiRevlogId }).IsUnique()
                .HasFilter("\"AnkiRevlogId\" IS NOT NULL");
            // Deleting a word deletes its history; a reset keeps it (FR-R11).
            e.HasOne(r => r.Word).WithMany().HasForeignKey(r => r.WordId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ContextSentence>(e =>
        {
            e.Property(s => s.Sentence).HasMaxLength(ContextSentenceShaper.MaxSentenceLength);
            e.Property(s => s.Answer).HasMaxLength(ContextSentenceShaper.MaxAnswerLength);
            e.Property(s => s.Form).HasMaxLength(ContextSentenceShaper.MaxFormLabelLength);
            e.Property(s => s.Translation).HasMaxLength(ContextSentenceShaper.MaxTranslationLength);
            // The index behind the FK also serves "this word's sentences".
            e.HasOne(s => s.Word).WithMany(w => w.ContextSentences).HasForeignKey(s => s.WordId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
