using CertTrack.Application.Abstractions;
using CertTrack.Application.Common;
using CertTrack.Domain.Certifications;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Application.Compliance;

public sealed record ComplianceRunDto(
    int Id,
    DateOnly RunDate,
    RunTrigger Trigger,
    string RunBy,
    DateTimeOffset RanAt,
    int RecordsExpired,
    int ExpiryWarnings,
    int EmployeesAssessed,
    int EmployeesCompliant,
    int EmployeesExpiringSoon,
    int EmployeesNonCompliant,
    int NewlyNonCompliant)
{
    public static ComplianceRunDto From(ComplianceRun run) => new(
        run.Id,
        run.RunDate,
        run.Trigger,
        run.RunBy,
        run.RanAt,
        run.RecordsExpired,
        run.ExpiryWarnings,
        run.EmployeesAssessed,
        run.EmployeesCompliant,
        run.EmployeesExpiringSoon,
        run.EmployeesNonCompliant,
        run.NewlyNonCompliant);
}

public sealed record ComplianceRunQuery(
    DateOnly? From = null,
    DateOnly? To = null,
    RunTrigger? Trigger = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>
/// The daily compliance run over active employees: it marks certificates past their last valid day as
/// expired, warns once about certificates entering their renewal window, and reassesses every employee.
/// Each event is raised once, however often the run is repeated.
/// </summary>
public sealed class ComplianceRunService(IAppDbContext db, ComplianceAssessor assessor, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public static ValidationResult Validate(ComplianceRunQuery query) => new ValidationBuilder()
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Defined(query.Trigger, "trigger")
        .Paging(query)
        .Build();

    public Task<ComplianceRunDto> RunAsync(CancellationToken cancellationToken) =>
        RunAsync(RunTrigger.Manual, currentUser.Name, cancellationToken);

    /// <summary>Runs unless a scheduled run has already happened today. Used by the daily job.</summary>
    public async Task<ComplianceRunDto?> RunDueAsync(string runBy, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        var alreadyRun = await db.ComplianceRuns.AnyAsync(r => r.RunDate == today && r.Trigger == RunTrigger.Scheduled, cancellationToken);
        return alreadyRun ? null : await RunAsync(RunTrigger.Scheduled, runBy, cancellationToken);
    }

    public async Task<PagedResult<ComplianceRunDto>> ListAsync(ComplianceRunQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var runs = db.ComplianceRuns.AsNoTracking();
        if (query.From is { } from)
        {
            runs = runs.Where(r => r.RunDate >= from);
        }

        if (query.To is { } to)
        {
            runs = runs.Where(r => r.RunDate <= to);
        }

        if (query.Trigger is { } trigger)
        {
            runs = runs.Where(r => r.Trigger == trigger);
        }

        return await runs.OrderByDescending(r => r.Id).ToPagedResultAsync(query, ComplianceRunDto.From, cancellationToken);
    }

    public async Task<ComplianceRunDto> GetAsync(int id, CancellationToken cancellationToken) =>
        ComplianceRunDto.From(await db.ComplianceRuns.AsNoTracking().FindRequiredAsync(id, ComplianceRun.EntityName, cancellationToken));

    private async Task<ComplianceRunDto> RunAsync(RunTrigger trigger, string runBy, CancellationToken cancellationToken)
    {
        var (today, now) = (timeProvider.Today(), timeProvider.GetUtcNow());
        var employees = db.Employees.Where(e => e.IsActive);
        var employeeIds = employees.Select(e => e.Id);
        var horizon = today.AddDays(Certification.MaxRenewalWindowDays);
        var windows = await db.Certifications.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.RenewalWindowDays, cancellationToken);
        var dueRecords = await db.Records
            .Where(r => r.Status == RecordStatus.Active && r.ValidUntil != null && r.ValidUntil <= horizon && employeeIds.Contains(r.EmployeeId))
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);

        var (expired, warned) = (0, 0);
        foreach (var record in dueRecords)
        {
            if (record.IsPastValidity(today))
            {
                record.Expire(today, now);
                expired++;
            }
            else if (record.WarnIfExpiring(today, windows[record.CertificationId], now))
            {
                warned++;
            }
        }

        var catalogue = await assessor.CatalogueAsync(cancellationToken);
        var records = await assessor.RecordsOfAsync(employees, cancellationToken);
        var outcome = assessor.Refresh(await employees.OrderBy(e => e.Id).ToListAsync(cancellationToken), catalogue, records);

        var summary = new ComplianceRunSummary(expired, warned, ComplianceTally.Of(outcome.Statuses), outcome.NewlyNonCompliant);
        var run = new ComplianceRun(today, trigger, runBy, summary, now);
        db.ComplianceRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        return ComplianceRunDto.From(run);
    }
}
