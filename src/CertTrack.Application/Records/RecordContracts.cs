using CertTrack.Application.Common;
using CertTrack.Domain.Certifications;
using CertTrack.Domain.Records;

namespace CertTrack.Application.Records;

public sealed record RecordDto(
    int Id,
    int EmployeeId,
    string EmployeeNumber,
    string EmployeeName,
    int CertificationId,
    string CertificationCode,
    string CertificationName,
    DateOnly IssueDate,
    DateOnly? ValidUntil,
    int? DaysRemaining,
    ValidityState? Validity,
    string? CertificateNumber,
    RecordStatus Status,
    IReadOnlyList<RecordStatus> AllowedTransitions,
    string RecordedBy,
    DateTimeOffset RecordedAt,
    bool ExpiryWarningRaised,
    DateOnly? SupersededOn,
    string? RevokedBy,
    DateTimeOffset? RevokedAt,
    string? RevocationReason);

public sealed record CreateRecordRequest(int? EmployeeId, int? CertificationId, DateOnly? IssueDate, string? CertificateNumber);

public sealed record RevokeRecordRequest(string? Reason);

public sealed record RecordQuery(
    int? EmployeeId = null,
    int? CertificationId = null,
    RecordStatus? Status = null,
    DateOnly? ValidUntilFrom = null,
    DateOnly? ValidUntilTo = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;
