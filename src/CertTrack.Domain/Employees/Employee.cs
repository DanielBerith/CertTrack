using CertTrack.Domain.Common;
using CertTrack.Domain.Compliance;

namespace CertTrack.Domain.Employees;

/// <summary>A role held by an employee, and since when.</summary>
public sealed record EmployeeRole(int RoleId, DateOnly AssignedOn);

/// <summary>
/// An employee with the roles that decide which certifications they need. The latest compliance status is
/// kept so that a change into non-compliance can be noticed and announced once.
/// </summary>
public sealed class Employee : AggregateRoot
{
    public const string EntityName = "Employee";
    public const int NumberMaxLength = 20;
    public const int NameMaxLength = 100;
    public const int EmailMaxLength = 254;
    public const int MaxRoles = 10;

    private readonly List<EmployeeRole> _roles = [];

    private Employee()
    {
    }

    public Employee(string employeeNumber, string displayName, string email, int departmentId, DateTimeOffset now)
    {
        EmployeeNumber = Guard.Code(employeeNumber, "Employee number", NumberMaxLength);
        UpdateDetails(displayName, email, departmentId);
        IsActive = true;
        CreatedAt = now;
    }

    public string EmployeeNumber { get; private set; } = string.Empty;

    public string DisplayName { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public int DepartmentId { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The outcome of the latest assessment; null until the employee has been assessed, and while inactive.</summary>
    public ComplianceStatus? ComplianceStatus { get; private set; }

    /// <summary>The day the compliance status last changed.</summary>
    public DateOnly? ComplianceChangedOn { get; private set; }

    public IReadOnlyList<EmployeeRole> Roles => _roles;

    public IReadOnlyList<int> RoleIds => _roles.Select(r => r.RoleId).ToList();

    public void UpdateDetails(string displayName, string email, int departmentId)
    {
        DisplayName = Guard.Text(displayName, "Display name", NameMaxLength);
        Email = Guard.Text(email, "Email", EmailMaxLength).ToLowerInvariant();
        DepartmentId = departmentId;
    }

    public void AssignRole(int roleId, DateOnly today)
    {
        EnsureActive();
        if (_roles.Any(r => r.RoleId == roleId))
        {
            throw new BusinessRuleException("role_already_assigned", $"Employee {EmployeeNumber} already has role {roleId}.");
        }

        if (_roles.Count >= MaxRoles)
        {
            throw new BusinessRuleException("too_many_roles", $"An employee can have at most {MaxRoles} roles.");
        }

        _roles.Add(new EmployeeRole(roleId, today));
    }

    public void RemoveRole(int roleId)
    {
        var role = _roles.FirstOrDefault(r => r.RoleId == roleId)
            ?? throw new BusinessRuleException("role_not_assigned", $"Employee {EmployeeNumber} does not have role {roleId}.");
        _roles.Remove(role);
    }

    /// <summary>Takes the employee out of compliance tracking, for example when they leave.</summary>
    public void Deactivate()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("employee_already_inactive", $"Employee {EmployeeNumber} is already inactive.");
        }

        IsActive = false;
        ComplianceStatus = null;
        ComplianceChangedOn = null;
    }

    public void Activate()
    {
        if (IsActive)
        {
            throw new BusinessRuleException("employee_already_active", $"Employee {EmployeeNumber} is already active.");
        }

        IsActive = true;
    }

    public void EnsureActive()
    {
        if (!IsActive)
        {
            throw new BusinessRuleException("employee_inactive", $"Employee {EmployeeNumber} is inactive.");
        }
    }

    /// <summary>
    /// Stores the latest assessment when the status changed. Returns true, and raises
    /// <see cref="EmployeeNonCompliant"/>, when the employee has just become non-compliant.
    /// </summary>
    public bool RecordCompliance(EmployeeCompliance compliance, DateTimeOffset now)
    {
        EnsureActive();
        if (ComplianceStatus == compliance.Status)
        {
            return false;
        }

        ComplianceStatus = compliance.Status;
        ComplianceChangedOn = compliance.AsOf;
        if (compliance.Status != Compliance.ComplianceStatus.NonCompliant)
        {
            return false;
        }

        var (departmentId, missing, expired) = (DepartmentId, compliance.Missing, compliance.Expired);
        Raise(() => new EmployeeNonCompliant(Id, departmentId, missing, expired, now));
        return true;
    }
}
