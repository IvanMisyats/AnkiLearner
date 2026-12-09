using AnkiLearner.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace AnkiLearner.Tests.Integration;

/// <summary>
/// The Courses migration's data step against a database in the shape before it: settings become
/// the primary course, and words left in other languages get a course each. Runs the real
/// migrations on its own container.
/// </summary>
public class CoursesMigrationTests : IAsyncLifetime
{
    private const string BeforeCourses = "20261208204914_InContextSentences";
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:16").Build();

    public Task InitializeAsync() => _db.StartAsync();
    public Task DisposeAsync() => _db.DisposeAsync().AsTask();

    [Fact]
    public async Task SettingsAndWordLanguages_BecomeCourses()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_db.GetConnectionString()).Options);
        var migrator = db.GetInfrastructure().GetRequiredService<IMigrator>();
        await migrator.MigrateAsync(BeforeCourses);

        var many = Guid.NewGuid();     // learns da from [en, uk]; has words in da, en and sv
        var fallback = Guid.NewGuid(); // learns da from [en]; has words in en
        var plain = Guid.NewGuid();    // settings only
        foreach (var (user, known) in new[] { (many, "{en,uk}"), (fallback, "{en}"), (plain, "{en}") })
        {
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "AspNetUsers" ("Id", "AccessFailedCount", "EmailConfirmed", "LockoutEnabled", "PhoneNumberConfirmed", "TwoFactorEnabled")
                VALUES ({0}, 0, false, false, false, false);
                """, user);
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "UserSettings" ("UserId", "LearningLanguage", "KnownLanguages", "DailyNewLimit", "MaxIntervalDays", "DesiredRetention", "CreatedAt", "UpdatedAt")
                VALUES ({0}, 'da', {1}::text[], 15, 36500, 0.9, now(), now());
                """, user, known);
        }
        foreach (var (user, language) in new[] { (many, "da"), (many, "en"), (many, "en"), (many, "sv"), (fallback, "en") })
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO "Words" ("Id", "UserId", "LanguageCode", "Term", "TermNormalized", "CreatedAt", "UpdatedAt")
                VALUES ({0}, {1}, {2}, 'x', 'x', now(), now());
                """, Guid.NewGuid(), user, language);

        await migrator.MigrateAsync();

        var courses = await db.Courses.AsNoTracking()
            .OrderBy(c => c.UserId).ThenBy(c => c.Position).ToListAsync();

        var manyCourses = courses.Where(c => c.UserId == many).ToList();
        Assert.Equal(["da", "en", "sv"], manyCourses.Select(c => c.LanguageCode));
        Assert.Equal([0, 1, 2], manyCourses.Select(c => c.Position));
        Assert.Equal(["en", "uk"], manyCourses[0].KnownLanguages);
        Assert.Equal(15, manyCourses[0].DailyNewLimit);
        Assert.Equal(["uk"], manyCourses[1].KnownLanguages);     // en removed from the known list
        Assert.Equal(5, manyCourses[1].DailyNewLimit);
        Assert.Equal(["en", "uk"], manyCourses[2].KnownLanguages);

        var fallbackCourses = courses.Where(c => c.UserId == fallback).ToList();
        Assert.Equal(["da", "en"], fallbackCourses.Select(c => c.LanguageCode));
        Assert.Equal(["da"], fallbackCourses[1].KnownLanguages); // nothing left: the primary's language

        var plainCourse = Assert.Single(courses, c => c.UserId == plain);
        Assert.Equal("da", plainCourse.LanguageCode);
        Assert.Equal(["en"], plainCourse.KnownLanguages);
    }
}
