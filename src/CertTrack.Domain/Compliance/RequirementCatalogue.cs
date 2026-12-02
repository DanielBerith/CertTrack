using CertTrack.Domain.Certifications;
using CertTrack.Domain.Roles;

namespace CertTrack.Domain.Compliance;

/// <summary>What each role requires, with the renewal window of every certification, for assessing employees.</summary>
public sealed class RequirementCatalogue
{
    private readonly IReadOnlyDictionary<int, IReadOnlyList<int>> _roleRequirements;
    private readonly IReadOnlyDictionary<int, int> _renewalWindows;

    public RequirementCatalogue(IReadOnlyDictionary<int, IReadOnlyList<int>> roleRequirements, IReadOnlyDictionary<int, int> renewalWindows)
    {
        var unknown = roleRequirements.Values.SelectMany(ids => ids).Where(id => !renewalWindows.ContainsKey(id)).ToList();
        if (unknown.Count > 0)
        {
            throw new ArgumentException($"Unknown certification {unknown[0]} in the role requirements.", nameof(roleRequirements));
        }

        _roleRequirements = roleRequirements;
        _renewalWindows = renewalWindows;
    }

    /// <summary>Certification ids each role requires, by role id.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<int>> RoleRequirements => _roleRequirements;

    public static RequirementCatalogue From(IEnumerable<Role> roles, IEnumerable<Certification> certifications) => new(
        roles.ToDictionary(r => r.Id, r => (IReadOnlyList<int>)r.RequiredCertificationIds),
        certifications.ToDictionary(c => c.Id, c => c.RenewalWindowDays));

    /// <summary>The certifications someone with these roles needs, each once, ordered by id.</summary>
    public IReadOnlyList<RequiredCertification> RequiredFor(IEnumerable<int> roleIds) => roleIds
        .Where(_roleRequirements.ContainsKey)
        .SelectMany(roleId => _roleRequirements[roleId])
        .Distinct()
        .Order()
        .Select(id => new RequiredCertification(id, _renewalWindows[id]))
        .ToList();

    /// <summary>Which of these roles require the certification.</summary>
    public IReadOnlyList<int> RolesRequiring(IEnumerable<int> roleIds, int certificationId) => roleIds
        .Where(roleId => _roleRequirements.TryGetValue(roleId, out var required) && required.Contains(certificationId))
        .Order()
        .ToList();

    public EmployeeCompliance Assess(IEnumerable<int> roleIds, IEnumerable<RecordSnapshot> records, DateOnly asOf) =>
        ComplianceCalculator.Assess(RequiredFor(roleIds), records, asOf);
}
