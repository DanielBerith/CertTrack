using CertTrack.Application.Abstractions;
using CertTrack.Infrastructure.Events;
using CertTrack.Infrastructure.Jobs;
using CertTrack.Infrastructure.Persistence;
using CertTrack.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CertTrack.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "CertTrack";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<ComplianceJobOptions>(configuration.GetSection(ComplianceJobOptions.SectionName));
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddScoped<ICurrentUser, SystemUser>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataSeeder>();
        services.AddSingleton<DailyComplianceJob>();
        services.AddHostedService(provider => provider.GetRequiredService<DailyComplianceJob>());
        return services;
    }
}
