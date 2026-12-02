using CertTrack.Domain.Compliance;
using static CertTrack.UnitTests.TestData;

namespace CertTrack.UnitTests.Domain;

public class ComplianceReportBuilderTests
{
    private const int Operator = 10;
    private const int Warden = 11;

    private static readonly Dictionary<int, IReadOnlyList<int>> RoleRequirements = new()
    {
        [Operator] = [1, 2],
        [Warden] = [2, 3],
    };

    private static AssessedEmployee Employee(int id, int department, int[] roles, params RequirementResult[] requirements) =>
        new(id, department, roles, new EmployeeCompliance(Today, ComplianceCalculator.Overall(requirements), requirements));

    private static RequirementResult Result(int certificationId, RequirementState state) => new(certificationId, state, null, null, null);

    private static readonly AssessedEmployee[] Employees =
    [
        Employee(1, Warehouse, [Operator], Result(1, RequirementState.Valid), Result(2, RequirementState.Valid)),
        Employee(2, Warehouse, [Operator, Warden], Result(1, RequirementState.Valid), Result(2, RequirementState.Expired), Result(3, RequirementState.Valid)),
        Employee(3, Laboratory, [Operator], Result(1, RequirementState.ExpiringSoon), Result(2, RequirementState.Valid)),
        Employee(4, Laboratory, [Warden], Result(2, RequirementState.Valid), Result(3, RequirementState.Missing)),
    ];

    [Fact]
    public void The_overall_tally_counts_each_employee_once()
    {
        var report = ComplianceReportBuilder.Build(Employees, RoleRequirements);

        Assert.Equal(new ComplianceTally(4, 1, 1, 2), report.Overall);
        Assert.Equal(50.0m, report.Overall.CompliancePercent);
    }

    [Fact]
    public void Departments_are_tallied_separately()
    {
        var report = ComplianceReportBuilder.Build(Employees, RoleRequirements);

        Assert.Equal(
            [new DepartmentCompliance(Warehouse, new ComplianceTally(2, 1, 0, 1)), new DepartmentCompliance(Laboratory, new ComplianceTally(2, 0, 1, 1))],
            report.Departments);
    }

    [Fact]
    public void An_employee_counts_in_each_of_their_roles_with_their_overall_status()
    {
        var report = ComplianceReportBuilder.Build(Employees, RoleRequirements);

        Assert.Equal(new ComplianceTally(3, 1, 1, 1), report.Roles[0].Tally);
        Assert.Equal(new ComplianceTally(2, 0, 0, 2), report.Roles[1].Tally);
    }

    [Fact]
    public void Each_role_requirement_is_broken_down_by_state()
    {
        var report = ComplianceReportBuilder.Build(Employees, RoleRequirements);

        Assert.Equal([new RequirementTally(1, 2, 1, 0, 0), new RequirementTally(2, 2, 0, 1, 0)], report.Roles[0].Requirements);
        Assert.Equal([new RequirementTally(2, 1, 0, 1, 0), new RequirementTally(3, 1, 0, 0, 1)], report.Roles[1].Requirements);
    }

    [Fact]
    public void A_role_nobody_holds_is_listed_with_zero_employees()
    {
        var roles = new Dictionary<int, IReadOnlyList<int>>(RoleRequirements) { [12] = [4] };

        var role = ComplianceReportBuilder.Build(Employees, roles).Roles.Single(r => r.RoleId == 12);

        Assert.Equal(ComplianceTally.Empty, role.Tally);
        Assert.Null(role.Tally.CompliancePercent);
        Assert.Equal([new RequirementTally(4, 0, 0, 0, 0)], role.Requirements);
    }

    [Fact]
    public void An_empty_report_has_no_percentage()
    {
        var report = ComplianceReportBuilder.Build([], RoleRequirements);

        Assert.Equal(ComplianceTally.Empty, report.Overall);
        Assert.Empty(report.Departments);
        Assert.Null(report.Overall.CompliancePercent);
    }

    [Theory]
    [InlineData(1, 0, 2, 33.3)]
    [InlineData(2, 0, 1, 66.7)]
    [InlineData(0, 1, 0, 100.0)]
    [InlineData(0, 0, 7, 0.0)]
    public void The_percentage_counts_expiring_soon_as_compliant_today(int compliant, int expiringSoon, int nonCompliant, double expected)
    {
        var tally = ComplianceTally.Of(
            Enumerable.Repeat(ComplianceStatus.Compliant, compliant)
                .Concat(Enumerable.Repeat(ComplianceStatus.ExpiringSoon, expiringSoon))
                .Concat(Enumerable.Repeat(ComplianceStatus.NonCompliant, nonCompliant)));

        Assert.Equal((decimal)expected, tally.CompliancePercent);
        Assert.Equal(compliant + expiringSoon + nonCompliant, tally.Employees);
    }
}
