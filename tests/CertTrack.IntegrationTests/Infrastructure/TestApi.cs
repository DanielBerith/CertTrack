using System.Net;
using CertTrack.Application.Certifications;
using CertTrack.Application.Common;
using CertTrack.Application.Compliance;
using CertTrack.Application.Departments;
using CertTrack.Application.Employees;
using CertTrack.Application.Records;
using CertTrack.Application.Roles;

namespace CertTrack.IntegrationTests.Infrastructure;

/// <summary>Shortcuts for setting up the catalogue, employees and certificates through the HTTP API.</summary>
public sealed class TestApi(ApiFactory factory, string actor)
{
    public static readonly DateOnly Today = new(2026, 3, 16);

    public HttpClient Client { get; } = factory.ClientFor(actor);

    public TestApi As(string otherActor) => new(factory, otherActor);

    public static string UniqueCode(string prefix) => $"{prefix}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    public async Task<DepartmentDto> CreateDepartmentAsync() =>
        await (await Client.PostJsonAsync("/api/departments", new CreateDepartmentRequest(UniqueCode("D"), "Department"))).ReadAsync<DepartmentDto>(HttpStatusCode.Created);

    public Task<HttpResponseMessage> PostCertificationAsync(int? validityMonths = 12, int? renewalWindowDays = 30, string? code = null) =>
        Client.PostJsonAsync("/api/certifications", new CreateCertificationRequest(code ?? UniqueCode("C"), "Certification", validityMonths, renewalWindowDays));

    public async Task<CertificationDto> CreateCertificationAsync(int? validityMonths = 12, int? renewalWindowDays = 30) =>
        await (await PostCertificationAsync(validityMonths, renewalWindowDays)).ReadAsync<CertificationDto>(HttpStatusCode.Created);

    public Task<CertificationDto> GetCertificationAsync(int id) => Client.GetOkAsync<CertificationDto>($"/api/certifications/{id}");

    public Task<HttpResponseMessage> PostRoleAsync(params int[] certificationIds) =>
        Client.PostJsonAsync("/api/roles", new CreateRoleRequest(UniqueCode("R"), "Role", null, certificationIds));

    public async Task<RoleDto> CreateRoleAsync(params int[] certificationIds) =>
        await (await PostRoleAsync(certificationIds)).ReadAsync<RoleDto>(HttpStatusCode.Created);

    public Task<RoleDto> GetRoleAsync(int id) => Client.GetOkAsync<RoleDto>($"/api/roles/{id}");

    public Task<HttpResponseMessage> PostEmployeeAsync(int departmentId, params int[] roleIds)
    {
        var number = UniqueCode("E");
        return Client.PostJsonAsync("/api/employees", new CreateEmployeeRequest(number, $"Employee {number}", $"{number.ToLowerInvariant()}@example.com", departmentId, roleIds));
    }

    public async Task<EmployeeDto> CreateEmployeeAsync(int departmentId, params int[] roleIds) =>
        await (await PostEmployeeAsync(departmentId, roleIds)).ReadAsync<EmployeeDto>(HttpStatusCode.Created);

    /// <summary>An employee in a new department holding <paramref name="roleIds"/>.</summary>
    public async Task<EmployeeDto> NewEmployeeAsync(params int[] roleIds) =>
        await CreateEmployeeAsync((await CreateDepartmentAsync()).Id, roleIds);

    public Task<EmployeeDto> GetEmployeeAsync(int id) => Client.GetOkAsync<EmployeeDto>($"/api/employees/{id}");

    public Task<HttpResponseMessage> PostRecordAsync(int employeeId, int certificationId, DateOnly issueDate, string? certificateNumber = null) =>
        Client.PostJsonAsync("/api/records", new CreateRecordRequest(employeeId, certificationId, issueDate, certificateNumber));

    public async Task<RecordDto> RecordAsync(int employeeId, int certificationId, DateOnly issueDate, string? certificateNumber = null) =>
        await (await PostRecordAsync(employeeId, certificationId, issueDate, certificateNumber)).ReadAsync<RecordDto>(HttpStatusCode.Created);

    /// <summary>Records a certificate of a 12-month certification whose last valid day is <paramref name="validUntil"/>.</summary>
    public async Task<RecordDto> RecordValidUntilAsync(int employeeId, int certificationId, DateOnly validUntil)
    {
        var record = await RecordAsync(employeeId, certificationId, validUntil.AddDays(1).AddMonths(-12));
        Assert.Equal(validUntil, record.ValidUntil);
        return record;
    }

    public Task<RecordDto> GetRecordAsync(int id) => Client.GetOkAsync<RecordDto>($"/api/records/{id}");

    public Task<HttpResponseMessage> RevokeAsync(int recordId, string? reason = "Recorded in error") =>
        Client.PostJsonAsync($"/api/records/{recordId}/revoke", new RevokeRecordRequest(reason));

    public Task<EmployeeComplianceDto> ComplianceAsync(int employeeId, DateOnly? asOf = null) =>
        Client.GetOkAsync<EmployeeComplianceDto>($"/api/employees/{employeeId}/compliance{(asOf is { } date ? $"?asOf={date:yyyy-MM-dd}" : string.Empty)}");

    public async Task<ComplianceRunDto> RunAsync() =>
        await (await Client.PostAsync("/api/compliance/runs", null)).ReadAsync<ComplianceRunDto>(HttpStatusCode.Created);

    public Task<PagedResult<T>> ListAsync<T>(string url) => Client.GetOkAsync<PagedResult<T>>(url);
}
