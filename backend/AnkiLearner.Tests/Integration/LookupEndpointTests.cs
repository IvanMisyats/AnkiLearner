using System.Net;
using System.Net.Http.Json;
using AnkiLearner.Core.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AnkiLearner.Tests.Integration;

/// <summary>Deterministic stand-in so tests never call the real Claude API.</summary>
public class FakeLookupProvider(bool available, bool throws = false) : IWordLookupProvider
{
    public string Name => "Fake";
    public bool IsAvailable => available;

    /// <summary>Builds the raw translate result from (text, sourceLanguage). Defaults to one
    /// Danish card whose term is the text.</summary>
    public Func<string, string?, TranslateResult> OnTranslate { get; set; } = (text, source) =>
        new TranslateResult(
            source ?? "da",
            InputKind.Word,
            new Dictionary<string, string> { ["en"] = $"translation-of-{text}" },
            [
                new TranslateCard(
                    text, "[ˈtɛst]", "noun", "en",
                    new Dictionary<string, List<string>> { ["en"] = ["meaning-en"] },
                    $"Example with {text}.",
                    new Dictionary<string, string> { ["en"] = "translation-en" },
                    "A note."),
            ]);

    /// <summary>The arguments of the last TranslateAsync call.</summary>
    public string? LastTranslateText { get; private set; }
    public string? LastTranslateSource { get; private set; }

    public Task<TranslateResult> TranslateAsync(
        string text, string? sourceLanguage, string targetLanguage, IReadOnlyList<string> knownLanguages,
        CancellationToken ct)
    {
        LastTranslateText = text;
        LastTranslateSource = sourceLanguage;
        if (throws) throw new InvalidOperationException("Simulated provider failure.");
        return Task.FromResult(OnTranslate(text, sourceLanguage));
    }

    /// <summary>Builds the raw Improve cards from the input. Defaults to one card whose term is
    /// the input term, with a meaning per known language.</summary>
    public Func<ImproveInput, IReadOnlyList<string>, List<TranslateCard>> OnImprove { get; set; } = (word, known) =>
    [
        new TranslateCard(
            word.Term, "[ˈtɛst]", "noun", "en",
            known.ToDictionary(c => c, c => new List<string> { $"improved-{c}" }),
            $"Example with {word.Term}.",
            known.ToDictionary(c => c, c => $"example-{c}"),
            "A note."),
    ];

    /// <summary>The input of the last ImproveAsync call.</summary>
    public ImproveInput? LastImproveInput { get; private set; }

    public Task<List<TranslateCard>> ImproveAsync(
        ImproveInput word, string targetLanguage, IReadOnlyList<string> knownLanguages, CancellationToken ct)
    {
        LastImproveInput = word;
        if (throws) throw new InvalidOperationException("Simulated provider failure.");
        return Task.FromResult(OnImprove(word, knownLanguages));
    }

    /// <summary>When set, LookupAsync throws this instead of answering.</summary>
    public Exception? LookupFailure { get; init; }

    public Task<WordLookupResult> LookupAsync(
        string term, string targetLanguage, IReadOnlyList<string> knownLanguages, CancellationToken ct)
    {
        if (LookupFailure is not null) throw LookupFailure;
        if (throws) throw new InvalidOperationException("Simulated provider failure.");
        return Task.FromResult(new WordLookupResult(
            term,
            "[ˈtɛst]",
            "noun",
            "en",
            knownLanguages.ToDictionary(c => c, c => new List<string> { $"meaning-{c}" }),
            $"Example with {term}.",
            knownLanguages.ToDictionary(c => c, c => $"translation-{c}")));
    }

    /// <summary>Builds the raw In context answer from the words. Defaults to two sentences per
    /// word that use the plain term itself as the answer ("Vi taler om {term} i dag.").</summary>
    public Func<IReadOnlyList<ContextWordInput>, List<RawContextWord>> OnGenerateContext { get; set; } = words =>
        words.Select(w => new RawContextWord(
            w.Key,
            true,
            [w.Term + "s"],
            [
                new RawContextSentence($"Vi taler om {w.Term} i dag.", w.Term, [], "base form", $"We talk about {w.Term} today."),
                new RawContextSentence($"Hun kan godt lide {w.Term}.", w.Term, [], "base form", $"She likes {w.Term}."),
            ])).ToList();

    /// <summary>Every GenerateContextSentencesAsync call's words, in order.</summary>
    public List<IReadOnlyList<ContextWordInput>> ContextCalls { get; } = [];

    /// <summary>When set, GenerateContextSentencesAsync throws what this returns, e.g. a
    /// <see cref="ProviderAnswerException"/> (an unusable answer) or a TimeoutException (an outage).</summary>
    public Func<Exception>? ContextFailure { get; set; }

    /// <summary>An unusable answer: it counts against the words.</summary>
    public static Exception UnusableAnswer() => new ProviderAnswerException("Simulated unusable answer.");

    public Task<List<RawContextWord>> GenerateContextSentencesAsync(
        IReadOnlyList<ContextWordInput> words, string targetLanguage, string translationLanguage, CancellationToken ct)
    {
        lock (ContextCalls) ContextCalls.Add(words);
        if (throws) throw new InvalidOperationException("Simulated provider failure.");
        if (ContextFailure is not null) throw ContextFailure();
        return Task.FromResult(OnGenerateContext(words));
    }
}

public class LookupEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private HttpClient CreateClientWithProvider(IWordLookupProvider provider) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton(provider)))).CreateClient();

    private static async Task AuthenticateAsync(HttpClient client)
    {
        var email = $"user-{Guid.NewGuid():N}@test.local";
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { email, password = "password123" });
        var auth = await response.ReadAsAsync<AnkiLearner.Api.Contracts.AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.AccessToken);
    }

    [Fact]
    public async Task Status_ReportsUnavailable_WithoutKey()
    {
        var client = CreateClientWithProvider(new FakeLookupProvider(available: false));
        await AuthenticateAsync(client);

        var status = await (await client.GetAsync("/api/lookup/status"))
            .ReadAsAsync<LookupStatusResponse>();
        Assert.False(status.Available);
    }

    [Fact]
    public async Task Lookup_WhenUnavailable_Returns503()
    {
        var client = CreateClientWithProvider(new FakeLookupProvider(available: false));
        await AuthenticateAsync(client);

        var response = await client.PostAsJsonAsync("/api/lookup", new { term = "hund" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Lookup_ReturnsStructuredResult_ForUsersLanguages()
    {
        var client = CreateClientWithProvider(new FakeLookupProvider(available: true));
        await AuthenticateAsync(client);

        var result = await (await client.PostAsJsonAsync("/api/lookup", new { term = "hund" }))
            .ReadAsAsync<WordLookupResult>();

        Assert.Equal("hund", result.Term);
        // Default settings: known languages = ["en"].
        Assert.Equal(["meaning-en"], result.Meanings["en"]);
        Assert.Equal("translation-en", result.ExampleTranslations["en"]);
    }

    [Fact]
    public async Task Lookup_WhenProviderFails_Returns502()
    {
        var client = CreateClientWithProvider(new FakeLookupProvider(available: true, throws: true));
        await AuthenticateAsync(client);

        var response = await client.PostAsJsonAsync("/api/lookup", new { term = "hund" });
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Lookup_WhenProviderCancelsItself_Returns502()
    {
        // Not the caller's cancellation, so it is a provider failure (FR-P4).
        var client = CreateClientWithProvider(new FakeLookupProvider(available: true)
        {
            LookupFailure = new OperationCanceledException(),
        });
        await AuthenticateAsync(client);

        var response = await client.PostAsJsonAsync("/api/lookup", new { term = "hund" });
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Lookup_RequiresAuthentication()
    {
        var client = CreateClientWithProvider(new FakeLookupProvider(available: true));
        var response = await client.PostAsJsonAsync("/api/lookup", new { term = "hund" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private record LookupStatusResponse(bool Available, string Provider);
}
