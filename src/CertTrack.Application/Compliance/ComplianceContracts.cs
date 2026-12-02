using CertTrack.Application.Common;
using CertTrack.Domain.Compliance;

namespace CertTrack.Application.Compliance;

public sealed record ComplianceQuery(DateOnly? AsOf = null);

public sealed record ReportQuery(DateOnly? AsOf = null, int? DepartmentId = null, int? RoleId = null);

public sealed record GapQuery(
    DateOnly? AsOf = null,
    int? DepartmentId = null,
    int? RoleId = null,
    int? CertificationId = null,
    RequirementState? State = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>One certification an employee needs, and where they stand with it.</summary>
public sealed record RequirementStatusDto(
    int CertificationId,
    string Code,
    string Name,
    IReadOnlyList<string> RequiredByRoles,
    RequirementState State,
    int? RecordId,
    DateOnly? ValidUntil,
    int? DaysRemaining);

public sealed record EmployeeComplianceDto(
    int EmployeeId,
    string EmployeeNumber,
    string DisplayName,
    bool IsActive,
    DateOnly AsOf,
    ComplianceStatus Status,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Expired,
    IReadOnlyList<string> ExpiringSoon,
    IReadOnlyList<RequirementStatusDto> Requirements);

public sealed record ComplianceTallyDto(int Employees, int Compliant, int ExpiringSoon, int NonCompliant, decimal? CompliancePercent)
{
    public static ComplianceTallyDto From(ComplianceTally tally) =>
        new(tally.Employees, tally.Compliant, tally.ExpiringSoon, tally.NonCompliant, tally.CompliancePercent);
}

public sealed record DepartmentComplianceDto(int DepartmentId, string Code, string Name, ComplianceTallyDto Totals);

public sealed record RequirementTallyDto(int CertificationId, string Code, string Name, int Valid, int ExpiringSoon, int Expired, int Missing);

public sealed record RoleComplianceDto(int RoleId, string Code, string Name, ComplianceTallyDto Totals, IReadOnlyList<RequirementTallyDto> Requirements);

public sealed record ComplianceReportDto(
    DateOnly AsOf,
    ComplianceTallyDto Totals,
    IReadOnlyList<DepartmentComplianceDto> Departments,
    IReadOnlyList<RoleComplianceDto> Roles);

/// <summary>A certification an employee needs but does not hold validly, or holds only until soon.</summary>
public sealed record ComplianceGapDto(
    int EmployeeId,
    string EmployeeNumber,
    string DisplayName,
    string DepartmentCode,
    int CertificationId,
    string CertificationCode,
    string CertificationName,
    IReadOnlyList<string> RequiredByRoles,
    RequirementState State,
    DateOnly? ValidUntil,
    int? DaysRemaining);
