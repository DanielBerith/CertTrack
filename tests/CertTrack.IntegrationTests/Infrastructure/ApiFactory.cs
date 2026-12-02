using CertTrack.Application.Abstractions;
using CertTrack.Domain.Compliance;
using CertTrack.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace CertTrack.IntegrationTests.Infrastructure;

/// <summary>Runs the API against its own SQLite file, migrated on start-up, with a controllable clock.</summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Monday 16 March 2026, 09:00 UTC.</summary>
    public static readonly DateTimeOffset StartTime = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"certtrack-tests-{Guid.NewGuid():N}.db");

    public FakeTimeProvider Time { get; } = new(StartTime);

    public RecordingEventHandler Events { get; } = new();

    protected virtual bool SeedSampleData => false;

    protected virtual bool ComplianceJobEnabled => false;

    public TestApi Api(string actor = "hr1") => new(this, actor);

    public HttpClient ClientFor(string actor)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Actor", actor);
        return client;
    }

    public async Task<T> WithDbContextAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }

        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CertTrack", $"Data Source={_databasePath}");
        builder.UseSetting("Database:SeedSampleData", SeedSampleData ? "true" : "false");
        builder.UseSetting("ComplianceJob:Enabled", ComplianceJobEnabled ? "true" : "false");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<IDomainEventHandler<CertificationExpiring>>(Events);
            services.AddSingleton<IDomainEventHandler<CertificationExpired>>(Events);
            services.AddSingleton<IDomainEventHandler<EmployeeNonCompliant>>(Events);
        });
    }
}

public sealed class SeededApiFactory : ApiFactory
{
    protected override bool SeedSampleData => true;
}

public sealed class ScheduledJobApiFactory : ApiFactory
{
    protected override bool ComplianceJobEnabled => true;
}
