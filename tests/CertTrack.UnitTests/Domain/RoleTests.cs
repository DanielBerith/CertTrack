using CertTrack.Domain.Common;
using CertTrack.Domain.Roles;

namespace CertTrack.UnitTests.Domain;

public class RoleTests
{
    [Fact]
    public void A_role_records_its_required_certifications_and_since_when()
    {
        var firstAid = TestData.Certification(1);
        var forklift = TestData.Certification(2);
        var role = new Role("wh-operator", "Warehouse operator", "  ", TestData.Now);

        role.Require(firstAid, TestData.Today);
        role.Require(forklift, TestData.Today.AddDays(3));

        Assert.Equal("WH-OPERATOR", role.Code);
        Assert.Null(role.Description);
        Assert.Equal([1, 2], role.RequiredCertificationIds);
        Assert.Equal(new RoleRequirement(2, TestData.Today.AddDays(3)), role.Requirements[1]);
        Assert.True(role.Requires(1));
        Assert.False(role.Requires(3));
    }

    [Fact]
    public void A_certification_is_required_only_once()
    {
        var certification = TestData.Certification(1);
        var role = TestData.Role(1, certification);

        var error = Assert.Throws<BusinessRuleException>(() => role.Require(certification, TestData.Today));

        Assert.Equal("already_required", error.Code);
        Assert.Equal("Role ROLE1 already requires certification CERT1.", error.Message);
    }

    [Fact]
    public void A_retired_certification_cannot_be_required()
    {
        var certification = TestData.Certification(1);
        certification.Retire(0);

        var error = Assert.Throws<BusinessRuleException>(() => TestData.Role(1, certification));

        Assert.Equal("certification_retired", error.Code);
    }

    [Fact]
    public void A_role_requires_at_most_50_certifications()
    {
        var role = TestData.Role(1, Enumerable.Range(1, Role.MaxRequirements).Select(id => TestData.Certification(id)).ToArray());

        var error = Assert.Throws<BusinessRuleException>(() => role.Require(TestData.Certification(51), TestData.Today));

        Assert.Equal("too_many_requirements", error.Code);
    }

    [Fact]
    public void A_requirement_can_be_removed()
    {
        var role = TestData.Role(1, TestData.Certification(1), TestData.Certification(2));

        role.RemoveRequirement(1);

        Assert.Equal([2], role.RequiredCertificationIds);
    }

    [Fact]
    public void Removing_a_certification_the_role_does_not_require_is_refused()
    {
        var role = TestData.Role(1, TestData.Certification(1));

        var error = Assert.Throws<BusinessRuleException>(() => role.RemoveRequirement(9));

        Assert.Equal("not_required", error.Code);
        Assert.Equal("Role ROLE1 does not require certification 9.", error.Message);
    }

    [Fact]
    public void Updating_changes_the_name_and_description()
    {
        var role = TestData.Role(1);

        role.Update(" Lab technician ", " Handles samples ");

        Assert.Equal("Lab technician", role.Name);
        Assert.Equal("Handles samples", role.Description);
    }

    [Fact]
    public void A_description_longer_than_500_characters_is_refused()
    {
        var role = TestData.Role(1);

        var error = Assert.Throws<BusinessRuleException>(() => role.Update("Name", new string('x', 501)));

        Assert.Equal("too_long", error.Code);
    }
}
