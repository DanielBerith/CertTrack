using CertTrack.Domain.Certifications;
using CertTrack.Domain.Common;

namespace CertTrack.UnitTests.Domain;

public class CertificationTests
{
    [Fact]
    public void A_new_certification_is_active_with_an_upper_case_code()
    {
        var certification = new Certification(" first-aid ", " First aid ", 36, 60, TestData.Now);

        Assert.Equal("FIRST-AID", certification.Code);
        Assert.Equal("First aid", certification.Name);
        Assert.Equal(36, certification.ValidityMonths);
        Assert.Equal(60, certification.RenewalWindowDays);
        Assert.True(certification.IsActive);
        Assert.True(certification.Expires);
        Assert.Equal(TestData.Now, certification.CreatedAt);
    }

    [Theory]
    [InlineData("FIRST AID")]
    [InlineData("FIRST_AID")]
    [InlineData("ÉCOLE")]
    public void Codes_only_take_letters_digits_and_dashes(string code)
    {
        var error = Assert.Throws<BusinessRuleException>(() => new Certification(code, "Name", 12, 30, TestData.Now));

        Assert.Equal("invalid_code", error.Code);
    }

    [Fact]
    public void A_certification_without_a_validity_never_expires_and_has_no_renewal_window()
    {
        var certification = new Certification("INDUCTION", "Site induction", null, 30, TestData.Now);

        Assert.False(certification.Expires);
        Assert.Equal(0, certification.RenewalWindowDays);
        Assert.Null(certification.ValidUntil(TestData.Today));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(121)]
    public void The_validity_is_between_1_and_120_months(int months)
    {
        var error = Assert.Throws<BusinessRuleException>(() => new Certification("CERT", "Name", months, 0, TestData.Now));

        Assert.Equal("out_of_range", error.Code);
        Assert.Equal("Validity must be between 1 and 120.", error.Message);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(366)]
    public void The_renewal_window_is_between_0_and_365_days(int days)
    {
        var error = Assert.Throws<BusinessRuleException>(() => new Certification("CERT", "Name", 60, days, TestData.Now));

        Assert.Equal("out_of_range", error.Code);
    }

    [Theory]
    [InlineData(1, 26)]
    [InlineData(2, 54)]
    [InlineData(12, 334)]
    [InlineData(14, 365)]
    [InlineData(120, 365)]
    public void The_longest_renewal_window_grows_with_the_validity(int months, int expected) =>
        Assert.Equal(expected, Certification.MaxRenewalWindowFor(months));

    [Fact]
    public void A_renewal_window_as_long_as_the_validity_is_refused()
    {
        var error = Assert.Throws<BusinessRuleException>(() => new Certification("CERT", "Name", 1, 27, TestData.Now));

        Assert.Equal("renewal_window_too_long", error.Code);
        Assert.Equal("A renewal window of 27 days is too long for a validity of 1 month(s); the most is 26 days.", error.Message);
    }

    [Fact]
    public void The_longest_window_still_leaves_a_new_certificate_valid_on_its_first_day()
    {
        var certification = new Certification("CERT", "Name", 1, Certification.MaxRenewalWindowFor(1), TestData.Now);
        var shortest = certification.ValidUntil(new DateOnly(2026, 2, 1))!.Value;

        var state = CertificationValidity.StateOn(shortest, certification.RenewalWindowDays, new DateOnly(2026, 2, 1));

        Assert.Equal(ValidityState.Valid, state);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(1, 26)]
    [InlineData(2, 30)]
    [InlineData(36, 30)]
    public void The_default_renewal_window_is_30_days_or_less_for_a_short_validity(int? months, int expected) =>
        Assert.Equal(expected, Certification.DefaultRenewalWindowFor(months));

    [Fact]
    public void Updating_changes_the_name_validity_and_window()
    {
        var certification = TestData.Certification(1);

        certification.Update("Renamed", 24, 45);

        Assert.Equal("Renamed", certification.Name);
        Assert.Equal(24, certification.ValidityMonths);
        Assert.Equal(45, certification.RenewalWindowDays);
        Assert.Equal(new DateOnly(2028, 3, 15), certification.ValidUntil(TestData.Today));
    }

    [Fact]
    public void A_certification_no_role_requires_can_be_retired_and_reinstated()
    {
        var certification = TestData.Certification(1);

        certification.Retire(requiringRoles: 0);
        Assert.False(certification.IsActive);

        certification.Reinstate();
        Assert.True(certification.IsActive);
    }

    [Theory]
    [InlineData(1, "Certification CERT1 is required by 1 role and cannot be retired.")]
    [InlineData(3, "Certification CERT1 is required by 3 roles and cannot be retired.")]
    public void A_certification_a_role_requires_cannot_be_retired(int roles, string message)
    {
        var certification = TestData.Certification(1);

        var error = Assert.Throws<BusinessRuleException>(() => certification.Retire(roles));

        Assert.Equal("certification_still_required", error.Code);
        Assert.Equal(message, error.Message);
        Assert.True(certification.IsActive);
    }

    [Fact]
    public void Retiring_twice_or_reinstating_an_active_certification_is_refused()
    {
        var certification = TestData.Certification(1);

        Assert.Equal("certification_not_retired", Assert.Throws<BusinessRuleException>(certification.Reinstate).Code);
        certification.Retire(0);
        Assert.Equal("certification_already_retired", Assert.Throws<BusinessRuleException>(() => certification.Retire(0)).Code);
    }

    [Fact]
    public void A_retired_certification_fails_the_active_check()
    {
        var certification = TestData.Certification(1);
        certification.EnsureActive();
        certification.Retire(0);

        var error = Assert.Throws<BusinessRuleException>(certification.EnsureActive);

        Assert.Equal("certification_retired", error.Code);
        Assert.Equal("Certification CERT1 is retired.", error.Message);
    }
}
