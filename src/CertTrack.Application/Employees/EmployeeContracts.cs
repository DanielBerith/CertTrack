using CertTrack.Application.Common;
using CertTrack.Domain.Compliance;

namespace CertTrack.Application.Employees;

public sealed record EmployeeRoleDto(int RoleId, string Code, string Name, DateOnly AssignedOn);

public sealed record EmployeeDto(
    int Id,
    string EmployeeNumber,
    string DisplayName,
    string Email,
    int DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    bool IsActive,
    IReadOnlyList<EmployeeRoleDto> Roles,
    ComplianceStatus? ComplianceStatus,
    DateOnly? ComplianceChangedOn,
    DateTimeOffset CreatedAt);

public sealed record CreateEmployeeRequest(
    string? EmployeeNumber,
    string? DisplayName,
    string? Email,
    int? DepartmentId,
    IReadOnlyList<int>? RoleIds);

public sealed record UpdateEmployeeRequest(string? DisplayName, string? Email, int? DepartmentId);

public sealed record AssignRoleRequest(int? RoleId);

public sealed record EmployeeQuery(
    string? Search = null,
    int? DepartmentId = null,
    int? RoleId = null,
    bool? IsActive = null,
    ComplianceStatus? ComplianceStatus = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
