using System.Net;
using CertTrack.Application.Employees;
using CertTrack.Domain.Compliance;
using CertTrack.IntegrationTests.Infrastructure;

namespace CertTrack.IntegrationTests;

public class EmployeeApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task A_new_employee_is_assessed_straight_away()
    {
        var department = await _api.CreateDepartmentAsync();
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(certification.Id);

        var response = await _api.PostEmployeeAsync(department.Id, role.Id);
        var employee = await response.ReadAsync<EmployeeDto>(HttpStatusCode.Created);

        Assert.Equal($"/api/employees/{employee.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(department.Code, employee.DepartmentCode);
        Assert.Equal(role.Code, Assert.Single(employee.Roles).Code);
        Assert.Equal(TestApi.Today, employee.Roles[0].AssignedOn);
        Assert.Equal(ComplianceStatus.NonCompliant, employee.ComplianceStatus);
        Assert.Equal(TestApi.Today, employee.ComplianceChangedOn);
        Assert.True(employee.IsActive);
    }

    [Fact]
    public async Task An_employee_without_roles_is_compliant()
    {
        var employee = await _api.NewEmployeeAsync();

        Assert.Equal(ComplianceStatus.Compliant, employee.ComplianceStatus);
        Assert.Empty(employee.Roles);
    }

    [Fact]
    public async Task Employee_numbers_and_email_addresses_are_unique()
    {
        var existing = await _api.NewEmployeeAsync();

        var sameNumber = await (await _api.Client.PostJsonAsync("/api/employees", new CreateEmployeeRequest(existing.EmployeeNumber, "Employee", "other@example.com", existing.DepartmentId, null))).ProblemAsync(HttpStatusCode.Conflict);
        var sameEmail = await (await _api.Client.PostJsonAsync("/api/employees", new CreateEmployeeRequest(TestApi.UniqueCode("E"), "Employee", existing.Email.ToUpperInvariant(), existing.DepartmentId, null))).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal($"Employee number {existing.EmployeeNumber} is already in use.", sameNumber.GetProperty("detail").GetString());
        Assert.Equal($"Email address {existing.Email} is already in use.", sameEmail.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Unknown_departments_and_roles_are_reported()
    {
        var department = await _api.CreateDepartmentAsync();

        var noDepartment = await (await _api.PostEmployeeAsync(999_999)).ProblemAsync(HttpStatusCode.NotFound);
        var noRole = await (await _api.PostEmployeeAsync(department.Id, 999_999)).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal("Department 999999 was not found.", noDepartment.GetProperty("detail").GetString());
        Assert.Equal("Role 999999 was not found.", noRole.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Details_can_be_updated_keeping_the_email_unique()
    {
        var employee = await _api.NewEmployeeAsync();
        var other = await _api.NewEmployeeAsync();
        var department = await _api.CreateDepartmentAsync();

        var updated = await (await _api.Client.PutJsonAsync($"/api/employees/{employee.Id}", new UpdateEmployeeRequest("Renamed", employee.Email, department.Id))).ReadAsync<EmployeeDto>();
        var clash = await _api.Client.PutJsonAsync($"/api/employees/{employee.Id}", new UpdateEmployeeRequest("Renamed", other.Email, department.Id));

        Assert.Equal(("Renamed", department.Id), (updated.DisplayName, updated.DepartmentId));
        await clash.ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Assigning_and_removing_roles_changes_compliance()
    {
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(certification.Id);
        var employee = await _api.NewEmployeeAsync();

        var assigned = await (await _api.Client.PostJsonAsync($"/api/employees/{employee.Id}/roles", new AssignRoleRequest(role.Id))).ReadAsync<EmployeeDto>();
        var removed = await (await _api.Client.DeleteAsync($"/api/employees/{employee.Id}/roles/{role.Id}")).ReadAsync<EmployeeDto>();

        Assert.Equal(ComplianceStatus.NonCompliant, assigned.ComplianceStatus);
        Assert.Equal(ComplianceStatus.Compliant, removed.ComplianceStatus);
        Assert.Empty(removed.Roles);
    }

    [Fact]
    public async Task A_role_is_assigned_once_and_removed_only_if_held()
    {
        var role = await _api.CreateRoleAsync();
        var employee = await _api.NewEmployeeAsync(role.Id);

        var twice = await (await _api.Client.PostJsonAsync($"/api/employees/{employee.Id}/roles", new AssignRoleRequest(role.Id))).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var notHeld = await (await _api.Client.DeleteAsync($"/api/employees/{employee.Id}/roles/999999")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("role_already_assigned", twice.Code());
        Assert.Equal("role_not_assigned", notHeld.Code());
    }

    [Fact]
    public async Task A_deactivated_employee_is_not_tracked_until_activated_again()
    {
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(certification.Id);
        var employee = await _api.NewEmployeeAsync(role.Id);

        var inactive = await (await _api.Client.PostAsync($"/api/employees/{employee.Id}/deactivate", null)).ReadAsync<EmployeeDto>();
        var recordRefused = await (await _api.PostRecordAsync(employee.Id, certification.Id, TestApi.Today)).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var active = await (await _api.Client.PostAsync($"/api/employees/{employee.Id}/activate", null)).ReadAsync<EmployeeDto>();

        Assert.False(inactive.IsActive);
        Assert.Null(inactive.ComplianceStatus);
        Assert.Equal("employee_inactive", recordRefused.Code());
        Assert.True(active.IsActive);
        Assert.Equal(ComplianceStatus.NonCompliant, active.ComplianceStatus);
    }

    [Fact]
    public async Task Deactivating_twice_is_refused()
    {
        var employee = await _api.NewEmployeeAsync();
        await _api.Client.PostAsync($"/api/employees/{employee.Id}/deactivate", null);

        var problem = await (await _api.Client.PostAsync($"/api/employees/{employee.Id}/deactivate", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("employee_already_inactive", problem.Code());
    }

    [Fact]
    public async Task Employees_can_be_filtered_by_department_role_status_and_activity()
    {
        var department = await _api.CreateDepartmentAsync();
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(certification.Id);
        var nonCompliant = await _api.CreateEmployeeAsync(department.Id, role.Id);
        var compliant = await _api.CreateEmployeeAsync(department.Id);
        var inactive = await _api.CreateEmployeeAsync(department.Id);
        await _api.Client.PostAsync($"/api/employees/{inactive.Id}/deactivate", null);

        var inDepartment = await _api.ListAsync<EmployeeDto>($"/api/employees?departmentId={department.Id}");
        var withRole = await _api.ListAsync<EmployeeDto>($"/api/employees?roleId={role.Id}");
        var failing = await _api.ListAsync<EmployeeDto>($"/api/employees?departmentId={department.Id}&complianceStatus=NonCompliant");
        var active = await _api.ListAsync<EmployeeDto>($"/api/employees?departmentId={department.Id}&isActive=true");
        var search = await _api.ListAsync<EmployeeDto>($"/api/employees?search={compliant.Email}");

        Assert.Equal(3, inDepartment.TotalCount);
        Assert.Equal(nonCompliant.Id, Assert.Single(withRole.Items).Id);
        Assert.Equal(nonCompliant.Id, Assert.Single(failing.Items).Id);
        Assert.Equal(new[] { compliant.Id, nonCompliant.Id }.Order(), active.Items.Select(e => e.Id).Order());
        Assert.Equal(compliant.Id, Assert.Single(search.Items).Id);
    }

    [Fact]
    public async Task Employee_lists_are_paged_in_number_order()
    {
        var department = await _api.CreateDepartmentAsync();
        for (var i = 0; i < 3; i++)
        {
            await _api.CreateEmployeeAsync(department.Id);
        }

        var first = await _api.ListAsync<EmployeeDto>($"/api/employees?departmentId={department.Id}&pageSize=2");
        var second = await _api.ListAsync<EmployeeDto>($"/api/employees?departmentId={department.Id}&pageSize=2&page=2");

        Assert.Equal((3, 2, true), (first.TotalCount, first.TotalPages, first.HasNextPage));
        Assert.Single(second.Items);
        var numbers = first.Items.Concat(second.Items).Select(e => e.EmployeeNumber).ToList();
        Assert.Equal(numbers.Order(StringComparer.Ordinal), numbers);
    }

    [Fact]
    public async Task Employee_requests_are_validated()
    {
        var create = await (await _api.Client.PostJsonAsync("/api/employees", new CreateEmployeeRequest("", "Employee", "employee@", null, [1, 1]))).ProblemAsync(HttpStatusCode.BadRequest);
        var query = await (await _api.Client.GetAsync("/api/employees?pageSize=0")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Required."], create.FieldErrors("employeeNumber"));
        Assert.Equal(["Must be a valid email address."], create.FieldErrors("email"));
        Assert.Equal(["Required."], create.FieldErrors("departmentId"));
        Assert.Equal(["Must not repeat an item."], create.FieldErrors("roleIds"));
        Assert.NotEmpty(query.FieldErrors("pageSize"));
    }
}
