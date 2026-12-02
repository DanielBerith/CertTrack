namespace CertTrack.Domain.Compliance;

/// <summary>How many employees are in each compliance status.</summary>
public sealed record ComplianceTally(int Employees, int Compliant, int ExpiringSoon, int NonCompliant)
{
    public static readonly ComplianceTally Empty = new(0, 0, 0, 0);

    /// <summary>Employees who hold everything they need today (compliant or expiring soon), as a percentage with one decimal; null when there is nobody.</summary>
    public decimal? CompliancePercent => Employees == 0
        ? null
        : decimal.Round((Compliant + ExpiringSoon) * 100m / Employees, 1, MidpointRounding.AwayFromZero);

    public ComplianceTally Add(ComplianceStatus status) => status switch
    {
        ComplianceStatus.Compliant => this with { Employees = Employees + 1, Compliant = Compliant + 1 },
        ComplianceStatus.ExpiringSoon => this with { Employees = Employees + 1, ExpiringSoon = ExpiringSoon + 1 },
        _ => this with { Employees = Employees + 1, NonCompliant = NonCompliant + 1 },
    };

    public static ComplianceTally Of(IEnumerable<ComplianceStatus> statuses) => statuses.Aggregate(Empty, (tally, status) => tally.Add(status));
}

/// <summary>For one certification a role requires: how many of the role's employees are in each state.</summary>
public sealed record RequirementTally(int CertificationId, int Valid, int ExpiringSoon, int Expired, int Missing);

public sealed record RoleCompliance(int RoleId, ComplianceTally Tally, IReadOnlyList<RequirementTally> Requirements);

public sealed record DepartmentCompliance(int DepartmentId, ComplianceTally Tally);

public sealed record ComplianceReport(ComplianceTally Overall, IReadOnlyList<DepartmentCompliance> Departments, IReadOnlyList<RoleCompliance> Roles);

/// <summary>One assessed employee as the report sees them.</summary>
public sealed record AssessedEmployee(int EmployeeId, int DepartmentId, IReadOnlyList<int> RoleIds, EmployeeCompliance Compliance);

/// <summary>
/// Adds up assessed employees per department and per role. An employee counts once in each of their roles,
/// with the status of all their requirements; the requirement tallies of a role only look at that role's
/// certifications.
/// </summary>
public static class ComplianceReportBuilder
{
    public static ComplianceReport Build(IReadOnlyCollection<AssessedEmployee> employees, IReadOnlyDictionary<int, IReadOnlyList<int>> roleRequirements)
    {
        var departments = employees
            .GroupBy(e => e.DepartmentId)
            .OrderBy(g => g.Key)
            .Select(g => new DepartmentCompliance(g.Key, ComplianceTally.Of(g.Select(e => e.Compliance.Status))))
            .ToList();

        var roles = roleRequirements
            .OrderBy(r => r.Key)
            .Select(role =>
            {
                var members = employees.Where(e => e.RoleIds.Contains(role.Key)).ToList();
                var requirements = role.Value
                    .Order()
                    .Select(certificationId => Tally(certificationId, members))
                    .ToList();
                return new RoleCompliance(role.Key, ComplianceTally.Of(members.Select(m => m.Compliance.Status)), requirements);
            })
            .ToList();

        return new ComplianceReport(ComplianceTally.Of(employees.Select(e => e.Compliance.Status)), departments, roles);
    }

    private static RequirementTally Tally(int certificationId, IReadOnlyCollection<AssessedEmployee> members)
    {
        var states = members
            .Select(m => m.Compliance.Requirements.FirstOrDefault(r => r.CertificationId == certificationId)?.State ?? RequirementState.Missing)
            .ToList();
        return new RequirementTally(
            certificationId,
            states.Count(s => s == RequirementState.Valid),
            states.Count(s => s == RequirementState.ExpiringSoon),
            states.Count(s => s == RequirementState.Expired),
            states.Count(s => s == RequirementState.Missing));
    }
}
