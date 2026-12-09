using System.Net.Http.Headers;
using System.Net.Http.Json;
using AnkiLearner.Api.Contracts;

namespace AnkiLearner.Tests.Integration;

public static class TestClientExtensions
{
    /// <summary>Registers a fresh user and returns a client sending its bearer token.</summary>
    public static async Task<HttpClient> CreateAuthenticatedClientAsync(this ApiFactory factory)
    {
        var client = factory.CreateClient();
        var email = $"user-{Guid.NewGuid():N}@test.local";
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { email, password = "password123" });
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    /// <summary>Learns <paramref name="code"/> from now on: adds the course, or updates it if the
    /// user has it, and sends its header on every later request (as the SPA does).</summary>
    public static async Task UseCourseAsync(
        this HttpClient client, string code, string[] known, int dailyNewLimit = 20)
    {
        var courses = await (await client.GetAsync("/api/courses")).ReadAsAsync<List<CourseDto>>();
        var response = courses.Any(c => c.LanguageCode == code)
            ? await client.PutAsJsonAsync($"/api/courses/{code}", new { knownLanguages = known, dailyNewLimit })
            : await client.PostAsJsonAsync("/api/courses", new { languageCode = code, knownLanguages = known, dailyNewLimit });
        response.EnsureSuccessStatusCode();
        client.UseCourseHeader(code);
    }

    /// <summary>Sends <paramref name="code"/> as the course header from now on; null stops sending it.</summary>
    public static void UseCourseHeader(this HttpClient client, string? code)
    {
        client.DefaultRequestHeaders.Remove(Api.Services.CourseService.HeaderName);
        if (code is not null) client.DefaultRequestHeaders.Add(Api.Services.CourseService.HeaderName, code);
    }

    public static async Task<T> ReadAsAsync<T>(this HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
