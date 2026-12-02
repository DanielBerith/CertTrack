using CertTrack.Domain.Certifications;

namespace CertTrack.Domain.Compliance;

public enum ComplianceStatus
{
    Compliant,
    ExpiringSoon,
    NonCompliant,
}

public enum RequirementState
{
    Valid,
    ExpiringSoon,
    Expired,
    Missing,
}

/// <summary>A certification an employee needs through one of their roles.</summary>
public sealed record RequiredCertification(int CertificationId, int RenewalWindowDays);

/// <summary>What compliance needs to know about one certification record.</summary>
public sealed record RecordSnapshot(int RecordId, int CertificationId, DateOnly IssueDate, DateOnly? ValidUntil, bool IsRevoked);

public sealed record RequirementResult(int CertificationId, RequirementState State, int? RecordId, DateOnly? ValidUntil, int? DaysRemaining);

public sealed record EmployeeCompliance(DateOnly AsOf, ComplianceStatus Status, IReadOnlyList<RequirementResult> Requirements)
{
    public IReadOnlyList<int> Missing => Ids(RequirementState.Missing);

    public IReadOnlyList<int> Expired => Ids(RequirementState.Expired);

    public IReadOnlyList<int> ExpiringSoon => Ids(RequirementState.ExpiringSoon);

    private List<int> Ids(RequirementState state) =>
        Requirements.Where(r => r.State == state).Select(r => r.CertificationId).ToList();
}

/// <summary>
/// Decides whether an employee holds every certification their roles require. For each requirement the
/// best record counts: a certificate that never expires, otherwise the one valid the longest. Revoked
/// records and certificates issued after the date of the assessment are ignored.
/// </summary>
public static class ComplianceCalculator
{
    public static EmployeeCompliance Assess(IEnumerable<RequiredCertification> requirements, IEnumerable<RecordSnapshot> records, DateOnly asOf)
    {
        var usable = records
            .Where(r => !r.IsRevoked && r.IssueDate <= asOf)
            .ToLookup(r => r.CertificationId);
        var results = requirements
            .DistinctBy(r => r.CertificationId)
            .OrderBy(r => r.CertificationId)
            .Select(requirement => Evaluate(requirement, usable[requirement.CertificationId], asOf))
            .ToList();
        return new EmployeeCompliance(asOf, Overall(results), results);
    }

    public static ComplianceStatus Overall(IEnumerable<RequirementResult> results)
    {
        var states = results.Select(r => r.State).ToList();
        if (states.Any(s => s is RequirementState.Missing or RequirementState.Expired))
        {
            return ComplianceStatus.NonCompliant;
        }

        return states.Contains(RequirementState.ExpiringSoon) ? ComplianceStatus.ExpiringSoon : ComplianceStatus.Compliant;
    }

    /// <summary>The record that best covers a requirement: no expiry first, then the latest last valid day, then the latest issue.</summary>
    public static RecordSnapshot? Best(IEnumerable<RecordSnapshot> records) => records
        .OrderByDescending(r => r.ValidUntil is null)
        .ThenByDescending(r => r.ValidUntil)
        .ThenByDescending(r => r.IssueDate)
        .ThenByDescending(r => r.RecordId)
        .FirstOrDefault();

    private static RequirementResult Evaluate(RequiredCertification requirement, IEnumerable<RecordSnapshot> records, DateOnly asOf)
    {
        if (Best(records) is not { } best)
        {
            return new RequirementResult(requirement.CertificationId, RequirementState.Missing, null, null, null);
        }

        var state = CertificationValidity.StateOn(best.ValidUntil, requirement.RenewalWindowDays, asOf) switch
        {
            ValidityState.Expired => RequirementState.Expired,
            ValidityState.ExpiringSoon => RequirementState.ExpiringSoon,
            _ => RequirementState.Valid,
        };
        int? remaining = best.ValidUntil is { } lastDay ? CertificationValidity.DaysRemaining(lastDay, asOf) : null;
        return new RequirementResult(requirement.CertificationId, state, best.RecordId, best.ValidUntil, remaining);
    }
}
