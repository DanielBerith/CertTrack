using CertTrack.Domain.Certifications;
using CertTrack.Domain.Common;
using CertTrack.Domain.Compliance;

namespace CertTrack.Domain.Records;

public enum RecordStatus
{
    Active,
    Expired,
    Superseded,
    Revoked,
}

/// <summary>A certificate an employee holds: when it was issued and, from the catalogue, until when it is valid.</summary>
public sealed class CertificationRecord : AggregateRoot
{
    public const string EntityName = "Certification record";
    public const int CertificateNumberMaxLength = 50;
    public const int ActorMaxLength = 100;
    public const int ReasonMaxLength = 500;

    public static readonly StatusTransitions<RecordStatus> Transitions = new StatusTransitions<RecordStatus>("CertificationRecord")
        .Allow(RecordStatus.Active, RecordStatus.Expired, RecordStatus.Superseded, RecordStatus.Revoked)
        .Allow(RecordStatus.Expired, RecordStatus.Revoked)
        .Allow(RecordStatus.Superseded, RecordStatus.Active, RecordStatus.Revoked);

    private CertificationRecord()
    {
    }

    /// <summary>
    /// Records a certificate. One whose validity already ended, entered for the history, starts as expired
    /// and raises no event.
    /// </summary>
    public CertificationRecord(int employeeId, Certification certification, DateOnly issueDate, string? certificateNumber, string recordedBy, DateOnly today, DateTimeOffset now)
    {
        certification.EnsureActive();
        if (issueDate > today)
        {
            throw new BusinessRuleException("issue_date_in_future", $"The issue date {issueDate:yyyy-MM-dd} is after today.");
        }

        EmployeeId = employeeId;
        CertificationId = certification.Id;
        IssueDate = issueDate;
        ValidUntil = certification.ValidUntil(issueDate);
        CertificateNumber = Guard.OptionalText(certificateNumber, "Certificate number", CertificateNumberMaxLength);
        RecordedBy = Guard.Text(recordedBy, "Recorded by", ActorMaxLength);
        RecordedAt = now;
        Status = IsPastValidity(today) ? RecordStatus.Expired : RecordStatus.Active;
    }

    public int EmployeeId { get; private set; }

    public int CertificationId { get; private set; }

    public DateOnly IssueDate { get; private set; }

    /// <summary>The last day the certificate is valid; null when it never expires.</summary>
    public DateOnly? ValidUntil { get; private set; }

    public string? CertificateNumber { get; private set; }

    public RecordStatus Status { get; private set; }

    public string RecordedBy { get; private set; } = string.Empty;

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>True once <see cref="CertificationExpiring"/> has been raised for this certificate.</summary>
    public bool ExpiryWarningRaised { get; private set; }

    /// <summary>The day a renewal replaced this certificate; null unless it is superseded.</summary>
    public DateOnly? SupersededOn { get; private set; }

    public string? RevokedBy { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevocationReason { get; private set; }

    public IReadOnlyList<RecordStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    public RecordSnapshot Snapshot => new(Id, CertificationId, IssueDate, ValidUntil, Status == RecordStatus.Revoked);

    public bool IsPastValidity(DateOnly today) => ValidUntil is { } lastDay && lastDay < today;

    public int? DaysRemaining(DateOnly asOf) => ValidUntil is { } lastDay ? CertificationValidity.DaysRemaining(lastDay, asOf) : null;

    /// <summary>Marks an active certificate whose last valid day has passed as expired.</summary>
    public void Expire(DateOnly today, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, RecordStatus.Expired);
        if (ValidUntil is not { } lastDay || lastDay >= today)
        {
            throw new BusinessRuleException("record_not_expired", $"Certification record {Id} is still valid.");
        }

        Status = RecordStatus.Expired;
        var (employeeId, certificationId) = (EmployeeId, CertificationId);
        Raise(() => new CertificationExpired(Id, employeeId, certificationId, lastDay, now));
    }

    /// <summary>Raises <see cref="CertificationExpiring"/> the first time an active certificate is inside its renewal window.</summary>
    public bool WarnIfExpiring(DateOnly today, int renewalWindowDays, DateTimeOffset now)
    {
        if (Status != RecordStatus.Active
            || ExpiryWarningRaised
            || ValidUntil is not { } lastDay
            || CertificationValidity.StateOn(lastDay, renewalWindowDays, today) != ValidityState.ExpiringSoon)
        {
            return false;
        }

        ExpiryWarningRaised = true;
        var (employeeId, certificationId, remaining) = (EmployeeId, CertificationId, CertificationValidity.DaysRemaining(lastDay, today));
        Raise(() => new CertificationExpiring(Id, employeeId, certificationId, lastDay, remaining, now));
        return true;
    }

    /// <summary>Retires an active certificate that a longer-lasting one replaces; it stays in the history.</summary>
    public void Supersede(DateOnly today)
    {
        Transitions.EnsureCanTransition(Status, RecordStatus.Superseded);
        Status = RecordStatus.Superseded;
        SupersededOn = today;
    }

    /// <summary>Brings back a superseded certificate when the one that replaced it is revoked.</summary>
    public void Restore()
    {
        Transitions.EnsureCanTransition(Status, RecordStatus.Active);
        Status = RecordStatus.Active;
        SupersededOn = null;
    }

    /// <summary>Withdraws a certificate, for example one recorded in error; it no longer counts for compliance.</summary>
    public void Revoke(string by, string reason, DateTimeOffset now)
    {
        Transitions.EnsureCanTransition(Status, RecordStatus.Revoked);
        RevocationReason = Guard.Text(reason, "Reason", ReasonMaxLength);
        RevokedBy = Guard.Text(by, "Revoked by", ActorMaxLength);
        RevokedAt = now;
        Status = RecordStatus.Revoked;
    }
}
