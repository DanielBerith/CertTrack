using CertTrack.Application.Abstractions;
using CertTrack.Application.Common;
using CertTrack.Application.Compliance;
using CertTrack.Domain.Certifications;
using CertTrack.Domain.Employees;
using CertTrack.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Application.Records;

/// <summary>
/// Certificates held by employees. Recording or revoking one settles the employee's history for that
/// certification and updates their compliance status in the same save.
/// </summary>
public sealed class RecordService(IAppDbContext db, ComplianceAssessor assessor, TimeProvider timeProvider, ICurrentUser currentUser)
{
    public static ValidationResult Validate(CreateRecordRequest request) => new ValidationBuilder()
        .Id(request.EmployeeId, "employeeId")
        .Id(request.CertificationId, "certificationId")
        .Required(request.IssueDate, "issueDate")
        .Date(request.IssueDate, "issueDate")
        .Optional(request.CertificateNumber, "certificateNumber", CertificationRecord.CertificateNumberMaxLength)
        .Build();

    public static ValidationResult Validate(RevokeRecordRequest request) => new ValidationBuilder()
        .Required(request.Reason, "reason", CertificationRecord.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(RecordQuery query) => new ValidationBuilder()
        .Id(query.EmployeeId, "employeeId", required: false)
        .Id(query.CertificationId, "certificationId", required: false)
        .Defined(query.Status, "status")
        .Date(query.ValidUntilFrom, "validUntilFrom")
        .Date(query.ValidUntilTo, "validUntilTo")
        .DateRange(query.ValidUntilFrom, query.ValidUntilTo, "validUntilTo", "validUntilFrom")
        .Paging(query)
        .Build();

    public async Task<PagedResult<RecordDto>> ListAsync(RecordQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var records = db.Records.AsNoTracking();
        if (query.EmployeeId is { } employeeId)
        {
            records = records.Where(r => r.EmployeeId == employeeId);
        }

        if (query.CertificationId is { } certificationId)
        {
            records = records.Where(r => r.CertificationId == certificationId);
        }

        if (query.Status is { } status)
        {
            records = records.Where(r => r.Status == status);
        }

        if (query.ValidUntilFrom is { } from)
        {
            records = records.Where(r => r.ValidUntil >= from);
        }

        if (query.ValidUntilTo is { } to)
        {
            records = records.Where(r => r.ValidUntil <= to);
        }

        var page = await records
            .OrderBy(r => r.ValidUntil == null)
            .ThenBy(r => r.ValidUntil)
            .ThenBy(r => r.Id)
            .ToPagedResultAsync(query, cancellationToken);
        return new PagedResult<RecordDto>(await ToDtosAsync(page.Items, cancellationToken), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<RecordDto> GetAsync(int id, CancellationToken cancellationToken) =>
        await ToDtoAsync(await db.Records.AsNoTracking().FindRequiredAsync(id, CertificationRecord.EntityName, cancellationToken), cancellationToken);

    /// <summary>
    /// Records a certificate. A renewal supersedes the certificate it replaces; a certificate that ended before
    /// today is kept as history and starts as expired.
    /// </summary>
    public async Task<RecordDto> CreateAsync(CreateRecordRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var employee = await db.Employees.FindRequiredAsync(request.EmployeeId!.Value, Employee.EntityName, cancellationToken);
        employee.EnsureActive();
        var certification = await db.Certifications.AsNoTracking().FindRequiredAsync(request.CertificationId!.Value, Certification.EntityName, cancellationToken);
        var (today, now) = (timeProvider.Today(), timeProvider.GetUtcNow());
        var record = new CertificationRecord(employee.Id, certification, request.IssueDate!.Value, request.CertificateNumber, currentUser.Name, today, now);

        var history = await db.Records.Where(r => r.EmployeeId == employee.Id).ToListAsync(cancellationToken);
        if (history.Any(r => r.CertificationId == certification.Id && r.IssueDate == record.IssueDate && r.Status != RecordStatus.Revoked))
        {
            throw new ConflictException(
                $"Employee {employee.EmployeeNumber} already has a {certification.Code} certificate issued on {record.IssueDate:yyyy-MM-dd}.");
        }

        if (record.CertificateNumber is { } number
            && await db.Records.AnyAsync(r => r.CertificationId == certification.Id && r.CertificateNumber == number, cancellationToken))
        {
            throw new ConflictException($"Certificate number {number} is already recorded for {certification.Code}.");
        }

        db.Records.Add(record);
        history.Add(record);
        RecordHistory.Settle(history.Where(r => r.CertificationId == certification.Id), today, now);
        await assessor.RefreshAsync(employee, history, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(record, cancellationToken);
    }

    /// <summary>Revokes a certificate. If it had replaced an older one, the older one is brought back.</summary>
    public async Task<RecordDto> RevokeAsync(int id, RevokeRecordRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var record = await db.Records.FindRequiredAsync(id, CertificationRecord.EntityName, cancellationToken);
        record.Revoke(currentUser.Name, request.Reason!, timeProvider.GetUtcNow());

        var employee = await db.Employees.FirstAsync(e => e.Id == record.EmployeeId, cancellationToken);
        var history = await db.Records.Where(r => r.EmployeeId == record.EmployeeId).ToListAsync(cancellationToken);
        RecordHistory.Settle(history.Where(r => r.CertificationId == record.CertificationId), timeProvider.Today(), timeProvider.GetUtcNow());
        await assessor.RefreshAsync(employee, history, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(record, cancellationToken);
    }

    private async Task<RecordDto> ToDtoAsync(CertificationRecord record, CancellationToken cancellationToken) =>
        (await ToDtosAsync([record], cancellationToken))[0];

    private async Task<List<RecordDto>> ToDtosAsync(IReadOnlyList<CertificationRecord> records, CancellationToken cancellationToken)
    {
        var employeeIds = records.Select(r => r.EmployeeId).Distinct().ToList();
        var certificationIds = records.Select(r => r.CertificationId).Distinct().ToList();
        var employees = await db.Employees.AsNoTracking().Where(e => employeeIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, cancellationToken);
        var certifications = await db.Certifications.AsNoTracking().Where(c => certificationIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var today = timeProvider.Today();

        return records.Select(r =>
        {
            var (employee, certification) = (employees[r.EmployeeId], certifications[r.CertificationId]);
            ValidityState? validity = r.Status is RecordStatus.Active or RecordStatus.Expired
                ? CertificationValidity.StateOn(r.ValidUntil, certification.RenewalWindowDays, today)
                : null;
            return new RecordDto(
                r.Id,
                r.EmployeeId,
                employee.EmployeeNumber,
                employee.DisplayName,
                r.CertificationId,
                certification.Code,
                certification.Name,
                r.IssueDate,
                r.ValidUntil,
                r.DaysRemaining(today),
                validity,
                r.CertificateNumber,
                r.Status,
                r.AllowedTransitions,
                r.RecordedBy,
                r.RecordedAt,
                r.ExpiryWarningRaised,
                r.SupersededOn,
                r.RevokedBy,
                r.RevokedAt,
                r.RevocationReason);
        }).ToList();
    }
}
