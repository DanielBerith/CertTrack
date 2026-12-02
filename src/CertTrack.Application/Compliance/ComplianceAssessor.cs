using CertTrack.Application.Abstractions;
using CertTrack.Application.Common;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Employees;
using CertTrack.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Application.Compliance;

/// <summary>The statuses found by assessing a group of employees, and how many of them just became non-compliant.</summary>
public sealed record AssessmentOutcome(IReadOnlyList<ComplianceStatus> Statuses, int NewlyNonCompliant);

/// <summary>
/// Loads what compliance needs from the database and keeps each employee's stored compliance status up to
/// date. The decisions themselves are made by <see cref="RequirementCatalogue"/> and <see cref="ComplianceCalculator"/>.
/// </summary>
public sealed class ComplianceAssessor(IAppDbContext db, TimeProvider timeProvider)
{
    public async Task<RequirementCatalogue> CatalogueAsync(CancellationToken cancellationToken) =>
        RequirementCatalogue.From(
            await db.Roles.AsNoTracking().ToListAsync(cancellationToken),
            await db.Certifications.AsNoTracking().ToListAsync(cancellationToken));

    /// <summary>The saved certificates of the given employees, by employee id.</summary>
    public async Task<ILookup<int, RecordSnapshot>> RecordsOfAsync(IQueryable<Employee> employees, CancellationToken cancellationToken)
    {
        var employeeIds = employees.Select(e => e.Id);
        var records = await db.Records.AsNoTracking()
            .Where(r => employeeIds.Contains(r.EmployeeId))
            .ToListAsync(cancellationToken);
        return records.ToLookup(r => r.EmployeeId, r => r.Snapshot);
    }

    /// <summary>
    /// Brings an active employee's stored status up to date as of today. <paramref name="records"/> are all the
    /// employee's certificates, including changes not saved yet. The caller saves.
    /// </summary>
    public async Task RefreshAsync(Employee employee, IEnumerable<CertificationRecord> records, CancellationToken cancellationToken)
    {
        if (!employee.IsActive)
        {
            return;
        }

        var catalogue = await CatalogueAsync(cancellationToken);
        var compliance = catalogue.Assess(employee.RoleIds, records.Select(r => r.Snapshot), timeProvider.Today());
        employee.RecordCompliance(compliance, timeProvider.GetUtcNow());
    }

    /// <summary>Brings an active employee's stored status up to date from their saved certificates. The caller saves.</summary>
    public async Task RefreshAsync(Employee employee, CancellationToken cancellationToken)
    {
        var records = await db.Records.AsNoTracking().Where(r => r.EmployeeId == employee.Id).ToListAsync(cancellationToken);
        await RefreshAsync(employee, records, cancellationToken);
    }

    /// <summary>Reassesses the tracked employees as of today and records any change in their status. The caller saves.</summary>
    public AssessmentOutcome Refresh(IEnumerable<Employee> employees, RequirementCatalogue catalogue, ILookup<int, RecordSnapshot> records)
    {
        var (today, now) = (timeProvider.Today(), timeProvider.GetUtcNow());
        var statuses = new List<ComplianceStatus>();
        var newlyNonCompliant = 0;
        foreach (var employee in employees.Where(e => e.IsActive))
        {
            var compliance = catalogue.Assess(employee.RoleIds, records[employee.Id], today);
            statuses.Add(compliance.Status);
            if (employee.RecordCompliance(compliance, now))
            {
                newlyNonCompliant++;
            }
        }

        return new AssessmentOutcome(statuses, newlyNonCompliant);
    }

    /// <summary>Reassesses and saves the active employees who hold one of the roles, after the roles' requirements changed.</summary>
    public async Task<AssessmentOutcome> ReassessRolesAsync(IReadOnlyCollection<int> roleIds, CancellationToken cancellationToken)
    {
        if (roleIds.Count == 0)
        {
            return new AssessmentOutcome([], 0);
        }

        var employees = db.Employees.Where(e => e.IsActive && e.Roles.Any(r => roleIds.Contains(r.RoleId)));
        var catalogue = await CatalogueAsync(cancellationToken);
        var records = await RecordsOfAsync(employees, cancellationToken);
        var outcome = Refresh(await employees.OrderBy(e => e.Id).ToListAsync(cancellationToken), catalogue, records);
        await db.SaveChangesAsync(cancellationToken);
        return outcome;
    }

    /// <summary>Reassesses and saves the active employees whose roles require the certification.</summary>
    public async Task<AssessmentOutcome> ReassessHoldersOfAsync(int certificationId, CancellationToken cancellationToken)
    {
        var roleIds = await db.Roles
            .Where(r => r.Requirements.Any(q => q.CertificationId == certificationId))
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);
        return await ReassessRolesAsync(roleIds, cancellationToken);
    }
}
