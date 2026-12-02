using System.Net;
using CertTrack.Application.Common;
using CertTrack.Application.Employees;
using CertTrack.Application.Roles;
using CertTrack.Domain.Compliance;
using CertTrack.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.IntegrationTests;

public class EventsAndConcurrencyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private IReadOnlyList<EmployeeNonCompliant> NonCompliantEventsFor(int employeeId) =>
        factory.Events.Received<EmployeeNonCompliant>().Where(e => e.EmployeeId == employeeId).ToList();

    [Fact]
    public async Task Falling_out_of_compliance_is_announced_once_with_what_is_missing()
    {
        var first = await _api.CreateCertificationAsync();
        var second = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(first.Id);
        var employee = await _api.NewEmployeeAsync();

        await _api.Client.PostJsonAsync($"/api/employees/{employee.Id}/roles", new AssignRoleRequest(role.Id));
        await _api.Client.PostJsonAsync($"/api/roles/{role.Id}/requirements", new AddRequirementRequest(second.Id));

        var raised = Assert.Single(NonCompliantEventsFor(employee.Id));
        Assert.Equal([first.Id], raised.MissingCertificationIds);
        Assert.Empty(raised.ExpiredCertificationIds);
        Assert.Equal(employee.DepartmentId, raised.DepartmentId);
        Assert.Equal(ApiFactory.StartTime, raised.OccurredAt);
    }

    [Fact]
    public async Task Recovering_and_falling_out_again_is_announced_again()
    {
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(certification.Id);
        var employee = await _api.NewEmployeeAsync(role.Id);
        var record = await _api.RecordAsync(employee.Id, certification.Id, TestApi.Today);

        await _api.RevokeAsync(record.Id);

        Assert.Equal(2, NonCompliantEventsFor(employee.Id).Count);
    }

    [Fact]
    public async Task No_event_is_raised_for_a_refused_request()
    {
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(certification.Id);
        var employee = await _api.NewEmployeeAsync();
        var before = factory.Events.Received<EmployeeNonCompliant>().Count;

        await (await _api.PostEmployeeAsync(employee.DepartmentId, role.Id, role.Id)).ProblemAsync(HttpStatusCode.BadRequest);
        var duplicate = new CreateEmployeeRequest(employee.EmployeeNumber, "Copy", "copy@example.com", employee.DepartmentId, [role.Id]);
        await (await _api.Client.PostJsonAsync("/api/employees", duplicate)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal(before, factory.Events.Received<EmployeeNonCompliant>().Count);
    }

    [Fact]
    public async Task Changing_only_an_employees_roles_still_moves_their_version_on()
    {
        var role = await _api.CreateRoleAsync();
        var employee = await _api.NewEmployeeAsync();
        var before = await VersionAsync(employee.Id);

        await (await _api.Client.PostJsonAsync($"/api/employees/{employee.Id}/roles", new AssignRoleRequest(role.Id))).ReadAsync<EmployeeDto>();

        Assert.Equal(ComplianceStatus.Compliant, (await _api.GetEmployeeAsync(employee.Id)).ComplianceStatus);
        Assert.Equal(before + 1, await VersionAsync(employee.Id));
    }

    [Fact]
    public async Task Saving_a_stale_copy_of_an_employee_is_refused()
    {
        var role = await _api.CreateRoleAsync();
        var employee = await _api.NewEmployeeAsync();

        var exception = await Record.ExceptionAsync(() => factory.WithDbContextAsync(async db =>
        {
            var stale = await db.Employees.SingleAsync(e => e.Id == employee.Id);
            await (await _api.Client.PostJsonAsync($"/api/employees/{employee.Id}/roles", new AssignRoleRequest(role.Id))).ReadAsync<EmployeeDto>();
            stale.UpdateDetails("Changed meanwhile", stale.Email, stale.DepartmentId);
            return await db.SaveChangesAsync();
        }));

        Assert.IsType<ConcurrencyConflictException>(exception);
    }

    [Fact]
    public async Task Concurrent_role_changes_never_lose_an_assignment()
    {
        var roles = new List<RoleDto>();
        for (var i = 0; i < 4; i++)
        {
            roles.Add(await _api.CreateRoleAsync());
        }

        var employee = await _api.NewEmployeeAsync();

        var responses = await Task.WhenAll(roles.Select(role =>
            _api.As("hr2").Client.PostJsonAsync($"/api/employees/{employee.Id}/roles", new AssignRoleRequest(role.Id))));

        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        var assigned = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        Assert.InRange(assigned, 1, roles.Count);
        Assert.Equal(assigned, (await _api.GetEmployeeAsync(employee.Id)).Roles.Count);
    }

    [Fact]
    public async Task Concurrent_certificates_for_one_employee_are_all_kept()
    {
        var certifications = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            certifications.Add((await _api.CreateCertificationAsync()).Id);
        }

        var employee = await _api.NewEmployeeAsync();

        var responses = await Task.WhenAll(certifications.Select(id => _api.PostRecordAsync(employee.Id, id, TestApi.Today)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var records = await _api.ListAsync<CertTrack.Application.Records.RecordDto>($"/api/records?employeeId={employee.Id}");
        Assert.Equal(4, records.TotalCount);
    }

    private Task<int> VersionAsync(int employeeId) =>
        factory.WithDbContextAsync(db => db.Employees.AsNoTracking().Where(e => e.Id == employeeId).Select(e => e.Version).SingleAsync());
}
