using System.Net;
using System.Net.Http.Json;
using AnkiLearner.Api.Contracts;
using AnkiLearner.Core.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AnkiLearner.Tests.Integration;

public class ImproveEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>A client on a host using <paramref name="provider"/>, signed in as a new user who
    /// learns Danish and knows English + Ukrainian.</summary>
    private async Task<HttpClient> CreateClientAsync(IWordLookupProvider provider, bool authenticate = true)
    {
        var client = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton(provider))))
            .CreateClient();
        if (!authenticate) return client;

        var email = $"user-{Guid.NewGuid():N}@test.local";
        var auth = await (await client.PostAsJsonAsync("/api/auth/register", new { email, password = "password123" }))
            .ReadAsAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.AccessToken);
        (await client.PutAsJsonAsync("/api/settings",
            new { learningLanguage = "da", knownLanguages = new[] { "en", "uk" }, dailyNewLimit = 20 }))
            .EnsureSuccessStatusCode();
        return client;
    }

    private static Task<HttpResponseMessage> ImproveAsync(HttpClient client, object body) =>
        client.PostAsJsonAsync("/api/lookup/improve", body);

    private static async Task<Guid> CreateWordAsync(HttpClient client, string term, string english)
    {
        var word = await (await client.PostAsJsonAsync("/api/words", new
        {
            term,
            translations = new[] { new { languageCode = "en", text = english } },
        })).ReadAsAsync<WordDto>();
        return word.Id;
    }

    private static TranslateCard Card(string term, string meaning = "meaning") =>
        new(term, "", "noun", "", new() { ["en"] = [meaning] }, "", new() { ["en"] = "" }, "");

    [Fact]
    public async Task Improve_RequiresAuthentication()
    {
        var client = await CreateClientAsync(new FakeLookupProvider(available: true), authenticate: false);
        var response = await ImproveAsync(client, new { term = "sund" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Improve_WhenUnavailable_Returns503()
    {
        var client = await CreateClientAsync(new FakeLookupProvider(available: false));
        var response = await ImproveAsync(client, new { term = "sund" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Improve_WhenProviderFails_Returns502()
    {
        var client = await CreateClientAsync(new FakeLookupProvider(available: true, throws: true));
        var response = await ImproveAsync(client, new { term = "sund" });
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Improve_WhenProviderReturnsNoUsableCard_Returns502()
    {
        var provider = new FakeLookupProvider(available: true) { OnImprove = (_, _) => [Card("<b></b>"), Card("  ")] };
        var client = await CreateClientAsync(provider);

        var response = await ImproveAsync(client, new { term = "sund" });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Improve_WhenTheFirstCardHasNoTerm_Returns502_RatherThanPromotingAHomograph()
    {
        // Card 0 is the word's own entry; "et sund" must not take its place in the form.
        var provider = new FakeLookupProvider(available: true) { OnImprove = (_, _) => [Card(""), Card("et sund")] };
        var client = await CreateClientAsync(provider);

        var response = await ImproveAsync(client, new { term = "sund" });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<br><hr>")] // nothing but markup
    public async Task Improve_WithoutATerm_Returns400(string term)
    {
        var provider = new FakeLookupProvider(available: true);
        var client = await CreateClientAsync(provider);

        var response = await ImproveAsync(client, new { term });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(provider.LastImproveInput);
    }

    [Fact]
    public async Task Improve_SendsTheWordAsPlainText_ForEveryKnownLanguage_Only()
    {
        var provider = new FakeLookupProvider(available: true);
        var client = await CreateClientAsync(provider);

        (await ImproveAsync(client, new
        {
            term = "at tage med<br><hr><i>Kan du tage vin med til festen?</i>",
            transcription = "",
            example = "<b>Kan</b> du?",
            translations = new[]
            {
                new { languageCode = "en", text = "<ol><li>bring</li><li>take along</li></ol>", exampleTranslation = "Can you?" },
                new { languageCode = "uk", text = "", exampleTranslation = "" }, // a thin word: blank is fine
                new { languageCode = "de", text = "mitbringen", exampleTranslation = "" }, // not a known language
            },
        })).EnsureSuccessStatusCode();

        var input = provider.LastImproveInput!;
        Assert.Equal("at tage med\nKan du tage vin med til festen?", input.Term);
        Assert.Equal("", input.Transcription);
        Assert.Equal("Kan du?", input.Example);
        Assert.Equal(["en", "uk"], input.Translations.Keys);
        Assert.Equal("bring\ntake along", input.Translations["en"]);
        Assert.Equal("", input.Translations["uk"]);
        Assert.Equal("Can you?", input.ExampleTranslations["en"]);
    }

    [Fact]
    public async Task Improve_ReturnsCleanedCards_CappedAtThree_OwnEntryFirst()
    {
        var provider = new FakeLookupProvider(available: true)
        {
            OnImprove = (_, _) =>
            [
                Card("<b>sund</b>", "healthy"),
                Card("et sund", "strait"),
                Card("sund", "sound"),      // same citation form: merges into the first card
                Card("sundhed", "health"),
                Card("usund", "unhealthy"), // over the cap
            ],
        };
        var client = await CreateClientAsync(provider);

        var result = await (await ImproveAsync(client, new { term = "sund" })).ReadAsAsync<ImproveResponse>();

        Assert.Equal(["sund", "et sund", "sundhed"], result.Cards.Select(c => c.Term));
        Assert.Equal(["healthy", "sound"], result.Cards[0].Meanings["en"]);
        Assert.Equal([], result.Cards[0].Meanings["uk"]); // every known language present
    }

    [Fact]
    public async Task Improve_FlagsCardsAlreadySaved_ButNeverTheWordBeingImproved()
    {
        var provider = new FakeLookupProvider(available: true)
        {
            OnImprove = (_, _) => [Card("sund"), Card("et sund"), Card("en blomme")],
        };
        var client = await CreateClientAsync(provider);
        var sund = await CreateWordAsync(client, "sund", "sound, food, well");
        var blomme = await CreateWordAsync(client, "blomme", "plum");

        var excluded = await (await ImproveAsync(client, new { term = "sund", excludeWordId = sund }))
            .ReadAsAsync<ImproveResponse>();
        // "et sund" would match "sund" ignoring the article — but that is the word being improved.
        Assert.Equal([null, null, blomme], excluded.Cards.Select(c => c.ExistingWordId));

        var unexcluded = await (await ImproveAsync(client, new { term = "sund" })).ReadAsAsync<ImproveResponse>();
        Assert.Equal(sund, unexcluded.Cards[0].ExistingWordId);
    }
}
