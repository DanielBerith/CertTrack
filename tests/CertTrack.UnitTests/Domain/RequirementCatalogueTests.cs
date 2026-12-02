using CertTrack.Domain.Compliance;
using static CertTrack.UnitTests.TestData;

namespace CertTrack.UnitTests.Domain;

public class RequirementCatalogueTests
{
    private static readonly CertTrack.Domain.Certifications.Certification Induction = Certification(1, validityMonths: null);
    private static readonly CertTrack.Domain.Certifications.Certification FirstAid = Certification(2, validityMonths: 36, renewalWindowDays: 60);
    private static readonly CertTrack.Domain.Certifications.Certification Forklift = Certification(3, validityMonths: 24, renewalWindowDays: 30);

    private static RequirementCatalogue Catalogue() => RequirementCatalogue.From(
        [Role(10, Induction, FirstAid, Forklift), Role(11, FirstAid), Role(12)],
        [Induction, FirstAid, Forklift]);

    [Fact]
    public void The_requirements_of_several_roles_are_combined_once_each_with_their_windows()
    {
        var required = Catalogue().RequiredFor([11, 10]);

        Assert.Equal([Required(1, 0), Required(2, 60), Required(3, 30)], required);
    }

    [Fact]
    public void A_role_without_requirements_or_unknown_to_the_catalogue_adds_nothing() =>
        Assert.Empty(Catalogue().RequiredFor([12, 99]));

    [Fact]
    public void It_tells_which_of_an_employees_roles_require_a_certification()
    {
        var catalogue = Catalogue();

        Assert.Equal([10, 11], catalogue.RolesRequiring([11, 12, 10], 2));
        Assert.Equal([10], catalogue.RolesRequiring([10, 11], 3));
        Assert.Empty(catalogue.RolesRequiring([12], 1));
    }

    [Fact]
    public void Assessing_uses_the_roles_requirements()
    {
        var records = new[] { Snapshot(1, 1, Today.AddYears(-1), null), Snapshot(2, 2, Today.AddYears(-1), Today.AddDays(59)) };

        var compliance = Catalogue().Assess([11, 12], records, Today);

        Assert.Equal(ComplianceStatus.ExpiringSoon, compliance.Status);
        Assert.Equal(2, Assert.Single(compliance.Requirements).CertificationId);
    }

    [Fact]
    public void Role_requirements_are_exposed_by_role()
    {
        var requirements = Catalogue().RoleRequirements;

        Assert.Equal([1, 2, 3], requirements[10]);
        Assert.Empty(requirements[12]);
    }

    [Fact]
    public void A_requirement_for_an_unknown_certification_is_a_programming_error()
    {
        var roles = new Dictionary<int, IReadOnlyList<int>> { [1] = [5] };

        Assert.Throws<ArgumentException>(() => new RequirementCatalogue(roles, new Dictionary<int, int>()));
    }
}
