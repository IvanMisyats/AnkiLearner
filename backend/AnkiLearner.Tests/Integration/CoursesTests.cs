using System.Net;
using System.Net.Http.Json;
using AnkiLearner.Api.Contracts;
using AnkiLearner.Tests.Fixtures;

namespace AnkiLearner.Tests.Integration;

/// <summary>
/// Several learning languages per account (design record multi-language.md): the courses API,
/// which course a request works in, and that courses never leak into each other.
/// </summary>
public class CoursesTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task NewAccount_HasTheDefaultCourse()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var courses = await ListAsync(client);

        var course = Assert.Single(courses);
        Assert.Equal("da", course.LanguageCode);
        Assert.Equal(["en"], course.KnownLanguages);
        Assert.Equal(20, course.DailyNewLimit);
    }

    [Fact]
    public async Task AddedCourse_GoesLast_WithTheSecondaryLimit()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        var courses = await (await client.PostAsJsonAsync("/api/courses",
            new { languageCode = "EN", knownLanguages = new[] { "uk" } })).ReadAsAsync<List<CourseDto>>();

        Assert.Equal(["da", "en"], courses.Select(c => c.LanguageCode));
        Assert.Equal(["uk"], courses[1].KnownLanguages);
        Assert.Equal(5, courses[1].DailyNewLimit);
    }

    [Fact]
    public async Task CreateAndUpdate_ValidateTheLanguages()
    {
        var client = await factory.CreateAuthenticatedClientAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/courses",
            new { languageCode = "xx", knownLanguages = new[] { "en" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/courses",
            new { languageCode = "en", knownLanguages = new[] { "zz" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/courses",
            new { languageCode = "en", knownLanguages = new[] { "en" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/courses",
            new { languageCode = "da", knownLanguages = new[] { "en" } })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/courses/da",
            new { knownLanguages = new[] { "da" }, dailyNewLimit = 20 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/courses/sv",
            new { knownLanguages = new[] { "en" }, dailyNewLimit = 20 })).StatusCode);

        var updated = await (await client.PutAsJsonAsync("/api/courses/da",
            new { knownLanguages = new[] { "uk", "en", "uk" }, dailyNewLimit = 12 })).ReadAsAsync<List<CourseDto>>();
        Assert.Equal(["uk", "en"], updated[0].KnownLanguages);
        Assert.Equal(12, updated[0].DailyNewLimit);

        // An omitted limit stays as it is (0 would mean unlimited).
        var omitted = await (await client.PutAsJsonAsync("/api/courses/da",
            new { knownLanguages = new[] { "en" } })).ReadAsAsync<List<CourseDto>>();
        Assert.Equal(12, omitted[0].DailyNewLimit);

        // JSON allows null in a list: refused, not a crash.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/courses",
            new { languageCode = "en", knownLanguages = new[] { "uk", null } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/courses/order",
            new { languageCodes = new string?[] { null } })).StatusCode);
    }

    [Fact]
    public async Task TheHeader_PicksTheCourse_AndNoHeaderMeansThePrimary()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        await AddEnglishAsync(client);

        client.UseCourseHeader("en");
        await CreateWordAsync(client, "to record", "uk", "записувати");
        client.UseCourseHeader(null); // a token client, curl: no header
        await CreateWordAsync(client, "hund", "en", "dog");

        Assert.Equal(["hund"], await TermsAsync(client));
        client.UseCourseHeader("da");
        Assert.Equal(["hund"], await TermsAsync(client));
        client.UseCourseHeader("EN");
        Assert.Equal(["to record"], await TermsAsync(client));
    }

    [Fact]
    public async Task AnUnknownCourse_IsRefused_NeverCreated()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        client.UseCourseHeader("sv");

        var list = await client.GetAsync("/api/words");
        var create = await client.PostAsJsonAsync("/api/words", new { term = "hund", translations = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.BadRequest, list.StatusCode);
        var problem = await list.Content.ReadAsStringAsync();
        Assert.Contains("You are not learning 'sv'.", problem);
        Assert.Contains("\"type\":\"unknown-course\"", problem); // the client reloads its courses on it
        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        client.UseCourseHeader(null);
        Assert.Equal(["da"], (await ListAsync(client)).Select(c => c.LanguageCode));
    }

    [Fact]
    public async Task AnotherUsersCourse_IsUnknown()
    {
        var alice = await factory.CreateAuthenticatedClientAsync();
        await AddEnglishAsync(alice);
        var bob = await factory.CreateAuthenticatedClientAsync();
        bob.UseCourseHeader("en");

        Assert.Equal(HttpStatusCode.BadRequest, (await bob.GetAsync("/api/words")).StatusCode);
    }

    [Fact]
    public async Task Reorder_ChangesThePrimary()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        await AddEnglishAsync(client);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/courses/order",
            new { languageCodes = new[] { "en" } })).StatusCode);
        var reordered = await (await client.PutAsJsonAsync("/api/courses/order",
            new { languageCodes = new[] { "en", "da" } })).ReadAsAsync<List<CourseDto>>();
        Assert.Equal(["en", "da"], reordered.Select(c => c.LanguageCode));

        await CreateWordAsync(client, "to record", "uk", "записувати"); // no header: now English
        var me = await (await client.GetAsync("/api/auth/me")).ReadAsAsync<MeResponse>();
        Assert.Equal("en", me.Settings.LearningLanguage);
        client.UseCourseHeader("en");
        Assert.Equal(["to record"], await TermsAsync(client));
    }

    [Fact]
    public async Task RemovingACourse_HidesItsWords_AndAddingItBackShowsThem()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.DeleteAsync("/api/courses/da")).StatusCode);

        await AddEnglishAsync(client);
        client.UseCourseHeader("en");
        await CreateWordAsync(client, "to record", "uk", "записувати");

        var word = (await (await client.GetAsync("/api/words")).ReadAsAsync<PagedResponse<WordDto>>()).Items[0];
        var left = await (await client.DeleteAsync("/api/courses/en")).ReadAsAsync<List<CourseDto>>();
        Assert.Equal(["da"], left.Select(c => c.LanguageCode));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/words")).StatusCode);

        // Hidden means hidden for one word too: no reading it, grading it or resetting it.
        client.UseCourseHeader(null);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/words/{word.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/study/grade",
            new { wordId = word.Id, exercise = "TargetToKnown", grade = "Good" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/words/{word.Id}/progress")).StatusCode);

        client.UseCourseHeader(null);
        await AddEnglishAsync(client);
        client.UseCourseHeader("en");
        Assert.Equal(["to record"], await TermsAsync(client));
    }

    [Fact]
    public async Task EditingAWord_UsesItsOwnCourse_NotTheHeader()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        await client.UseCourseAsync("da", ["en", "uk"]);
        var word = await CreateWordAsync(client, "æble", "en", "apple");
        await AddEnglishAsync(client);
        client.UseCourseHeader("en"); // a tab in the English course

        // English is a known language of the Danish course: valid for this word, and kept.
        var update = await client.PutAsJsonAsync($"/api/words/{word.Id}", new
        {
            term = "et æble",
            translations = new[]
            {
                new { languageCode = "en", text = "an apple", exampleTranslation = (string?)null },
                new { languageCode = "uk", text = "яблуко", exampleTranslation = (string?)null },
            },
        });

        var updated = await update.ReadAsAsync<WordDto>();
        Assert.Equal("da", updated.LanguageCode);
        Assert.Contains(updated.Translations, t => t.LanguageCode == "en" && t.Text == "an apple");
        Assert.Contains(updated.Translations, t => t.LanguageCode == "uk" && t.Text == "яблуко");
    }

    [Fact]
    public async Task DuplicateCheck_IsPerCourse_AndAnEditChecksTheWordsOwnCourse()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var hund = await CreateWordAsync(client, "hund", "en", "dog");
        await CreateWordAsync(client, "kat", "en", "cat");
        await AddEnglishAsync(client);
        client.UseCourseHeader("en");

        Assert.False((await DuplicateAsync(client, "kat")).Exists);
        // Editing the Danish word from an English tab still finds its Danish twin.
        var check = await DuplicateAsync(client, "kat", excludeId: hund.Id);
        Assert.True(check.Exists);
    }

    [Fact]
    public async Task Grading_AWordOfAnotherCourse_Works_AndTheNextCardIsFromTheHeadersCourse()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        var hund = await CreateWordAsync(client, "hund", "en", "dog");
        await AddEnglishAsync(client);
        client.UseCourseHeader("en");
        await CreateWordAsync(client, "to record", "uk", "записувати");

        var next = await (await client.PostAsJsonAsync("/api/study/grade",
            new { wordId = hund.Id, exercise = "TargetToKnown", grade = "Good" })).ReadAsAsync<NextDto>();

        Assert.Equal("to record", next.Card!.Word.Term);
    }

    [Fact]
    public async Task StudyCounts_AndNewLimits_ArePerCourse()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        for (var i = 0; i < 8; i++) await CreateWordAsync(client, $"ord{i}", "en", $"word{i}");
        await AddEnglishAsync(client); // limit 5
        client.UseCourseHeader("en");
        for (var i = 0; i < 8; i++) await CreateWordAsync(client, $"word{i}", "uk", $"слово{i}");

        var english = await CountsAsync(client);
        client.UseCourseHeader("da");
        var danish = await CountsAsync(client);

        Assert.Equal(5, english.Single(c => c.Exercise == "TargetToKnown").New);
        Assert.Equal(8, danish.Single(c => c.Exercise == "TargetToKnown").New);
    }

    [Fact]
    public async Task Tags_AreShared_ButListedAndCountedPerCourse()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        await CreateWordAsync(client, "hund", "en", "dog", tags: ["animals"]);
        await AddEnglishAsync(client);
        client.UseCourseHeader("en");
        await CreateWordAsync(client, "a hound", "uk", "гончак", tags: ["animals", "hunting"]);
        await client.PostAsJsonAsync("/api/tags", new { name = "unused" });

        var english = await (await client.GetAsync("/api/tags")).ReadAsAsync<List<TagDto>>();
        client.UseCourseHeader("da");
        var danish = await (await client.GetAsync("/api/tags")).ReadAsAsync<List<TagDto>>();

        Assert.Equal(["animals", "hunting", "unused"], english.Select(t => t.Name));
        Assert.Equal(["animals", "unused"], danish.Select(t => t.Name));
        var animals = danish.Single(t => t.Name == "animals");
        Assert.Equal(1, animals.Count);
        Assert.Equal(2, animals.TotalCount); // deleting it touches both courses
    }

    [Fact]
    public async Task Import_GoesIntoTheCourseItWasUploadedIn()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        await AddEnglishAsync(client);
        client.UseCourseHeader("en");
        var apkg = ApkgFixture.Build(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(),
            notes: [new FixtureNote(1, "a hound", "гончак")],
            cards: [new FixtureCard(NoteId: 1, Ord: 0, Type: 0, Queue: 0, Due: 1, Ivl: 0, Factor: 0, Reps: 0, Lapses: 0)],
            deckName: "English");
        using var content = new MultipartFormDataContent { { new ByteArrayContent(apkg), "file", "en.apkg" } };
        var preview = await (await client.PostAsync("/api/import/apkg", content)).ReadAsAsync<PreviewDto>();

        client.UseCourseHeader("da"); // switched before committing: the upload's course still wins
        (await client.PostAsJsonAsync($"/api/import/apkg/{preview.ImportId}/commit",
            new { importDuplicates = false, importProgress = false })).EnsureSuccessStatusCode();

        Assert.Empty(await TermsAsync(client));
        client.UseCourseHeader("en");
        var english = await (await client.GetAsync("/api/words")).ReadAsAsync<PagedResponse<WordDto>>();
        var imported = Assert.Single(english.Items);
        Assert.Equal("a hound", imported.Term);
        Assert.Equal("uk", Assert.Single(imported.Translations).LanguageCode); // the course's first known language
    }

    // --- helpers ---

    private static async Task AddEnglishAsync(HttpClient client) =>
        (await client.PostAsJsonAsync("/api/courses",
            new { languageCode = "en", knownLanguages = new[] { "uk" } })).EnsureSuccessStatusCode();

    private static async Task<List<CourseDto>> ListAsync(HttpClient client) =>
        await (await client.GetAsync("/api/courses")).ReadAsAsync<List<CourseDto>>();

    private static async Task<WordDto> CreateWordAsync(
        HttpClient client, string term, string language, string text, string[]? tags = null) =>
        await (await client.PostAsJsonAsync("/api/words", new
        {
            term,
            translations = new[] { new { languageCode = language, text, exampleTranslation = (string?)null } },
            tags = tags ?? [],
        })).ReadAsAsync<WordDto>();

    private static async Task<List<string>> TermsAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/words")).ReadAsAsync<PagedResponse<WordDto>>())
        .Items.Select(w => w.Term).ToList();

    private static async Task<DuplicateCheckResponse> DuplicateAsync(HttpClient client, string term, Guid? excludeId = null) =>
        await (await client.GetAsync($"/api/words/duplicate?term={Uri.EscapeDataString(term)}"
            + (excludeId is { } id ? $"&excludeId={id}" : ""))).ReadAsAsync<DuplicateCheckResponse>();

    private static async Task<List<CountsDto>> CountsAsync(HttpClient client) =>
        await (await client.GetAsync("/api/study/counts")).ReadAsAsync<List<CountsDto>>();

    private record CountsDto(string Exercise, int Due, int New, int ReviewedToday);
    private record CardDto(WordDto Word, string Prompt, bool IsNew);
    private record NextDto(CardDto? Card, int Remaining);
    private record PreviewDto(string ImportId, int Total, int New);
}
