namespace CertTrack.Domain.Records;

/// <summary>The certificates changed when an employee's history for one certification was settled.</summary>
public sealed record HistoryChanges(IReadOnlyList<CertificationRecord> Superseded, IReadOnlyList<CertificationRecord> Restored, IReadOnlyList<CertificationRecord> Expired)
{
    public static readonly HistoryChanges None = new([], [], []);

    public bool Any => Superseded.Count + Restored.Count + Expired.Count > 0;
}

/// <summary>
/// Keeps an employee's certificates for one certification in order: of the certificates that are active or
/// superseded, only the one valid the longest stays active and the others are superseded. Recording a
/// renewal therefore supersedes the old certificate, and revoking the renewal brings the old one back.
/// A certificate brought back after its last valid day is marked expired straight away.
/// </summary>
public static class RecordHistory
{
    public static HistoryChanges Settle(IEnumerable<CertificationRecord> records, DateOnly today, DateTimeOffset now)
    {
        var candidates = records.Where(r => r.Status is RecordStatus.Active or RecordStatus.Superseded).ToList();
        if (candidates.Select(r => (r.EmployeeId, r.CertificationId)).Distinct().Count() > 1)
        {
            throw new ArgumentException("Records must belong to one employee and one certification.", nameof(records));
        }

        if (Keeper(candidates) is not { } keeper)
        {
            return HistoryChanges.None;
        }

        var superseded = candidates.Where(r => r != keeper && r.Status == RecordStatus.Active).ToList();
        superseded.ForEach(r => r.Supersede(today));
        if (keeper.Status != RecordStatus.Superseded)
        {
            return new HistoryChanges(superseded, [], []);
        }

        keeper.Restore();
        if (!keeper.IsPastValidity(today))
        {
            return new HistoryChanges(superseded, [keeper], []);
        }

        keeper.Expire(today, now);
        return new HistoryChanges(superseded, [keeper], [keeper]);
    }

    /// <summary>The certificate that should stay active: no expiry first, then the latest last valid day, then the latest issue, then the one already active.</summary>
    public static CertificationRecord? Keeper(IEnumerable<CertificationRecord> candidates) => candidates
        .OrderByDescending(r => r.ValidUntil is null)
        .ThenByDescending(r => r.ValidUntil)
        .ThenByDescending(r => r.IssueDate)
        .ThenByDescending(r => r.Status == RecordStatus.Active)
        .ThenByDescending(r => r.RecordedAt)
        .FirstOrDefault();
}
