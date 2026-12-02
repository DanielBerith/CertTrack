using System.Net;
using CertTrack.Application.Common;
using CertTrack.Application.Compliance;
using CertTrack.Domain.Compliance;
using CertTrack.IntegrationTests.Infrastructure;

namespace CertTrack.IntegrationTests;

public class ComplianceApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    /// <summary>
    /// A department with two roles: operators need induction (never expires) and forklift (12 months, 30-day
    /// window); wardens need fire warden (12 months). Employee A holds everything, B's forklift certificate
    /// ends in 20 days, C has never been on the forklift course and D's fire warden certificate has expired.
    /// </summary>
    private async Task<Scenario> ScenarioAsync()
    {
        var department = await _api.CreateDepartmentAsync();
        var induction = await _api.CreateCertificationAsync(null, null);
        var forklift = await _api.CreateCertificationAsync(12, 30);
        var fireWarden = await _api.CreateCertificationAsync(12, 30);
        var operatorRole = await _api.CreateRoleAsync(induction.Id, forklift.Id);
        var wardenRole = await _api.CreateRoleAsync(fireWarden.Id);

        var a = await _api.CreateEmployeeAsync(department.Id, operatorRole.Id);
        await _api.RecordAsync(a.Id, induction.Id, new DateOnly(2020, 1, 1));
        await _api.RecordAsync(a.Id, forklift.Id, new DateOnly(2026, 1, 10));

        var b = await _api.CreateEmployeeAsync(department.Id, operatorRole.Id);
        await _api.RecordAsync(b.Id, induction.Id, new DateOnly(2021, 1, 1));
        await _api.RecordValidUntilAsync(b.Id, forklift.Id, TestApi.Today.AddDays(20));

        var c = await _api.CreateEmployeeAsync(department.Id, operatorRole.Id, wardenRole.Id);
        await _api.RecordAsync(c.Id, induction.Id, new DateOnly(2022, 1, 1));
        await _api.RecordAsync(c.Id, fireWarden.Id, new DateOnly(2026, 2, 1));

        var d = await _api.CreateEmployeeAsync(department.Id, wardenRole.Id);
        await _api.RecordAsync(d.Id, fireWarden.Id, new DateOnly(2025, 1, 1));

        return new Scenario(department.Id, operatorRole.Id, wardenRole.Id, induction.Id, forklift.Id, fireWarden.Id, a.Id, b.Id, c.Id, d.Id);
    }

    [Fact]
    public async Task An_employee_holding_everything_is_compliant_with_each_requirement_shown()
    {
        var scenario = await ScenarioAsync();

        var compliance = await _api.ComplianceAsync(scenario.A);

        Assert.Equal(ComplianceStatus.Compliant, compliance.Status);
        Assert.Equal(TestApi.Today, compliance.AsOf);
        Assert.Empty(compliance.Missing);
        Assert.Equal(2, compliance.Requirements.Count);
        var forklift = compliance.Requirements.Single(r => r.CertificationId == scenario.Forklift);
        Assert.Equal(RequirementState.Valid, forklift.State);
        Assert.Equal(new DateOnly(2027, 1, 9), forklift.ValidUntil);
        Assert.Equal(299, forklift.DaysRemaining);
        Assert.NotNull(forklift.RecordId);
        Assert.Single(forklift.RequiredByRoles);
    }

    [Fact]
    public async Task Compliance_names_what_is_expiring_missing_or_expired()
    {
        var scenario = await ScenarioAsync();

        var b = await _api.ComplianceAsync(scenario.B);
        var c = await _api.ComplianceAsync(scenario.C);
        var d = await _api.ComplianceAsync(scenario.D);

        Assert.Equal(ComplianceStatus.ExpiringSoon, b.Status);
        Assert.Single(b.ExpiringSoon);
        Assert.Equal(20, b.Requirements.Single(r => r.CertificationId == scenario.Forklift).DaysRemaining);

        Assert.Equal(ComplianceStatus.NonCompliant, c.Status);
        Assert.Single(c.Missing);
        Assert.Equal(3, c.Requirements.Count);
        Assert.Null(c.Requirements.Single(r => r.State == RequirementState.Missing).RecordId);

        Assert.Equal(ComplianceStatus.NonCompliant, d.Status);
        Assert.Single(d.Expired);
        Assert.Equal(new DateOnly(2025, 12, 31), d.Requirements[0].ValidUntil);
    }

    [Fact]
    public async Task Looking_ahead_shows_compliance_on_a_later_day()
    {
        var scenario = await ScenarioAsync();

        var inTenDays = await _api.ComplianceAsync(scenario.B, TestApi.Today.AddDays(10));
        var inThirtyDays = await _api.ComplianceAsync(scenario.B, TestApi.Today.AddDays(30));

        Assert.Equal(ComplianceStatus.ExpiringSoon, inTenDays.Status);
        Assert.Equal(ComplianceStatus.NonCompliant, inThirtyDays.Status);
        Assert.Equal(TestApi.Today.AddDays(30), inThirtyDays.AsOf);
        Assert.Equal(-10, inThirtyDays.Requirements.Single(r => r.State == RequirementState.Expired).DaysRemaining);
    }

    [Fact]
    public async Task The_report_tallies_a_department_and_each_role()
    {
        var scenario = await ScenarioAsync();

        var report = await _api.Client.GetOkAsync<ComplianceReportDto>($"/api/compliance/report?departmentId={scenario.Department}");

        Assert.Equal(new ComplianceTallyDto(4, 1, 1, 2, 50.0m), report.Totals);
        Assert.Equal(report.Totals, Assert.Single(report.Departments).Totals);
        var operators = report.Roles.Single(r => r.RoleId == scenario.OperatorRole);
        Assert.Equal(new ComplianceTallyDto(3, 1, 1, 1, 66.7m), operators.Totals);
        Assert.Equal((1, 1, 0, 1), Tally(operators.Requirements.Single(q => q.CertificationId == scenario.Forklift)));
        Assert.Equal((3, 0, 0, 0), Tally(operators.Requirements.Single(q => q.CertificationId == scenario.Induction)));
        var wardens = report.Roles.Single(r => r.RoleId == scenario.WardenRole);
        Assert.Equal(new ComplianceTallyDto(2, 0, 0, 2, 0.0m), wardens.Totals);
        Assert.Equal((1, 0, 1, 0), Tally(Assert.Single(wardens.Requirements)));
    }

    [Fact]
    public async Task The_report_can_be_narrowed_to_one_role_and_looked_at_ahead()
    {
        var scenario = await ScenarioAsync();

        var report = await _api.Client.GetOkAsync<ComplianceReportDto>($"/api/compliance/report?departmentId={scenario.Department}&roleId={scenario.OperatorRole}&asOf=2026-04-30");

        Assert.Equal(new DateOnly(2026, 4, 30), report.AsOf);
        Assert.Equal(scenario.OperatorRole, Assert.Single(report.Roles).RoleId);
        Assert.Equal(new ComplianceTallyDto(3, 1, 0, 2, 33.3m), report.Totals);
    }

    [Fact]
    public async Task Inactive_employees_are_left_out_of_the_report()
    {
        var scenario = await ScenarioAsync();
        await _api.Client.PostAsync($"/api/employees/{scenario.D}/deactivate", null);

        var report = await _api.Client.GetOkAsync<ComplianceReportDto>($"/api/compliance/report?departmentId={scenario.Department}");

        Assert.Equal(new ComplianceTallyDto(3, 1, 1, 1, 66.7m), report.Totals);
    }

    [Fact]
    public async Task Gaps_list_missing_then_expired_then_expiring_soon()
    {
        var scenario = await ScenarioAsync();

        var gaps = await _api.ListAsync<ComplianceGapDto>($"/api/compliance/gaps?departmentId={scenario.Department}");

        Assert.Equal(
            [(scenario.C, scenario.Forklift, RequirementState.Missing), (scenario.D, scenario.FireWarden, RequirementState.Expired), (scenario.B, scenario.Forklift, RequirementState.ExpiringSoon)],
            gaps.Items.Select(g => (g.EmployeeId, g.CertificationId, g.State)));
        Assert.Equal(20, gaps.Items[2].DaysRemaining);
        Assert.Single(gaps.Items[0].RequiredByRoles);
    }

    [Fact]
    public async Task Gaps_can_be_filtered_by_state_certification_and_role()
    {
        var scenario = await ScenarioAsync();
        var gaps = $"/api/compliance/gaps?departmentId={scenario.Department}";

        var expired = await _api.ListAsync<ComplianceGapDto>($"{gaps}&state=Expired");
        var forklift = await _api.ListAsync<ComplianceGapDto>($"{gaps}&certificationId={scenario.Forklift}");
        var wardens = await _api.ListAsync<ComplianceGapDto>($"{gaps}&roleId={scenario.WardenRole}");
        var paged = await _api.ListAsync<ComplianceGapDto>($"{gaps}&pageSize=1&page=3");

        Assert.Equal(scenario.D, Assert.Single(expired.Items).EmployeeId);
        Assert.Equal([scenario.C, scenario.B], forklift.Items.Select(g => g.EmployeeId));
        Assert.Equal([scenario.C, scenario.D], wardens.Items.Select(g => g.EmployeeId));
        Assert.Equal((3, scenario.B), (paged.TotalCount, Assert.Single(paged.Items).EmployeeId));
    }

    [Fact]
    public async Task Compliance_queries_are_validated()
    {
        var employee = await _api.NewEmployeeAsync();

        var past = await (await _api.Client.GetAsync($"/api/employees/{employee.Id}/compliance?asOf=2026-03-15")).ProblemAsync(HttpStatusCode.BadRequest);
        var tooFar = await (await _api.Client.GetAsync("/api/compliance/report?asOf=2027-03-17")).ProblemAsync(HttpStatusCode.BadRequest);
        var valid = await (await _api.Client.GetAsync("/api/compliance/gaps?state=Valid")).ProblemAsync(HttpStatusCode.BadRequest);
        var unknownDepartment = await (await _api.Client.GetAsync("/api/compliance/report?departmentId=999999")).ProblemAsync(HttpStatusCode.NotFound);
        var unknownEmployee = await (await _api.Client.GetAsync("/api/employees/999999/compliance")).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal(["Must be between today (2026-03-16) and 2027-03-16."], past.FieldErrors("asOf"));
        Assert.NotEmpty(tooFar.FieldErrors("asOf"));
        Assert.Equal(["Must be Missing, Expired or ExpiringSoon."], valid.FieldErrors("state"));
        Assert.Equal("Department 999999 was not found.", unknownDepartment.GetProperty("detail").GetString());
        Assert.Equal("Employee 999999 was not found.", unknownEmployee.GetProperty("detail").GetString());
    }

    private static (int Valid, int ExpiringSoon, int Expired, int Missing) Tally(RequirementTallyDto tally) =>
        (tally.Valid, tally.ExpiringSoon, tally.Expired, tally.Missing);

    private sealed record Scenario(int Department, int OperatorRole, int WardenRole, int Induction, int Forklift, int FireWarden, int A, int B, int C, int D);
}
