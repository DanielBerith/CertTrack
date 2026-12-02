using CertTrack.Domain.Certifications;
using CertTrack.Domain.Common;

namespace CertTrack.Domain.Roles;

/// <summary>A certification that everyone in a role must hold, and since when.</summary>
public sealed record RoleRequirement(int CertificationId, DateOnly RequiredSince);

/// <summary>A job role and the certifications it requires.</summary>
public sealed class Role : AggregateRoot
{
    public const string EntityName = "Role";
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int MaxRequirements = 50;

    private readonly List<RoleRequirement> _requirements = [];

    private Role()
    {
    }

    public Role(string code, string name, string? description, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Update(name, description);
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public IReadOnlyList<RoleRequirement> Requirements => _requirements;

    public IReadOnlyList<int> RequiredCertificationIds => _requirements.Select(r => r.CertificationId).ToList();

    public void Update(string name, string? description)
    {
        Name = Guard.Text(name, "Name", NameMaxLength);
        Description = Guard.OptionalText(description, "Description", DescriptionMaxLength);
    }

    public bool Requires(int certificationId) => _requirements.Any(r => r.CertificationId == certificationId);

    public RoleRequirement Require(Certification certification, DateOnly today)
    {
        certification.EnsureActive();
        if (Requires(certification.Id))
        {
            throw new BusinessRuleException(
                "already_required",
                $"Role {Code} already requires certification {certification.Code}.");
        }

        if (_requirements.Count >= MaxRequirements)
        {
            throw new BusinessRuleException("too_many_requirements", $"A role can require at most {MaxRequirements} certifications.");
        }

        var requirement = new RoleRequirement(certification.Id, today);
        _requirements.Add(requirement);
        return requirement;
    }

    public void RemoveRequirement(int certificationId)
    {
        var requirement = _requirements.FirstOrDefault(r => r.CertificationId == certificationId)
            ?? throw new BusinessRuleException("not_required", $"Role {Code} does not require certification {certificationId}.");
        _requirements.Remove(requirement);
    }
}
