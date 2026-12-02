using System.Globalization;
using CertTrack.Application.Audit;
using CertTrack.Application.Common;
using CertTrack.Application.Employees;
using CertTrack.Application.Roles;
using CertTrack.Domain.Auditing;
using CertTrack.IntegrationTests.Infrastructure;

namespace CertTrack.IntegrationTests;

public class AuditApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private Task<PagedResult<AuditEntryDto>> AuditAsync(string query) =>
        _api.Client.GetOkAsync<PagedResult<AuditEntryDto>>($"/api/audit?{query}&pageSize=100");

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task Compliance_changes_of_an_employee_are_audited()
    {
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(certification.Id);
        var employee = await _api.NewEmployeeAsync();
        await _api.Client.PostJsonAsync($"/api/employees/{employee.Id}/roles", new AssignRoleRequest(role.Id));
        await _api.RecordAsync(employee.Id, certification.Id, TestApi.Today);

        var summaries = (await AuditAsync($"entityType=Employee&entityId={Id(employee.Id)}")).Items.Select(e => e.Summary).ToList();

        Assert.Equal(
            ["Compliance changed from NonCompliant to Compliant", "Compliance changed from Compliant to NonCompliant", "Employee created"],
            summaries);
    }

    [Fact]
    public async Task Assigning_and_removing_a_role_is_audited_even_when_compliance_stays_the_same()
    {
        var role = await _api.CreateRoleAsync();
        var employee = await _api.NewEmployeeAsync();

        await _api.As("hr2").Client.PostJsonAsync($"/api/employees/{employee.Id}/roles", new AssignRoleRequest(role.Id));
        await _api.As("hr3").Client.DeleteAsync($"/api/employees/{employee.Id}/roles/{role.Id}");

        var entries = (await AuditAsync("entityType=EmployeeRole")).Items
            .Where(e => e.Changes.GetProperty("RoleId").GetInt32() == role.Id)
            .ToList();
        Assert.Equal([(AuditAction.Deleted, "hr3"), (AuditAction.Created, "hr2")], entries.Select(e => (e.Action, e.Actor)));
        Assert.Equal(employee.Id, entries[1].Changes.GetProperty("EmployeeId").GetInt32());
    }

    [Fact]
    public async Task Role_requirements_are_audited()
    {
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync();

        await _api.Client.PostJsonAsync($"/api/roles/{role.Id}/requirements", new AddRequirementRequest(certification.Id));

        var entry = Assert.Single((await AuditAsync("entityType=RoleRequirement&action=Created")).Items,
            e => e.Changes.GetProperty("RoleId").GetInt32() == role.Id);
        var changes = entry.Changes;
        Assert.Equal(certification.Id, changes.GetProperty("CertificationId").GetInt32());
        Assert.Equal("2026-03-16", changes.GetProperty("RequiredSince").GetString());
    }

    [Fact]
    public async Task Renewals_and_revocations_are_audited_with_their_actor()
    {
        var certification = await _api.CreateCertificationAsync();
        var employee = await _api.NewEmployeeAsync();
        var old = await _api.RecordAsync(employee.Id, certification.Id, new DateOnly(2025, 6, 1));
        var renewal = await _api.As("hr2").RecordAsync(employee.Id, certification.Id, TestApi.Today);
        await _api.As("hr3").RevokeAsync(renewal.Id);

        var oldEntries = (await AuditAsync($"entityType=CertificationRecord&entityId={Id(old.Id)}")).Items;
        var renewalEntries = (await AuditAsync($"entityType=CertificationRecord&entityId={Id(renewal.Id)}")).Items;

        Assert.Equal(
            [("Status changed from Superseded to Active", "hr3"), ("Status changed from Active to Superseded", "hr2"), ("CertificationRecord created", "hr1")],
            oldEntries.Select(e => (e.Summary, e.Actor)));
        Assert.Equal(("Status changed from Active to Revoked", "hr3"), (renewalEntries[0].Summary, renewalEntries[0].Actor));
    }

    [Fact]
    public async Task Runs_and_the_records_they_expire_are_audited_as_the_caller()
    {
        var certification = await _api.CreateCertificationAsync();
        var employee = await _api.NewEmployeeAsync();
        await _api.RecordValidUntilAsync(employee.Id, certification.Id, TestApi.Today.AddDays(3));

        var run = await _api.As("officer1").RunAsync();

        var entry = Assert.Single((await AuditAsync($"entityType=ComplianceRun&entityId={Id(run.Id)}")).Items);
        Assert.Equal((AuditAction.Created, "officer1"), (entry.Action, entry.Actor));
        var warned = (await AuditAsync("entityType=CertificationRecord&action=Updated&actor=officer1")).Items;
        Assert.Contains(warned, e => e.Summary == "Changed ExpiryWarningRaised");
    }

    [Fact]
    public async Task Retiring_a_certification_and_deactivating_an_employee_have_clear_summaries()
    {
        var certification = await _api.CreateCertificationAsync();
        var employee = await _api.NewEmployeeAsync();

        await _api.Client.PostAsync($"/api/certifications/{certification.Id}/retire", null);
        await _api.Client.PostAsync($"/api/employees/{employee.Id}/deactivate", null);

        Assert.Equal("Certification deactivated", (await AuditAsync($"entityType=Certification&entityId={Id(certification.Id)}&action=Updated")).Items[0].Summary);
        Assert.Equal("Employee deactivated", (await AuditAsync($"entityType=Employee&entityId={Id(employee.Id)}&action=Updated")).Items[0].Summary);
    }

    [Fact]
    public async Task A_missing_actor_header_is_recorded_as_anonymous()
    {
        using var client = factory.CreateClient();

        var response = await client.PostJsonAsync("/api/departments", new CertTrack.Application.Departments.CreateDepartmentRequest(TestApi.UniqueCode("D"), "Department"));
        var department = await response.ReadAsync<CertTrack.Application.Departments.DepartmentDto>(System.Net.HttpStatusCode.Created);

        var entry = Assert.Single((await AuditAsync($"entityType=Department&entityId={Id(department.Id)}")).Items);
        Assert.Equal("anonymous", entry.Actor);
    }
}
