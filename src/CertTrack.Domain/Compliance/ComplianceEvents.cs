using CertTrack.Domain.Common;

namespace CertTrack.Domain.Compliance;

/// <summary>Raised once when an active certificate enters its renewal window.</summary>
public sealed record CertificationExpiring(
    int RecordId,
    int EmployeeId,
    int CertificationId,
    DateOnly ValidUntil,
    int DaysRemaining,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>Raised when the daily job marks a certificate as expired.</summary>
public sealed record CertificationExpired(
    int RecordId,
    int EmployeeId,
    int CertificationId,
    DateOnly ValidUntil,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>Raised when an employee who was compliant becomes non-compliant, with what is missing or expired.</summary>
public sealed record EmployeeNonCompliant(
    int EmployeeId,
    int DepartmentId,
    IReadOnlyList<int> MissingCertificationIds,
    IReadOnlyList<int> ExpiredCertificationIds,
    DateTimeOffset OccurredAt) : IDomainEvent;
