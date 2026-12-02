using CertTrack.Application.Compliance;
using CertTrack.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CertTrack.Infrastructure.Jobs;

public sealed class ComplianceJobOptions
{
    public const string SectionName = "ComplianceJob";

    public bool Enabled { get; set; } = true;

    /// <summary>How often the job checks whether today's run has happened.</summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>
/// Runs the compliance run once a day: it checks on start-up and then at a fixed interval, and skips the
/// day when a scheduled run has already happened.
/// </summary>
public sealed partial class DailyComplianceJob(
    IServiceScopeFactory scopeFactory,
    IOptions<ComplianceJobOptions> options,
    TimeProvider timeProvider,
    ILogger<DailyComplianceJob> logger) : BackgroundService
{
    /// <summary>Runs today's run if it is due and returns it, or null when it had already happened or failed.</summary>
    public async Task<ComplianceRunDto?> RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var run = await scope.ServiceProvider.GetRequiredService<ComplianceRunService>().RunDueAsync(SystemUser.ActorName, cancellationToken);
            if (run is not null)
            {
                LogRun(run.RunDate, run.RecordsExpired, run.ExpiryWarnings, run.EmployeesNonCompliant);
            }

            return run;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(exception);
            return null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            LogDisabled();
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);
            try
            {
                await Task.Delay(options.Value.CheckInterval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Daily compliance job is disabled")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Compliance run for {RunDate}: {Expired} certificates expired, {Warnings} expiry warnings, {NonCompliant} employees non-compliant")]
    private partial void LogRun(DateOnly runDate, int expired, int warnings, int nonCompliant);

    [LoggerMessage(Level = LogLevel.Error, Message = "Daily compliance job failed")]
    private partial void LogFailed(Exception exception);
}
