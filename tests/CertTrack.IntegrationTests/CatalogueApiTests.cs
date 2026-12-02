using System.Net;
using CertTrack.Application.Certifications;
using CertTrack.Application.Departments;
using CertTrack.Application.Roles;
using CertTrack.Domain.Compliance;
using CertTrack.IntegrationTests.Infrastructure;

namespace CertTrack.IntegrationTests;

public class CatalogueApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task A_department_can_be_created_found_and_renamed()
    {
        var created = await (await _api.Client.PostJsonAsync("/api/departments", new CreateDepartmentRequest("dept-x1", "Department X1"))).ReadAsync<DepartmentDto>(HttpStatusCode.Created);

        var renamed = await (await _api.Client.PutJsonAsync($"/api/departments/{created.Id}", new RenameDepartmentRequest("Renamed"))).ReadAsync<DepartmentDto>();
        var found = await _api.ListAsync<DepartmentDto>("/api/departments?search=dept-x1");

        Assert.Equal("DEPT-X1", created.Code);
        Assert.Equal("Renamed", renamed.Name);
        Assert.Equal(created.Id, Assert.Single(found.Items).Id);
        Assert.Equal(renamed, await _api.Client.GetOkAsync<DepartmentDto>($"/api/departments/{created.Id}"));
    }

    [Fact]
    public async Task Department_codes_are_unique()
    {
        var department = await _api.CreateDepartmentAsync();

        var problem = await (await _api.Client.PostJsonAsync("/api/departments", new CreateDepartmentRequest(department.Code.ToLowerInvariant(), "Copy"))).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal($"Department code {department.Code} is already in use.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_certification_gets_a_default_renewal_window()
    {
        var yearly = await _api.CreateCertificationAsync(12, null);
        var monthly = await _api.CreateCertificationAsync(1, null);
        var permanent = await _api.CreateCertificationAsync(null, 90);

        Assert.Equal(30, yearly.RenewalWindowDays);
        Assert.Equal(26, monthly.RenewalWindowDays);
        Assert.Equal(0, permanent.RenewalWindowDays);
        Assert.Null(permanent.ValidityMonths);
        Assert.True(yearly.IsActive);
        Assert.Equal(0, yearly.RequiredByRoles);
    }

    [Fact]
    public async Task A_renewal_window_too_long_for_the_validity_is_refused()
    {
        var problem = await (await _api.PostCertificationAsync(2, 60)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("renewal_window_too_long", problem.Code());
    }

    [Fact]
    public async Task Certification_codes_are_unique()
    {
        var certification = await _api.CreateCertificationAsync();

        await (await _api.PostCertificationAsync(code: certification.Code)).ProblemAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Certifications_can_be_filtered_by_expiry_and_activity()
    {
        var permanent = await _api.CreateCertificationAsync(null, null);
        var retired = await _api.CreateCertificationAsync();
        await (await _api.Client.PostAsync($"/api/certifications/{retired.Id}/retire", null)).ReadAsync<CertificationDto>();

        var neverExpiring = await _api.ListAsync<CertificationDto>("/api/certifications?expires=false&pageSize=100");
        var inactive = await _api.ListAsync<CertificationDto>("/api/certifications?isActive=false&pageSize=100");
        var search = await _api.ListAsync<CertificationDto>($"/api/certifications?search={permanent.Code}");

        Assert.Contains(neverExpiring.Items, c => c.Id == permanent.Id);
        Assert.DoesNotContain(neverExpiring.Items, c => c.ValidityMonths is not null);
        Assert.Equal(retired.Id, Assert.Single(inactive.Items, c => c.Id == retired.Id).Id);
        Assert.All(inactive.Items, c => Assert.False(c.IsActive));
        Assert.Equal(permanent.Id, Assert.Single(search.Items).Id);
    }

    [Fact]
    public async Task A_certification_required_by_a_role_cannot_be_retired_until_the_role_drops_it()
    {
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(certification.Id);

        var problem = await (await _api.Client.PostAsync($"/api/certifications/{certification.Id}/retire", null)).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal("certification_still_required", problem.Code());
        Assert.Equal(1, (await _api.GetCertificationAsync(certification.Id)).RequiredByRoles);

        await (await _api.Client.DeleteAsync($"/api/roles/{role.Id}/requirements/{certification.Id}")).ReadAsync<RoleDto>();
        var retired = await (await _api.Client.PostAsync($"/api/certifications/{certification.Id}/retire", null)).ReadAsync<CertificationDto>();
        var reinstated = await (await _api.Client.PostAsync($"/api/certifications/{certification.Id}/reinstate", null)).ReadAsync<CertificationDto>();

        Assert.False(retired.IsActive);
        Assert.True(reinstated.IsActive);
    }

    [Fact]
    public async Task A_retired_certification_cannot_be_required_by_a_role()
    {
        var certification = await _api.CreateCertificationAsync();
        await _api.Client.PostAsync($"/api/certifications/{certification.Id}/retire", null);

        var problem = await (await _api.PostRoleAsync(certification.Id)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("certification_retired", problem.Code());
    }

    [Fact]
    public async Task Updating_a_certification_changes_its_details()
    {
        var certification = await _api.CreateCertificationAsync(12, 30);

        var updated = await (await _api.Client.PutJsonAsync($"/api/certifications/{certification.Id}", new UpdateCertificationRequest("Renamed", 24, null))).ReadAsync<CertificationDto>();

        Assert.Equal("Renamed", updated.Name);
        Assert.Equal(24, updated.ValidityMonths);
        Assert.Equal(30, updated.RenewalWindowDays);
    }

    [Fact]
    public async Task A_role_lists_its_requirements_and_how_many_employees_hold_it()
    {
        var firstAid = await _api.CreateCertificationAsync(36, 60);
        var induction = await _api.CreateCertificationAsync(null, null);
        var role = await _api.CreateRoleAsync(firstAid.Id, induction.Id);
        await _api.NewEmployeeAsync(role.Id);
        await _api.NewEmployeeAsync(role.Id);

        var found = await _api.GetRoleAsync(role.Id);

        Assert.Equal(2, found.EmployeeCount);
        Assert.Equal([firstAid.Id, induction.Id], found.Requirements.Select(r => r.CertificationId).Order());
        Assert.All(found.Requirements, r => Assert.Equal(TestApi.Today, r.RequiredSince));
        Assert.Equal(36, found.Requirements.Single(r => r.CertificationId == firstAid.Id).ValidityMonths);
    }

    [Fact]
    public async Task Roles_can_be_found_by_a_certification_they_require()
    {
        var certification = await _api.CreateCertificationAsync();
        var requiring = await _api.CreateRoleAsync(certification.Id);
        await _api.CreateRoleAsync();

        var roles = await _api.ListAsync<RoleDto>($"/api/roles?certificationId={certification.Id}");

        Assert.Equal(requiring.Id, Assert.Single(roles.Items).Id);
    }

    [Fact]
    public async Task A_role_can_be_renamed_and_deleted_while_nobody_holds_it()
    {
        var role = await _api.CreateRoleAsync();

        var updated = await (await _api.Client.PutJsonAsync($"/api/roles/{role.Id}", new UpdateRoleRequest("Renamed", "What it does"))).ReadAsync<RoleDto>();
        var deleted = await _api.Client.DeleteAsync($"/api/roles/{role.Id}");

        Assert.Equal(("Renamed", "What it does"), (updated.Name, updated.Description));
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await (await _api.Client.GetAsync($"/api/roles/{role.Id}")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_role_someone_holds_cannot_be_deleted()
    {
        var role = await _api.CreateRoleAsync();
        await _api.NewEmployeeAsync(role.Id);

        var problem = await (await _api.Client.DeleteAsync($"/api/roles/{role.Id}")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("role_in_use", problem.Code());
        Assert.Equal($"Role {role.Code} is held by 1 employee(s) and cannot be deleted.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_role_cannot_require_the_same_certification_twice_or_an_unknown_one()
    {
        var certification = await _api.CreateCertificationAsync();
        var role = await _api.CreateRoleAsync(certification.Id);

        var twice = await (await _api.Client.PostJsonAsync($"/api/roles/{role.Id}/requirements", new AddRequirementRequest(certification.Id))).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var unknown = await (await _api.Client.PostJsonAsync($"/api/roles/{role.Id}/requirements", new AddRequirementRequest(999_999))).ProblemAsync(HttpStatusCode.NotFound);
        var notRequired = await (await _api.Client.DeleteAsync($"/api/roles/{role.Id}/requirements/999999")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("already_required", twice.Code());
        Assert.Equal("Certification 999999 was not found.", unknown.GetProperty("detail").GetString());
        Assert.Equal("not_required", notRequired.Code());
    }

    [Fact]
    public async Task Adding_a_requirement_makes_the_roles_employees_non_compliant_at_once()
    {
        var role = await _api.CreateRoleAsync();
        var employee = await _api.NewEmployeeAsync(role.Id);
        Assert.Equal(ComplianceStatus.Compliant, employee.ComplianceStatus);
        var certification = await _api.CreateCertificationAsync();

        await (await _api.Client.PostJsonAsync($"/api/roles/{role.Id}/requirements", new AddRequirementRequest(certification.Id))).ReadAsync<RoleDto>();
        var afterAdding = await _api.GetEmployeeAsync(employee.Id);
        await (await _api.Client.DeleteAsync($"/api/roles/{role.Id}/requirements/{certification.Id}")).ReadAsync<RoleDto>();
        var afterRemoving = await _api.GetEmployeeAsync(employee.Id);

        Assert.Equal(ComplianceStatus.NonCompliant, afterAdding.ComplianceStatus);
        Assert.Equal(ComplianceStatus.Compliant, afterRemoving.ComplianceStatus);
    }

    [Fact]
    public async Task Widening_the_renewal_window_moves_holders_to_expiring_soon()
    {
        var certification = await _api.CreateCertificationAsync(12, 10);
        var role = await _api.CreateRoleAsync(certification.Id);
        var employee = await _api.NewEmployeeAsync(role.Id);
        await _api.RecordValidUntilAsync(employee.Id, certification.Id, TestApi.Today.AddDays(20));
        Assert.Equal(ComplianceStatus.Compliant, (await _api.GetEmployeeAsync(employee.Id)).ComplianceStatus);

        await (await _api.Client.PutJsonAsync($"/api/certifications/{certification.Id}", new UpdateCertificationRequest("Certification", 12, 30))).ReadAsync<CertificationDto>();

        Assert.Equal(ComplianceStatus.ExpiringSoon, (await _api.GetEmployeeAsync(employee.Id)).ComplianceStatus);
    }

    [Fact]
    public async Task Catalogue_requests_are_validated()
    {
        var department = await (await _api.Client.PostJsonAsync("/api/departments", new CreateDepartmentRequest("A B", ""))).ProblemAsync(HttpStatusCode.BadRequest);
        var certification = await (await _api.PostCertificationAsync(0, -1)).ProblemAsync(HttpStatusCode.BadRequest);
        var role = await (await _api.PostRoleAsync(1, 1)).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Can only contain letters, digits and dashes."], department.FieldErrors("code"));
        Assert.Equal(["Required."], department.FieldErrors("name"));
        Assert.Equal(["Must be between 1 and 120."], certification.FieldErrors("validityMonths"));
        Assert.Equal(["Must be between 0 and 365."], certification.FieldErrors("renewalWindowDays"));
        Assert.Equal(["Must not repeat an item."], role.FieldErrors("certificationIds"));
    }
}
