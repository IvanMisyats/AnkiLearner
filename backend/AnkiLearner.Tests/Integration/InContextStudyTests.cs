using System.Net;
using System.Net.Http.Json;
using AnkiLearner.Api.Contracts;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AnkiLearner.Tests.Integration;

/// <summary>Studying In context (spec §3.9): counts, the served card and its sentence, grading,
/// Bad sentence, and cards whose sentences were thrown away.</summary>
public class InContextStudyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record Counts(string Exercise, int Due, int New, int ReviewedToday);
    private record Context(
        Guid SentenceId, string Before, string Answer, string After,
        List<string> Accepted, List<string> Forms, string Form, string Translation);
    private record Intervals(string Again, string Hard, string Good, string Easy);
    private record Card(WordDto Word, string Prompt, string Answer, bool IsNew, Intervals Intervals, Context? Context);
    private record Next(Card? Card, int Remaining);

    private static async Task<List<Counts>> CountsAsync(InContextSession s) =>
        await (await s.Client.GetAsync("/api/study/counts")).ReadAsAsync<List<Counts>>();

    private static async Task<Counts> InContextCountsAsync(InContextSession s) =>
        Assert.Single(await CountsAsync(s), c => c.Exercise == "InContext");

    private static async Task<Next> NextAsync(InContextSession s) =>
        await (await s.Client.GetAsync("/api/study/next?exercise=InContext")).ReadAsAsync<Next>();

    private static async Task<Next> GradeAsync(InContextSession s, Card card, string grade) =>
        await (await s.GradeAsync(card.Word.Id, "InContext", grade, card.Context!.SentenceId)).ReadAsAsync<Next>();

    /// <summary>A word stable in Produce with its sentences written.</summary>
    private static async Task<Guid> ReadyWordAsync(InContextSession s, string term, string english = "meaning")
    {
        var id = await s.CreateStableWordAsync(term, english);
        await s.PrepareAsync();
        Assert.Equal(ContextStatus.Ready, (await s.LoadAsync(id)).ContextStatus);
        return id;
    }

    [Fact]
    public async Task Counts_OfferInContext_WithTheAi_OrWithExistingCards()
    {
        var s = await factory.StartAsync();
        var id = await s.CreateStableWordAsync("hund");
        Assert.Equal(new Counts("InContext", 0, 0, 0), await InContextCountsAsync(s)); // no sentences yet

        await s.PrepareAsync();
        Assert.Equal(new Counts("InContext", 0, 1, 0), await InContextCountsAsync(s));

        // The same user on a host without the AI: no In context, until they have a card.
        var offline = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
                services.Replace(ServiceDescriptor.Singleton<IWordLookupProvider>(new FakeLookupProvider(available: false)))))
            .CreateClient();
        offline.DefaultRequestHeaders.Authorization = s.Client.DefaultRequestHeaders.Authorization;
        var offlineSession = s with { Client = offline };
        Assert.DoesNotContain(await CountsAsync(offlineSession), c => c.Exercise == "InContext");

        (await s.GradeAsync(id, "InContext", "Good")).EnsureSuccessStatusCode();
        Assert.Contains(await CountsAsync(offlineSession), c => c.Exercise == "InContext");
    }

    [Fact]
    public async Task Next_ServesAReadyStableWord_WithItsSentence()
    {
        var s = await factory.StartAsync();
        await s.CreateWordAsync("kat"); // not studied in Produce: never offered
        var id = await ReadyWordAsync(s, "hund", "dog");

        var next = await NextAsync(s);

        Assert.Equal(1, next.Remaining);
        var card = Assert.IsType<Card>(next.Card);
        Assert.Equal(id, card.Word.Id);
        Assert.True(card.IsNew);
        var c = Assert.IsType<Context>(card.Context);
        Assert.Equal("Vi taler om ", c.Before);
        Assert.Equal("hund", c.Answer);
        Assert.Equal(" i dag.", c.After);
        Assert.Equal("We talk about hund today.", c.Translation);
        Assert.Equal("base form", c.Form);
        Assert.Contains("hunds", c.Forms);
        Assert.Equal("We talk about hund today.", card.Prompt);
        Assert.Equal("hund", card.Answer);
        Assert.Equal("10 min", card.Intervals.Good); // a new card's learning step
    }

    [Fact]
    public async Task Prompt_EscapesTheTranslation()
    {
        var s = await factory.StartAsync();
        s.Provider.OnGenerateContext = words =>
        [
            .. words.Select(w => new RawContextWord(w.Key, true, [],
                [new RawContextSentence("Hun siger hund.", "hund", [], "x", "She says \"dog\" & 5 < 6.")])),
        ];
        await ReadyWordAsync(s, "hund");

        var card = (await NextAsync(s)).Card!;

        Assert.Equal("She says \"dog\" & 5 < 6.", card.Context!.Translation); // plain text
        Assert.Equal("She says &quot;dog&quot; &amp; 5 &lt; 6.", card.Prompt); // HTML field
    }

    [Fact]
    public async Task Grading_RotatesTheSentences()
    {
        var s = await factory.StartAsync();
        await ReadyWordAsync(s, "hund");

        var first = (await NextAsync(s)).Card!;
        // Good on a new card: back in 10 minutes, served now as learn-ahead with the other sentence.
        var second = (await GradeAsync(s, first, "Good")).Card!;
        Assert.Equal(first.Word.Id, second.Word.Id);
        Assert.NotEqual(first.Context!.SentenceId, second.Context!.SentenceId);

        // Both shown: the one answered longest ago comes back.
        var third = (await GradeAsync(s, second, "Again")).Card!;
        Assert.Equal(first.Context.SentenceId, third.Context!.SentenceId);
    }

    [Fact]
    public async Task Grade_StartsNoCard_ForAWordWithoutSentences()
    {
        var s = await factory.StartAsync();
        var id = await s.CreateStableWordAsync("hund");

        var response = await s.GradeAsync(id, "InContext", "Good");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        // Sentences, but Produce was forgotten since (stability falls below a week).
        var forgotten = await ReadyWordAsync(s, "kat");
        (await s.GradeAsync(forgotten, "KnownToTarget", "Again")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await s.GradeAsync(forgotten, "InContext", "Good")).StatusCode);
    }

    [Fact]
    public async Task CountsRemainingAndNext_Agree()
    {
        var s = await factory.StartAsync();
        await ReadyWordAsync(s, "en");
        await ReadyWordAsync(s, "to");
        var unsuitable = await s.CreateStableWordAsync("tre");
        s.Provider.OnGenerateContext = words => [.. words.Select(w => new RawContextWord(w.Key, false, [], []))];
        await s.PrepareAsync();
        Assert.Equal(ContextStatus.Unsuitable, (await s.LoadAsync(unsuitable)).ContextStatus);
        s.Provider.ContextFailure = FakeLookupProvider.UnusableAnswer;
        await s.CreateStableWordAsync("fire"); // stable, but its sentences failed: not ready
        await s.PrepareAsync();

        Assert.Equal(2, (await InContextCountsAsync(s)).New);
        var next = await NextAsync(s);
        Assert.Equal(2, next.Remaining);

        var served = new List<string>();
        for (var card = next.Card; card is not null; card = (await GradeAsync(s, card, "Easy")).Card)
            served.Add(card.Answer);
        Assert.Equal(["to", "en"], served); // newest first; Easy schedules days, so no repeat
    }

    [Fact]
    public async Task BadSentence_DeletesIt_AndTheLastOneSendsTheWordBackForNewSentences()
    {
        var s = await factory.StartAsync();
        var id = await ReadyWordAsync(s, "hund");
        var sentences = (await s.LoadAsync(id)).ContextSentences;

        var other = await factory.StartAsync();
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.Client.DeleteAsync($"/api/study/in-context/sentences/{sentences[0].Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent,
            (await s.Client.DeleteAsync($"/api/study/in-context/sentences/{sentences[0].Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, // already gone: a double tap is harmless
            (await s.Client.DeleteAsync($"/api/study/in-context/sentences/{sentences[0].Id}")).StatusCode);
        var word = await s.LoadAsync(id);
        Assert.Equal(ContextStatus.Ready, word.ContextStatus);
        Assert.Single(word.ContextSentences);

        Assert.Equal(HttpStatusCode.NoContent,
            (await s.Client.DeleteAsync($"/api/study/in-context/sentences/{sentences[1].Id}")).StatusCode);
        word = await s.LoadAsync(id);
        Assert.Equal(ContextStatus.None, word.ContextStatus);
        Assert.Empty(word.ContextSentences);
        Assert.Equal(0, (await InContextCountsAsync(s)).New);
        Assert.Null((await NextAsync(s)).Card);

        await s.PrepareAsync(); // written again
        Assert.Equal(1, (await InContextCountsAsync(s)).New);
    }

    [Fact]
    public async Task ACard_WhoseSentencesWereThrownAway_WaitsUntilTheyAreRefilled()
    {
        var s = await factory.StartAsync();
        var id = await ReadyWordAsync(s, "hund");
        var card = (await NextAsync(s)).Card!;
        Assert.NotNull((await GradeAsync(s, card, "Good")).Card); // the learning-step repeat

        (await s.Client.PutAsJsonAsync($"/api/words/{id}", new
        {
            term = "en hest",
            translations = new[] { new { languageCode = "en", text = "horse" } },
        })).EnsureSuccessStatusCode();

        Assert.Null((await NextAsync(s)).Card);
        Assert.Equal(0, (await NextAsync(s)).Remaining);

        await s.PrepareAsync();
        var refilled = (await NextAsync(s)).Card!;
        Assert.Equal(id, refilled.Word.Id);
        Assert.Equal("en hest", refilled.Context!.Answer);
        Assert.False(refilled.IsNew); // progress kept
    }

    [Fact]
    public async Task AReadyWordWithoutSentences_IsSentBackForNewOnes_AndTheNextWordIsServed()
    {
        var s = await factory.StartAsync();
        var older = await ReadyWordAsync(s, "kat");
        var newest = await ReadyWordAsync(s, "hund");
        using (var scope = s.App.Services.CreateScope())
        {
            // A state no normal path leaves behind: Ready, but every sentence gone.
            var db = scope.ServiceProvider.GetRequiredService<AnkiLearner.Infrastructure.Data.AppDbContext>();
            db.ContextSentences.RemoveRange(db.ContextSentences.Where(x => x.WordId == newest));
            await db.SaveChangesAsync();
        }

        var card = (await NextAsync(s)).Card;

        Assert.Equal(older, card?.Word.Id);
        Assert.Equal(ContextStatus.None, (await s.LoadAsync(newest)).ContextStatus);
    }
}
