using CertTrack.Application.Abstractions;
using CertTrack.Application.Common;
using CertTrack.Application.Compliance;
using CertTrack.Domain.Departments;
using CertTrack.Domain.Employees;
using CertTrack.Domain.Roles;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Application.Employees;

/// <summary>
/// Employees and their roles. Every change that can affect compliance (roles, activation) updates the
/// stored compliance status in the same save, so the change into non-compliance is announced at once.
/// </summary>
public sealed class EmployeeService(IAppDbContext db, ComplianceAssessor assessor, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateEmployeeRequest request) => new ValidationBuilder()
        .Code(request.EmployeeNumber, "employeeNumber", Employee.NumberMaxLength)
        .Details(request.DisplayName, request.Email, request.DepartmentId)
        .Ids(request.RoleIds, "roleIds", Employee.MaxRoles)
        .Build();

    public static ValidationResult Validate(UpdateEmployeeRequest request) => new ValidationBuilder()
        .Details(request.DisplayName, request.Email, request.DepartmentId)
        .Build();

    public static ValidationResult Validate(AssignRoleRequest request) => new ValidationBuilder()
        .Id(request.RoleId, "roleId")
        .Build();

    public static ValidationResult Validate(EmployeeQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Id(query.DepartmentId, "departmentId", required: false)
        .Id(query.RoleId, "roleId", required: false)
        .Defined(query.ComplianceStatus, "complianceStatus")
        .Paging(query)
        .Build();

    public async Task<PagedResult<EmployeeDto>> ListAsync(EmployeeQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var employees = db.Employees.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            employees = employees.Where(e =>
                EF.Functions.Like(e.EmployeeNumber, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(e.DisplayName, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(e.Email, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.DepartmentId is { } departmentId)
        {
            employees = employees.Where(e => e.DepartmentId == departmentId);
        }

        if (query.RoleId is { } roleId)
        {
            employees = employees.Where(e => e.Roles.Any(r => r.RoleId == roleId));
        }

        if (query.IsActive is { } isActive)
        {
            employees = employees.Where(e => e.IsActive == isActive);
        }

        if (query.ComplianceStatus is { } status)
        {
            employees = employees.Where(e => e.ComplianceStatus == status);
        }

        var page = await employees.OrderBy(e => e.EmployeeNumber).ToPagedResultAsync(query, cancellationToken);
        return new PagedResult<EmployeeDto>(await ToDtosAsync(page.Items, cancellationToken), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<EmployeeDto> GetAsync(int id, CancellationToken cancellationToken) =>
        await ToDtoAsync(await db.Employees.AsNoTracking().FindRequiredAsync(id, Employee.EntityName, cancellationToken), cancellationToken);

    public async Task<EmployeeDto> CreateAsync(CreateEmployeeRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        await db.Departments.AsNoTracking().FindRequiredAsync(request.DepartmentId!.Value, Department.EntityName, cancellationToken);
        var employee = new Employee(request.EmployeeNumber!, request.DisplayName!, request.Email!, request.DepartmentId.Value, timeProvider.GetUtcNow());
        if (await db.Employees.AnyAsync(e => e.EmployeeNumber == employee.EmployeeNumber, cancellationToken))
        {
            throw new ConflictException($"Employee number {employee.EmployeeNumber} is already in use.");
        }

        await EnsureEmailFreeAsync(employee.Email, null, cancellationToken);
        foreach (var roleId in request.RoleIds ?? [])
        {
            await db.Roles.AsNoTracking().FindRequiredAsync(roleId, Role.EntityName, cancellationToken);
            employee.AssignRole(roleId, timeProvider.Today());
        }

        await assessor.RefreshAsync(employee, [], cancellationToken);
        db.Employees.Add(employee);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(employee, cancellationToken);
    }

    public async Task<EmployeeDto> UpdateAsync(int id, UpdateEmployeeRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var employee = await db.Employees.FindRequiredAsync(id, Employee.EntityName, cancellationToken);
        await db.Departments.AsNoTracking().FindRequiredAsync(request.DepartmentId!.Value, Department.EntityName, cancellationToken);
        await EnsureEmailFreeAsync(request.Email!.Trim().ToLowerInvariant(), id, cancellationToken);
        employee.UpdateDetails(request.DisplayName!, request.Email, request.DepartmentId.Value);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(employee, cancellationToken);
    }

    public async Task<EmployeeDto> AssignRoleAsync(int id, AssignRoleRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var employee = await db.Employees.FindRequiredAsync(id, Employee.EntityName, cancellationToken);
        await db.Roles.AsNoTracking().FindRequiredAsync(request.RoleId!.Value, Role.EntityName, cancellationToken);
        employee.AssignRole(request.RoleId.Value, timeProvider.Today());
        return await RefreshAndSaveAsync(employee, cancellationToken);
    }

    public async Task<EmployeeDto> RemoveRoleAsync(int id, int roleId, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.FindRequiredAsync(id, Employee.EntityName, cancellationToken);
        employee.RemoveRole(roleId);
        return await RefreshAndSaveAsync(employee, cancellationToken);
    }

    /// <summary>Stops tracking an employee, for example one who left; their status is cleared and no events are raised for them.</summary>
    public async Task<EmployeeDto> DeactivateAsync(int id, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.FindRequiredAsync(id, Employee.EntityName, cancellationToken);
        employee.Deactivate();
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(employee, cancellationToken);
    }

    public async Task<EmployeeDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.FindRequiredAsync(id, Employee.EntityName, cancellationToken);
        employee.Activate();
        return await RefreshAndSaveAsync(employee, cancellationToken);
    }

    private async Task<EmployeeDto> RefreshAndSaveAsync(Employee employee, CancellationToken cancellationToken)
    {
        await assessor.RefreshAsync(employee, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(employee, cancellationToken);
    }

    private async Task EnsureEmailFreeAsync(string email, int? exceptId, CancellationToken cancellationToken)
    {
        if (await db.Employees.AnyAsync(e => e.Email == email && e.Id != exceptId, cancellationToken))
        {
            throw new ConflictException($"Email address {email} is already in use.");
        }
    }

    private async Task<EmployeeDto> ToDtoAsync(Employee employee, CancellationToken cancellationToken) =>
        (await ToDtosAsync([employee], cancellationToken))[0];

    private async Task<List<EmployeeDto>> ToDtosAsync(IReadOnlyList<Employee> employees, CancellationToken cancellationToken)
    {
        var departmentIds = employees.Select(e => e.DepartmentId).Distinct().ToList();
        var roleIds = employees.SelectMany(e => e.RoleIds).Distinct().ToList();
        var departments = await db.Departments.AsNoTracking().Where(d => departmentIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, cancellationToken);
        var roles = await db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken);

        return employees.Select(e => new EmployeeDto(
            e.Id,
            e.EmployeeNumber,
            e.DisplayName,
            e.Email,
            e.DepartmentId,
            departments[e.DepartmentId].Code,
            departments[e.DepartmentId].Name,
            e.IsActive,
            e.Roles
                .Select(r => new EmployeeRoleDto(r.RoleId, roles[r.RoleId].Code, roles[r.RoleId].Name, r.AssignedOn))
                .OrderBy(r => r.Code, StringComparer.Ordinal)
                .ToList(),
            e.ComplianceStatus,
            e.ComplianceChangedOn,
            e.CreatedAt)).ToList();
    }
}

internal static class EmployeeRules
{
    public static ValidationBuilder Details(this ValidationBuilder builder, string? displayName, string? email, int? departmentId) => builder
        .Required(displayName, "displayName", Employee.NameMaxLength)
        .Email(email, "email", Employee.EmailMaxLength)
        .Id(departmentId, "departmentId");
}
