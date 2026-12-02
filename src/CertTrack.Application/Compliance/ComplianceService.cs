using CertTrack.Application.Abstractions;
using CertTrack.Application.Common;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Departments;
using CertTrack.Domain.Employees;
using CertTrack.Domain.Roles;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Application.Compliance;

/// <summary>
/// Compliance as of today or a day up to a year ahead, worked out from the current roles, requirements and
/// certificates: per employee, as a report per department and role, and as a list of gaps.
/// </summary>
public sealed class ComplianceService(IAppDbContext db, ComplianceAssessor assessor, TimeProvider timeProvider)
{
    public const int MaxDaysAhead = 365;

    public static ValidationResult Validate(ComplianceQuery query, DateOnly today) => new ValidationBuilder()
        .AsOf(query.AsOf, today)
        .Build();

    public static ValidationResult Validate(ReportQuery query, DateOnly today) => new ValidationBuilder()
        .AsOf(query.AsOf, today)
        .Id(query.DepartmentId, "departmentId", required: false)
        .Id(query.RoleId, "roleId", required: false)
        .Build();

    public static ValidationResult Validate(GapQuery query, DateOnly today) => new ValidationBuilder()
        .AsOf(query.AsOf, today)
        .Id(query.DepartmentId, "departmentId", required: false)
        .Id(query.RoleId, "roleId", required: false)
        .Id(query.CertificationId, "certificationId", required: false)
        .Defined(query.State, "state")
        .Must(query.State != RequirementState.Valid, "state", "Must be Missing, Expired or ExpiringSoon.")
        .Paging(query)
        .Build();

    public async Task<EmployeeComplianceDto> EmployeeAsync(int employeeId, ComplianceQuery query, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        Validate(query, today).ThrowIfInvalid();

        var employee = await db.Employees.AsNoTracking().FindRequiredAsync(employeeId, Employee.EntityName, cancellationToken);
        var employees = db.Employees.Where(e => e.Id == employeeId);
        var catalogue = await assessor.CatalogueAsync(cancellationToken);
        var records = await assessor.RecordsOfAsync(employees, cancellationToken);
        var compliance = catalogue.Assess(employee.RoleIds, records[employeeId], query.AsOf ?? today);
        var names = await NamesAsync(cancellationToken);

        var requirements = compliance.Requirements
            .Select(r => new RequirementStatusDto(
                r.CertificationId,
                names.Certifications[r.CertificationId].Code,
                names.Certifications[r.CertificationId].Name,
                RoleCodes(catalogue.RolesRequiring(employee.RoleIds, r.CertificationId), names),
                r.State,
                r.RecordId,
                r.ValidUntil,
                r.DaysRemaining))
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .ToList();
        IReadOnlyList<string> Codes(IReadOnlyList<int> ids) => ids.Select(id => names.Certifications[id].Code).Order().ToList();

        return new EmployeeComplianceDto(
            employee.Id,
            employee.EmployeeNumber,
            employee.DisplayName,
            employee.IsActive,
            compliance.AsOf,
            compliance.Status,
            Codes(compliance.Missing),
            Codes(compliance.Expired),
            Codes(compliance.ExpiringSoon),
            requirements);
    }

    /// <summary>Totals of active employees per department and per role, with each role's requirements broken down.</summary>
    public async Task<ComplianceReportDto> ReportAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        Validate(query, today).ThrowIfInvalid();

        var asOf = query.AsOf ?? today;
        var employees = await FilterAsync(query.DepartmentId, query.RoleId, cancellationToken);
        var catalogue = await assessor.CatalogueAsync(cancellationToken);
        var assessed = await AssessAsync(employees, catalogue, asOf, cancellationToken);
        var roleRequirements = catalogue.RoleRequirements
            .Where(r => query.RoleId is not { } roleId || r.Key == roleId)
            .ToDictionary(r => r.Key, r => r.Value);
        var report = ComplianceReportBuilder.Build(assessed.Select(a => a.Assessed).ToList(), roleRequirements);
        var names = await NamesAsync(cancellationToken);

        return new ComplianceReportDto(
            asOf,
            ComplianceTallyDto.From(report.Overall),
            report.Departments
                .Select(d => new DepartmentComplianceDto(d.DepartmentId, names.Departments[d.DepartmentId].Code, names.Departments[d.DepartmentId].Name, ComplianceTallyDto.From(d.Tally)))
                .OrderBy(d => d.Code, StringComparer.Ordinal)
                .ToList(),
            report.Roles
                .Select(r => new RoleComplianceDto(
                    r.RoleId,
                    names.Roles[r.RoleId].Code,
                    names.Roles[r.RoleId].Name,
                    ComplianceTallyDto.From(r.Tally),
                    r.Requirements
                        .Select(q => new RequirementTallyDto(
                            q.CertificationId,
                            names.Certifications[q.CertificationId].Code,
                            names.Certifications[q.CertificationId].Name,
                            q.Valid,
                            q.ExpiringSoon,
                            q.Expired,
                            q.Missing))
                        .OrderBy(q => q.Code, StringComparer.Ordinal)
                        .ToList()))
                .OrderBy(r => r.Code, StringComparer.Ordinal)
                .ToList());
    }

    /// <summary>
    /// Every certification active employees need but are missing, hold only expired, or hold until soon:
    /// missing first, then expired, then expiring soon, each soonest first.
    /// </summary>
    public async Task<PagedResult<ComplianceGapDto>> GapsAsync(GapQuery query, CancellationToken cancellationToken)
    {
        var today = timeProvider.Today();
        Validate(query, today).ThrowIfInvalid();

        var employees = await FilterAsync(query.DepartmentId, query.RoleId, cancellationToken);
        var catalogue = await assessor.CatalogueAsync(cancellationToken);
        var assessed = await AssessAsync(employees, catalogue, query.AsOf ?? today, cancellationToken);
        var names = await NamesAsync(cancellationToken);

        var gaps = assessed
            .SelectMany(a => a.Assessed.Compliance.Requirements
                .Where(r => r.State != RequirementState.Valid)
                .Where(r => query.CertificationId is not { } certificationId || r.CertificationId == certificationId)
                .Where(r => query.State is not { } state || r.State == state)
                .Select(r => new ComplianceGapDto(
                    a.Employee.Id,
                    a.Employee.EmployeeNumber,
                    a.Employee.DisplayName,
                    names.Departments[a.Employee.DepartmentId].Code,
                    r.CertificationId,
                    names.Certifications[r.CertificationId].Code,
                    names.Certifications[r.CertificationId].Name,
                    RoleCodes(catalogue.RolesRequiring(a.Employee.RoleIds, r.CertificationId), names),
                    r.State,
                    r.ValidUntil,
                    r.DaysRemaining)))
            .OrderByDescending(g => g.State)
            .ThenBy(g => g.DaysRemaining)
            .ThenBy(g => g.EmployeeNumber, StringComparer.Ordinal)
            .ThenBy(g => g.CertificationCode, StringComparer.Ordinal)
            .ToList();
        return gaps.ToPagedResult(query);
    }

    private static List<string> RoleCodes(IEnumerable<int> roleIds, Names names) =>
        roleIds.Select(id => names.Roles[id].Code).Order(StringComparer.Ordinal).ToList();

    private async Task<IQueryable<Employee>> FilterAsync(int? departmentId, int? roleId, CancellationToken cancellationToken)
    {
        var employees = db.Employees.AsNoTracking().Where(e => e.IsActive);
        if (departmentId is { } department)
        {
            await db.Departments.AsNoTracking().FindRequiredAsync(department, Department.EntityName, cancellationToken);
            employees = employees.Where(e => e.DepartmentId == department);
        }

        if (roleId is { } role)
        {
            await db.Roles.AsNoTracking().FindRequiredAsync(role, Role.EntityName, cancellationToken);
            employees = employees.Where(e => e.Roles.Any(r => r.RoleId == role));
        }

        return employees;
    }

    private async Task<List<(Employee Employee, AssessedEmployee Assessed)>> AssessAsync(
        IQueryable<Employee> employees,
        RequirementCatalogue catalogue,
        DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var records = await assessor.RecordsOfAsync(employees, cancellationToken);
        return (await employees.OrderBy(e => e.EmployeeNumber).ToListAsync(cancellationToken))
            .Select(e => (e, new AssessedEmployee(e.Id, e.DepartmentId, e.RoleIds, catalogue.Assess(e.RoleIds, records[e.Id], asOf))))
            .ToList();
    }

    private async Task<Names> NamesAsync(CancellationToken cancellationToken) => new(
        await db.Departments.AsNoTracking().ToDictionaryAsync(d => d.Id, d => (d.Code, d.Name), cancellationToken),
        await db.Roles.AsNoTracking().ToDictionaryAsync(r => r.Id, r => (r.Code, r.Name), cancellationToken),
        await db.Certifications.AsNoTracking().ToDictionaryAsync(c => c.Id, c => (c.Code, c.Name), cancellationToken));

    private sealed record Names(
        IReadOnlyDictionary<int, (string Code, string Name)> Departments,
        IReadOnlyDictionary<int, (string Code, string Name)> Roles,
        IReadOnlyDictionary<int, (string Code, string Name)> Certifications);
}

internal static class ComplianceRules
{
    public static ValidationBuilder AsOf(this ValidationBuilder builder, DateOnly? asOf, DateOnly today) =>
        builder.Must(
            asOf is not { } date || (date >= today && date <= today.AddDays(ComplianceService.MaxDaysAhead)),
            "asOf",
            $"Must be between today ({today:yyyy-MM-dd}) and {today.AddDays(ComplianceService.MaxDaysAhead):yyyy-MM-dd}.");
}
