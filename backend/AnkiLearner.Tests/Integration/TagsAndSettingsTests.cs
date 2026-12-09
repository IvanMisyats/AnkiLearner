using System.Net;
using System.Net.Http.Json;
using AnkiLearner.Api.Contracts;
using AnkiLearner.Core.Srs;

namespace AnkiLearner.Tests.Integration;

public class TagsAndSettingsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Tags_CreateListRenameDelete_WithCounts()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var created = await (await client.PostAsJsonAsync("/api/tags", new { name = "verbs" }))
            .ReadAsAsync<TagDto>();
        Assert.Equal("verbs", created.Name);
        Assert.Equal(0, created.Count);

        // Attach the tag to a word → count reflects the link.
        await client.PostAsJsonAsync("/api/words", new
        {
            term = "løbe",
            translations = new[] { new { languageCode = "en", text = "to run", exampleTranslation = (string?)null } },
            tags = new[] { "verbs" },
        });
        var list = await (await client.GetAsync("/api/tags")).ReadAsAsync<List<TagDto>>();
        var verbs = Assert.Single(list, t => t.Name == "verbs");
        Assert.Equal(1, verbs.Count);

        var renamed = await (await client.PutAsJsonAsync($"/api/tags/{verbs.Id}", new { name = "verbs-da" }))
            .ReadAsAsync<TagDto>();
        Assert.Equal("verbs-da", renamed.Name);
        Assert.Equal(1, renamed.Count);

        // Deleting the tag unlinks it but keeps the word (spec FR-D6).
        var delete = await client.DeleteAsync($"/api/tags/{verbs.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        var words = await (await client.GetAsync("/api/words")).ReadAsAsync<PagedResponse<WordDto>>();
        Assert.Equal(1, words.Total);
        Assert.Empty(words.Items[0].Tags);
    }

    [Fact]
    public async Task Tags_DuplicateName_Returns409()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        await client.PostAsJsonAsync("/api/tags", new { name = "food" });
        var duplicate = await client.PostAsJsonAsync("/api/tags", new { name = "food" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Tags_AreIsolatedPerUser()
    {
        var alice = await factory.CreateAuthenticatedClientAsync();
        var bob = await factory.CreateAuthenticatedClientAsync();
        var tag = await (await alice.PostAsJsonAsync("/api/tags", new { name = "private" }))
            .ReadAsAsync<TagDto>();

        var bobTags = await (await bob.GetAsync("/api/tags")).ReadAsAsync<List<TagDto>>();
        Assert.DoesNotContain(bobTags, t => t.Name == "private");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/tags/{tag.Id}")).StatusCode);
    }

    [Fact]
    public async Task Settings_UpdateAndReadBack_WithTheCourses()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var updated = await (await client.PutAsJsonAsync("/api/settings", new { maxIntervalDays = 365 }))
            .ReadAsAsync<SettingsDto>();
        Assert.Equal(365, updated.MaxIntervalDays);

        var fetched = await (await client.GetAsync("/api/settings")).ReadAsAsync<SettingsDto>();
        Assert.Equal(365, fetched.MaxIntervalDays);
        var course = Assert.Single(fetched.Courses);
        Assert.Equal("da", course.LanguageCode);
        Assert.Equal(["en"], course.KnownLanguages);
        Assert.Equal(20, course.DailyNewLimit);
        // Deprecated fields, kept one release: the primary course.
        Assert.Equal("da", fetched.LearningLanguage);
        Assert.Equal(["en"], fetched.KnownLanguages);
        Assert.Equal(20, fetched.DailyNewLimit);
    }

    [Fact]
    public async Task Settings_OldClientsLanguageFields_AreIgnored()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var updated = await (await client.PutAsJsonAsync("/api/settings",
                new { learningLanguage = "sv", knownLanguages = new[] { "uk" }, dailyNewLimit = 3, maxIntervalDays = 90 }))
            .ReadAsAsync<SettingsDto>();
        Assert.Equal(90, updated.MaxIntervalDays);
        Assert.Equal("da", updated.LearningLanguage);
        Assert.Equal(["en"], updated.KnownLanguages);
        Assert.Equal(20, updated.DailyNewLimit);
    }

    [Fact]
    public async Task Settings_MaxInterval_DefaultsAndSurvivesAnUpdateThatOmitsIt()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var initial = await (await client.GetAsync("/api/settings")).ReadAsAsync<SettingsDto>();
        Assert.Equal(Fsrs.DefaultMaxIntervalDays, initial.MaxIntervalDays);

        await client.PutAsJsonAsync("/api/settings", new { maxIntervalDays = 90 });

        // Older API clients omit the field entirely — that must not reset the user's choice.
        var afterOmitted = await (await client.PutAsJsonAsync("/api/settings", new { desiredRetention = 0.9 }))
            .ReadAsAsync<SettingsDto>();
        Assert.Equal(90, afterOmitted.MaxIntervalDays);
    }

    [Fact]
    public async Task Settings_Retention_DefaultsSetsAndSurvivesAnUpdateThatOmitsIt()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var initial = await (await client.GetAsync("/api/settings")).ReadAsAsync<SettingsDto>();
        Assert.Equal(Fsrs.DefaultDesiredRetention, initial.DesiredRetention);

        var updated = await (await client.PutAsJsonAsync("/api/settings", new { desiredRetention = 0.85 }))
            .ReadAsAsync<SettingsDto>();
        Assert.Equal(0.85, updated.DesiredRetention);

        var omitted = await (await client.PutAsJsonAsync("/api/settings", new { maxIntervalDays = 400 }))
            .ReadAsAsync<SettingsDto>();
        Assert.Equal(0.85, omitted.DesiredRetention);

        var fetched = await (await client.GetAsync("/api/auth/me")).ReadAsAsync<MeResponse>();
        Assert.Equal(0.85, fetched.Settings.DesiredRetention);
    }

    [Fact]
    public async Task Settings_IgnoresWeightsFromOldClients_EveryoneUsesTheDefaults()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var weights = Fsrs.DefaultWeights.Select(w => Math.Round(w * 1.05, 4)).ToArray();

        var response = await client.PutAsJsonAsync("/api/settings", new { fsrsWeights = weights });

        response.EnsureSuccessStatusCode();
        Assert.DoesNotContain("fsrsWeights", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.99)]
    public async Task Settings_RejectsRetentionOutOfRange(double retention)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var response = await client.PutAsJsonAsync("/api/settings", new
        {
            desiredRetention = retention,
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Languages_CatalogIsPublic()
    {
        var client = factory.CreateClient(); // no auth
        var languages = await (await client.GetAsync("/api/languages")).ReadAsAsync<List<Language>>();
        Assert.Contains(languages, l => l.Code == "da" && l.Name == "Danish");
        Assert.Contains(languages, l => l.Code == "uk");
    }

    private record Language(string Code, string Name);
}
