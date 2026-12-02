using CertTrack.Domain.Compliance;
using static CertTrack.UnitTests.TestData;

namespace CertTrack.UnitTests.Domain;

public class ComplianceCalculatorTests
{
    private static readonly DateOnly LongAgo = new(2024, 1, 1);

    [Fact]
    public void Someone_with_no_requirements_is_compliant()
    {
        var compliance = ComplianceCalculator.Assess([], [Snapshot(1, 1, LongAgo, null)], Today);

        Assert.Equal(ComplianceStatus.Compliant, compliance.Status);
        Assert.Empty(compliance.Requirements);
        Assert.Equal(Today, compliance.AsOf);
    }

    [Fact]
    public void Holding_every_required_certification_is_compliant()
    {
        var compliance = ComplianceCalculator.Assess(
            [Required(1), Required(2)],
            [Snapshot(10, 1, LongAgo, null), Snapshot(11, 2, LongAgo, Today.AddDays(200))],
            Today);

        Assert.Equal(ComplianceStatus.Compliant, compliance.Status);
        Assert.Equal(
            [
                new RequirementResult(1, RequirementState.Valid, 10, null, null),
                new RequirementResult(2, RequirementState.Valid, 11, Today.AddDays(200), 200),
            ],
            compliance.Requirements);
    }

    [Fact]
    public void A_missing_certification_makes_the_employee_non_compliant()
    {
        var compliance = ComplianceCalculator.Assess([Required(1), Required(2)], [Snapshot(10, 1, LongAgo, null)], Today);

        Assert.Equal(ComplianceStatus.NonCompliant, compliance.Status);
        Assert.Equal([2], compliance.Missing);
        Assert.Empty(compliance.Expired);
        Assert.Equal(new RequirementResult(2, RequirementState.Missing, null, null, null), compliance.Requirements[1]);
    }

    [Fact]
    public void An_expired_certification_makes_the_employee_non_compliant()
    {
        var compliance = ComplianceCalculator.Assess([Required(1)], [Snapshot(10, 1, LongAgo, Today.AddDays(-1))], Today);

        Assert.Equal(ComplianceStatus.NonCompliant, compliance.Status);
        Assert.Equal([1], compliance.Expired);
        Assert.Equal(-1, compliance.Requirements[0].DaysRemaining);
    }

    [Fact]
    public void A_certificate_inside_its_renewal_window_makes_the_employee_expiring_soon()
    {
        var compliance = ComplianceCalculator.Assess(
            [Required(1, renewalWindowDays: 45), Required(2)],
            [Snapshot(10, 1, LongAgo, Today.AddDays(45)), Snapshot(11, 2, LongAgo, null)],
            Today);

        Assert.Equal(ComplianceStatus.ExpiringSoon, compliance.Status);
        Assert.Equal([1], compliance.ExpiringSoon);
    }

    [Fact]
    public void Non_compliance_outweighs_expiring_soon()
    {
        var compliance = ComplianceCalculator.Assess(
            [Required(1), Required(2)],
            [Snapshot(10, 1, LongAgo, Today.AddDays(5))],
            Today);

        Assert.Equal(ComplianceStatus.NonCompliant, compliance.Status);
        Assert.Equal([1], compliance.ExpiringSoon);
        Assert.Equal([2], compliance.Missing);
    }

    [Fact]
    public void A_revoked_certificate_does_not_count()
    {
        var compliance = ComplianceCalculator.Assess([Required(1)], [Snapshot(10, 1, LongAgo, null, revoked: true)], Today);

        Assert.Equal([1], compliance.Missing);
    }

    [Fact]
    public void A_certificate_issued_after_the_assessment_date_does_not_count()
    {
        var compliance = ComplianceCalculator.Assess([Required(1)], [Snapshot(10, 1, Today.AddDays(1), Today.AddYears(1))], Today);

        Assert.Equal([1], compliance.Missing);
    }

    [Fact]
    public void The_best_certificate_counts_when_there_are_several()
    {
        var compliance = ComplianceCalculator.Assess(
            [Required(1)],
            [Snapshot(10, 1, LongAgo, Today.AddDays(-30)), Snapshot(11, 1, LongAgo, Today.AddDays(300)), Snapshot(12, 1, LongAgo, Today.AddDays(10))],
            Today);

        Assert.Equal(ComplianceStatus.Compliant, compliance.Status);
        Assert.Equal(11, compliance.Requirements[0].RecordId);
    }

    [Fact]
    public void A_certificate_that_never_expires_is_the_best()
    {
        var best = ComplianceCalculator.Best([Snapshot(10, 1, LongAgo, Today.AddYears(5)), Snapshot(11, 1, LongAgo, null)]);

        Assert.Equal(11, best!.RecordId);
    }

    [Fact]
    public void Between_equal_certificates_the_latest_issue_is_the_best()
    {
        var best = ComplianceCalculator.Best([Snapshot(10, 1, LongAgo, Today), Snapshot(11, 1, LongAgo.AddDays(5), Today)]);

        Assert.Equal(11, best!.RecordId);
    }

    [Fact]
    public void A_certification_required_by_two_roles_is_assessed_once()
    {
        var compliance = ComplianceCalculator.Assess([Required(1), Required(1)], [], Today);

        Assert.Single(compliance.Requirements);
    }

    [Fact]
    public void Looking_ahead_shows_who_will_fall_out_of_compliance()
    {
        var records = new[] { Snapshot(10, 1, LongAgo, Today.AddDays(40)) };

        Assert.Equal(ComplianceStatus.Compliant, ComplianceCalculator.Assess([Required(1)], records, Today).Status);
        Assert.Equal(ComplianceStatus.ExpiringSoon, ComplianceCalculator.Assess([Required(1)], records, Today.AddDays(10)).Status);
        Assert.Equal(ComplianceStatus.NonCompliant, ComplianceCalculator.Assess([Required(1)], records, Today.AddDays(41)).Status);
    }

    [Theory]
    [InlineData(new RequirementState[0], ComplianceStatus.Compliant)]
    [InlineData(new[] { RequirementState.Valid, RequirementState.Valid }, ComplianceStatus.Compliant)]
    [InlineData(new[] { RequirementState.Valid, RequirementState.ExpiringSoon }, ComplianceStatus.ExpiringSoon)]
    [InlineData(new[] { RequirementState.ExpiringSoon, RequirementState.Expired }, ComplianceStatus.NonCompliant)]
    [InlineData(new[] { RequirementState.Missing }, ComplianceStatus.NonCompliant)]
    public void The_overall_status_is_the_worst_requirement(RequirementState[] states, ComplianceStatus expected)
    {
        var results = states.Select((state, i) => new RequirementResult(i, state, null, null, null));

        Assert.Equal(expected, ComplianceCalculator.Overall(results));
    }
}
