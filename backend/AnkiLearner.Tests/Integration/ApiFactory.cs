using AnkiLearner.Core.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace AnkiLearner.Tests.Integration;

/// <summary>
/// Boots the API against a throwaway Postgres container. EF migrations run on app startup.
/// Requires Docker to be running.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:16").Build();

    public async Task InitializeAsync() => await _db.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", _db.GetConnectionString());
        // Tests fire many auth requests from one "IP"; don't trip the limiter.
        builder.UseSetting("RateLimiting:AuthPerMinute", "1000");
        // No AI by default, whatever key the machine has in user secrets: results must not depend
        // on it (In context only appears with an AI), and no test may call the real API. Tests
        // that need a provider replace this one through WithWebHostBuilder.
        builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IWordLookupProvider>(new FakeLookupProvider(available: false))));
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }
}
