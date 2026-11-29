using System.Net.Http.Json;
using AnkiLearner.Api.Contracts;

namespace AnkiLearner.Tests.Integration;

/// <summary>The "Needs improving" filter and the next-word cursor behind the Improve queue
/// (spec FR-D1, FR-D9).</summary>
public class NeedsImprovingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>A new user learning Danish and knowing English + Ukrainian.</summary>
    private async Task<HttpClient> CreateClientAsync()
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        (await client.PutAsJsonAsync("/api/settings",
            new { learningLanguage = "da", knownLanguages = new[] { "en", "uk" }, dailyNewLimit = 20 }))
            .EnsureSuccessStatusCode();
        return client;
    }

    private static object Body(
        string term, string? transcription = "[x]", string? example = "Et eksempel.", bool withUk = true)
    {
        var translations = new List<object> { new { languageCode = "en", text = $"{term}-en" } };
        if (withUk) translations.Add(new { languageCode = "uk", text = $"{term}-uk" });
        return new { term, transcription, example, translations };
    }

    private static async Task<Guid> CreateAsync(HttpClient client, object body) =>
        (await (await client.PostAsJsonAsync("/api/words", body)).ReadAsAsync<WordDto>()).Id;

    private static async Task<Guid?> NextAsync(HttpClient client, Guid? after = null) =>
        (await (await client.GetAsync(
            after is null ? "/api/words/incomplete/next" : $"/api/words/incomplete/next?after={after}"))
            .ReadAsAsync<NextWordResponse>()).WordId;

    [Fact]
    public async Task List_Incomplete_ReturnsWordsMissingIpaExampleOrAKnownLanguage()
    {
        var client = await CreateClientAsync();
        await CreateAsync(client, Body("komplet"));
        var noIpa = await CreateAsync(client, Body("udenipa", transcription: null));
        var noExample = await CreateAsync(client, Body("udeneksempel", example: null));
        var noUk = await CreateAsync(client, Body("udenuk", withUk: false));

        var incomplete = await (await client.GetAsync("/api/words?incomplete=true"))
            .ReadAsAsync<PagedResponse<WordDto>>();
        Assert.Equal(3, incomplete.Total);
        Assert.Equal([noUk, noExample, noIpa], incomplete.Items.Select(w => w.Id)); // newest first

        var all = await (await client.GetAsync("/api/words")).ReadAsAsync<PagedResponse<WordDto>>();
        Assert.Equal(4, all.Total);

        // Combines with the other filters.
        var searched = await (await client.GetAsync("/api/words?incomplete=true&search=udenuk"))
            .ReadAsAsync<PagedResponse<WordDto>>();
        Assert.Equal([noUk], searched.Items.Select(w => w.Id));
    }

    [Fact]
    public async Task NextIncomplete_WalksTheListOrder_WrapsRound_AndMovesOnOnceAWordIsFixed()
    {
        var client = await CreateClientAsync();
        var a = await CreateAsync(client, Body("a", transcription: null));
        var b = await CreateAsync(client, Body("b", transcription: null));
        var c = await CreateAsync(client, Body("c", transcription: null));
        var done = await CreateAsync(client, Body("done")); // newest, complete
        // List order (newest first): done, c, b, a — the queue holds c, b, a.

        Assert.Equal(c, await NextAsync(client));
        Assert.Equal(b, await NextAsync(client, c));
        Assert.Equal(a, await NextAsync(client, b));
        Assert.Equal(c, await NextAsync(client, a)); // wraps round
        Assert.Equal(c, await NextAsync(client, done)); // a complete word still has a place

        // Fixing b (Save & next) keeps its place, so the queue moves on to a, not back to c.
        (await client.PutAsJsonAsync($"/api/words/{b}", Body("b"))).EnsureSuccessStatusCode();
        Assert.Equal(a, await NextAsync(client, b));
        Assert.Equal(c, await NextAsync(client, a));
    }

    [Fact]
    public async Task NextIncomplete_IsNull_WhenNoOtherWordNeedsImproving()
    {
        var client = await CreateClientAsync();
        Assert.Null(await NextAsync(client));

        var only = await CreateAsync(client, Body("eneste", example: null));
        Assert.Equal(only, await NextAsync(client));
        Assert.Null(await NextAsync(client, only));

        // Another user's words never show up.
        var other = await CreateClientAsync();
        await CreateAsync(other, Body("fremmed", example: null));
        Assert.Null(await NextAsync(client, only));
    }
}
