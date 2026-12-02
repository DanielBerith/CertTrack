using CertTrack.Domain.Certifications;

namespace CertTrack.UnitTests.Domain;

public class CertificationValidityTests
{
    [Theory]
    [InlineData("2026-03-16", 12, "2027-03-15")]
    [InlineData("2026-03-16", 1, "2026-04-15")]
    [InlineData("2026-03-01", 1, "2026-03-31")]
    [InlineData("2026-01-01", 36, "2028-12-31")]
    [InlineData("2026-12-31", 1, "2027-01-30")]
    public void A_certificate_is_valid_until_the_day_before_its_anniversary(string issued, int months, string lastDay) =>
        Assert.Equal(DateOnly.Parse(lastDay), CertificationValidity.ValidUntil(DateOnly.Parse(issued), months));

    [Theory]
    [InlineData("2026-01-31", 1, "2026-02-28")]
    [InlineData("2026-01-29", 1, "2026-02-28")]
    [InlineData("2028-02-29", 12, "2029-02-28")]
    [InlineData("2026-03-31", 1, "2026-04-30")]
    [InlineData("2026-08-31", 6, "2027-02-28")]
    public void When_the_anniversary_day_does_not_exist_the_certificate_lasts_to_the_end_of_that_month(string issued, int months, string lastDay) =>
        Assert.Equal(DateOnly.Parse(lastDay), CertificationValidity.ValidUntil(DateOnly.Parse(issued), months));

    [Fact]
    public void A_certificate_without_a_validity_never_expires() =>
        Assert.Null(CertificationValidity.ValidUntil(new DateOnly(2026, 3, 16), null));

    [Theory]
    [InlineData("2026-03-20", 4)]
    [InlineData("2026-03-16", 0)]
    [InlineData("2026-03-15", -1)]
    [InlineData("2025-03-16", -365)]
    public void Days_remaining_count_to_the_last_valid_day(string validUntil, int expected) =>
        Assert.Equal(expected, CertificationValidity.DaysRemaining(DateOnly.Parse(validUntil), TestData.Today));

    [Theory]
    [InlineData("2026-06-30", 30, ValidityState.Valid)]
    [InlineData("2026-04-16", 30, ValidityState.Valid)]
    [InlineData("2026-04-15", 30, ValidityState.ExpiringSoon)]
    [InlineData("2026-04-16", 31, ValidityState.ExpiringSoon)]
    [InlineData("2026-03-16", 0, ValidityState.ExpiringSoon)]
    [InlineData("2026-03-17", 0, ValidityState.Valid)]
    [InlineData("2026-03-15", 30, ValidityState.Expired)]
    public void The_state_depends_on_the_days_left_and_the_renewal_window(string validUntil, int window, ValidityState expected) =>
        Assert.Equal(expected, CertificationValidity.StateOn(DateOnly.Parse(validUntil), window, TestData.Today));

    [Fact]
    public void A_certificate_that_never_expires_is_always_valid() =>
        Assert.Equal(ValidityState.Valid, CertificationValidity.StateOn(null, 365, TestData.Today));
}
