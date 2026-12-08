using System.Net;
using System.Net.Http.Json;
using AnkiLearner.Api.Contracts;
using AnkiLearner.Api.Services;
using AnkiLearner.Core.Abstractions;
using AnkiLearner.Core.Entities;
using AnkiLearner.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AnkiLearner.Tests.Integration;

/// <summary>A signed-in user on a host with a fake AI provider, for the In context tests.</summary>
public sealed record InContextSession(HttpClient Client, WebApplicationFactory<Program> App, FakeLookupProvider Provider);

/// <summary>Shared steps of the In context tests (spec §3.9).</summary>
public static class InContextKit
{
    /// <summary>A user learning Danish (English + Ukrainian known). Without a <paramref name="gate"/>,
    /// preparation is not paced, so every call can run.</summary>
    public static async Task<InContextSession> StartAsync(
        this ApiFactory factory, bool available = true, int dailyNewLimit = 20, ContextPrepareGate? gate = null)
    {
        var provider = new FakeLookupProvider(available);
        var app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IWordLookupProvider>(provider));
                services.Replace(ServiceDescriptor.Singleton(gate ?? new ContextPrepareGate(TimeSpan.Zero, TimeSpan.Zero)));
            }));
        var client = app.CreateClient();
        var email = $"user-{Guid.NewGuid():N}@test.local";
        var auth = await (await client.PostAsJsonAsync("/api/auth/register", new { email, password = "password123" }))
            .ReadAsAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.AccessToken);
        (await client.PutAsJsonAsync("/api/settings",
            new { learningLanguage = "da", knownLanguages = new[] { "en", "uk" }, dailyNewLimit }))
            .EnsureSuccessStatusCode();
        return new InContextSession(client, app, provider);
    }

    public static async Task<Guid> CreateWordAsync(this InContextSession s, string term, string english = "meaning")
    {
        var word = await (await s.Client.PostAsJsonAsync("/api/words", new
        {
            term,
            translations = new[] { new { languageCode = "en", text = english } },
        })).ReadAsAsync<WordDto>();
        return word.Id;
    }

    public static Task<HttpResponseMessage> GradeAsync(
        this InContextSession s, Guid wordId, string exercise, string grade, Guid? sentenceId = null) =>
        s.Client.PostAsJsonAsync("/api/study/grade", new { wordId, exercise, grade, sentenceId });

    /// <summary>A new Produce card graded Easy gets FSRS stability ≈ 8.3 days: stable enough.</summary>
    public static async Task<Guid> CreateStableWordAsync(this InContextSession s, string term, string english = "meaning")
    {
        var id = await s.CreateWordAsync(term, english);
        (await s.GradeAsync(id, "KnownToTarget", "Easy")).EnsureSuccessStatusCode();
        return id;
    }

    public static async Task PrepareAsync(this InContextSession s) =>
        Assert.Equal(HttpStatusCode.NoContent, (await s.Client.PostAsync("/api/study/in-context/prepare", null)).StatusCode);

    public static async Task<Word> LoadAsync(this InContextSession s, Guid id)
    {
        using var scope = s.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Words.AsNoTracking().Include(w => w.ContextSentences).SingleAsync(w => w.Id == id);
    }
}
