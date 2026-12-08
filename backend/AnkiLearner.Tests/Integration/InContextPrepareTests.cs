using System.Net;
using System.Net.Http.Json;
using AnkiLearner.Api.Services;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;
using AnkiLearner.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AnkiLearner.Tests.Integration;

/// <summary>In context sentence preparation (spec §3.9): <c>POST /api/study/in-context/prepare</c>
/// and what invalidates sentences.</summary>
public class InContextPrepareTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Prepare_RequiresAuthentication()
    {
        var s = await factory.StartAsync();
        s.Client.DefaultRequestHeaders.Authorization = null;
        var response = await s.Client.PostAsync("/api/study/in-context/prepare", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Prepare_WithoutAnAiKey_DoesNothing()
    {
        var s = await factory.StartAsync(available: false);
        var id = await s.CreateStableWordAsync("hund");

        await s.PrepareAsync();

        Assert.Empty(s.Provider.ContextCalls);
        Assert.Equal(ContextStatus.None, (await s.LoadAsync(id)).ContextStatus);
    }

    [Fact]
    public async Task Prepare_WritesSentences_OnlyForWordsStableInProduce()
    {
        var s = await factory.StartAsync();
        var stable = await s.CreateStableWordAsync("en hund", "dog");
        var learning = await s.CreateWordAsync("kat");
        (await s.GradeAsync(learning, "KnownToTarget", "Good")).EnsureSuccessStatusCode(); // a learning step
        var recognisedOnly = await s.CreateWordAsync("bil");
        (await s.GradeAsync(recognisedOnly, "TargetToKnown", "Easy")).EnsureSuccessStatusCode(); // Produce counts
        await s.CreateWordAsync("hus");

        await s.PrepareAsync();

        var call = Assert.Single(s.Provider.ContextCalls);
        var input = Assert.Single(call);
        Assert.Equal("en hund", input.Term);
        Assert.Equal("dog", input.Meanings);

        var word = await s.LoadAsync(stable);
        Assert.Equal(ContextStatus.Ready, word.ContextStatus);
        Assert.Equal(0, word.ContextAttempts);
        Assert.Equal(2, word.ContextSentences.Count);
        var sentence = word.ContextSentences.Single(c => c.Sentence == "Vi taler om en hund i dag.");
        Assert.Equal("en hund", sentence.Answer);
        Assert.Equal("Vi taler om ".Length, sentence.GapStart);
        Assert.Equal("We talk about en hund today.", sentence.Translation);
        Assert.Contains("hund", word.ContextForms); // the term without its article
        Assert.Contains("en hunds", word.ContextForms); // the model's list

        Assert.Equal(ContextStatus.None, (await s.LoadAsync(learning)).ContextStatus);
        Assert.Equal(ContextStatus.None, (await s.LoadAsync(recognisedOnly)).ContextStatus);

        // Nothing left to do: no second call.
        await s.PrepareAsync();
        Assert.Single(s.Provider.ContextCalls);
    }

    [Fact]
    public async Task Prepare_BatchesNewestFirst_WithinTheDailyAllowance()
    {
        var s = await factory.StartAsync(dailyNewLimit: 2);
        await s.CreateStableWordAsync("en");
        await s.CreateStableWordAsync("to");
        await s.CreateStableWordAsync("tre");

        await s.PrepareAsync();
        await s.PrepareAsync();

        // Two new In context cards a day: two words get sentences, newest first, in one call.
        var call = Assert.Single(s.Provider.ContextCalls);
        Assert.Equal(["tre", "to"], call.Select(w => w.Term));
    }

    [Fact]
    public async Task Prepare_MarksAWordTheModelRejects_Unsuitable()
    {
        var s = await factory.StartAsync();
        var id = await s.CreateStableWordAsync("Er der noget galt?");
        s.Provider.OnGenerateContext = words => [.. words.Select(w => new RawContextWord(w.Key, false, [], []))];

        await s.PrepareAsync();
        await s.PrepareAsync();

        Assert.Single(s.Provider.ContextCalls);
        var word = await s.LoadAsync(id);
        Assert.Equal(ContextStatus.Unsuitable, word.ContextStatus);
        Assert.Empty(word.ContextSentences);
    }

    [Fact]
    public async Task Prepare_GivesUpOnAWord_AfterThreeFailures_AndRetriesFailedWordsAlone()
    {
        var s = await factory.StartAsync();
        var a = await s.CreateStableWordAsync("en");
        var b = await s.CreateStableWordAsync("to");
        s.Provider.ContextFailure = FakeLookupProvider.UnusableAnswer;

        for (var i = 0; i < 5; i++) await s.PrepareAsync();

        // Call 1: both words together. Then one failed word per call: b twice (newest first),
        // then a twice. After three attempts each, nothing is tried again.
        Assert.Equal([2, 1, 1, 1, 1], s.Provider.ContextCalls.Select(c => c.Count));
        Assert.Equal(ContextStatus.Unsuitable, (await s.LoadAsync(a)).ContextStatus);
        Assert.Equal(ContextStatus.Unsuitable, (await s.LoadAsync(b)).ContextStatus);
        Assert.Equal(3, (await s.LoadAsync(b)).ContextAttempts);

        await s.PrepareAsync();
        Assert.Equal(5, s.Provider.ContextCalls.Count);
    }

    [Fact]
    public async Task Prepare_AnOutage_CostsTheWordsNoAttempt()
    {
        var s = await factory.StartAsync();
        var id = await s.CreateStableWordAsync("hund");
        s.Provider.ContextFailure = () => new TimeoutException("The AI provider did not answer.");

        for (var i = 0; i < 4; i++) await s.PrepareAsync();

        Assert.Equal(4, s.Provider.ContextCalls.Count);
        var word = await s.LoadAsync(id);
        Assert.Equal(ContextStatus.None, word.ContextStatus);
        Assert.Equal(0, word.ContextAttempts);

        s.Provider.ContextFailure = null;
        await s.PrepareAsync();
        Assert.Equal(ContextStatus.Ready, (await s.LoadAsync(id)).ContextStatus);
    }

    [Fact]
    public async Task Prepare_IsPaced_AndPausesAfterAFailure()
    {
        var s = await factory.StartAsync(dailyNewLimit: 1, gate: new ContextPrepareGate(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)));
        await s.CreateStableWordAsync("en");
        s.Provider.ContextFailure = FakeLookupProvider.UnusableAnswer;

        await s.PrepareAsync(); // fails: the word gets an attempt and the user's calls pause
        await s.PrepareAsync();
        Assert.Single(s.Provider.ContextCalls);

        // Another user is not affected.
        var other = await factory.StartAsync(gate: new ContextPrepareGate(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)));
        await other.CreateStableWordAsync("to");
        await other.PrepareAsync(); // succeeds: the next call must wait for the spacing
        await other.CreateStableWordAsync("tre");
        await other.PrepareAsync();
        Assert.Single(other.Provider.ContextCalls);
    }

    [Fact]
    public async Task Prepare_AWordTheModelLeavesOut_OrWithoutAUsableSentence_GetsAnAttempt()
    {
        var s = await factory.StartAsync();
        var omitted = await s.CreateStableWordAsync("en");
        var unusable = await s.CreateStableWordAsync("to");
        s.Provider.OnGenerateContext = words =>
        [
            .. words.Where(w => w.Term == "to").Select(w => new RawContextWord(w.Key, true, [],
                [new RawContextSentence("Ingen huller her.", "to", [], "x", "No gaps here.")])),
        ];

        await s.PrepareAsync();

        foreach (var id in new[] { omitted, unusable })
        {
            var word = await s.LoadAsync(id);
            Assert.Equal(ContextStatus.None, word.ContextStatus);
            Assert.Equal(1, word.ContextAttempts);
        }
    }

    [Fact]
    public async Task EditingTheWord_ThrowsSentencesAway_ButAddingTheArticleDoesNot()
    {
        var s = await factory.StartAsync();
        var id = await s.CreateStableWordAsync("hund", "dog");
        await s.PrepareAsync();
        Assert.Equal(ContextStatus.Ready, (await s.LoadAsync(id)).ContextStatus);

        async Task Save(string term, string? gender = null) =>
            (await s.Client.PutAsJsonAsync($"/api/words/{id}", new
            {
                term,
                gender,
                translations = new[] { new { languageCode = "en", text = "a dog" } },
            })).EnsureSuccessStatusCode();

        await Save("en hund"); // citation form + a new translation: sentences stay
        var kept = await s.LoadAsync(id);
        Assert.Equal(ContextStatus.Ready, kept.ContextStatus);
        Assert.Equal(2, kept.ContextSentences.Count);

        await Save("en hund", gender: "en"); // the gender changes the forms: sentences go
        var reset = await s.LoadAsync(id);
        Assert.Equal(ContextStatus.None, reset.ContextStatus);
        Assert.Empty(reset.ContextSentences);
        Assert.Empty(reset.ContextForms);

        await s.PrepareAsync();
        Assert.Equal(ContextStatus.Ready, (await s.LoadAsync(id)).ContextStatus);

        await Save("en kat", gender: "en"); // another word
        Assert.Equal(ContextStatus.None, (await s.LoadAsync(id)).ContextStatus);
    }

    [Fact]
    public async Task Prepare_RefillsAnInvalidatedWordWithACard_BeforeNewWords()
    {
        var s = await factory.StartAsync(dailyNewLimit: 1);
        var id = await s.CreateStableWordAsync("hund");
        await s.PrepareAsync();
        (await s.GradeAsync(id, "InContext", "Good")).EnsureSuccessStatusCode(); // now it has a card
        await s.CreateStableWordAsync("kat");
        (await s.Client.PutAsJsonAsync($"/api/words/{id}", new
        {
            term = "en hest",
            translations = new[] { new { languageCode = "en", text = "horse" } },
        })).EnsureSuccessStatusCode();

        await s.PrepareAsync();

        // Today's single new card is used up, so "kat" waits; the card's word is refilled.
        Assert.Equal(["en hest"], s.Provider.ContextCalls[^1].Select(w => w.Term));
        Assert.Equal(ContextStatus.Ready, (await s.LoadAsync(id)).ContextStatus);
    }

    [Fact]
    public async Task Relearn_DoesNotOpenInContext()
    {
        var s = await factory.StartAsync();
        var id = await s.CreateStableWordAsync("hund");

        (await s.Client.PostAsync($"/api/words/{id}/relearn", null)).EnsureSuccessStatusCode();

        using var scope = s.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var exercises = await db.SrsStates.Where(x => x.WordId == id).Select(x => x.Exercise).ToListAsync();
        Assert.DoesNotContain(ExerciseType.InContext, exercises);
        Assert.Contains(ExerciseType.TargetToKnown, exercises);
    }

    [Fact]
    public async Task AWordGivenUpOn_LosesItsInContextCard_WithAResetInTheLog()
    {
        var s = await factory.StartAsync();
        var id = await s.CreateStableWordAsync("hund");
        await s.PrepareAsync();
        (await s.GradeAsync(id, "InContext", "Good")).EnsureSuccessStatusCode();
        (await s.Client.PutAsJsonAsync($"/api/words/{id}", new
        {
            term = "Hvor er hunden?", // edited into a sentence: the model rejects it
            translations = new[] { new { languageCode = "en", text = "Where is the dog?" } },
        })).EnsureSuccessStatusCode();
        s.Provider.OnGenerateContext = words => [.. words.Select(w => new RawContextWord(w.Key, false, [], []))];

        await s.PrepareAsync();

        Assert.Equal(ContextStatus.Unsuitable, (await s.LoadAsync(id)).ContextStatus);
        using var scope = s.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.SrsStates.AnyAsync(x => x.WordId == id && x.Exercise == ExerciseType.InContext));
        Assert.Equal([ReviewKind.Review, ReviewKind.Reset], await db.ReviewLog
            .Where(r => r.WordId == id && r.Exercise == ExerciseType.InContext)
            .OrderBy(r => r.Id).Select(r => r.Kind).ToListAsync());
    }
}
