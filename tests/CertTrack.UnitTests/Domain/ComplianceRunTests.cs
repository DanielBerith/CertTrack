using CertTrack.Domain.Common;
using CertTrack.Domain.Compliance;

namespace CertTrack.UnitTests.Domain;

public class ComplianceRunTests
{
    [Fact]
    public void A_run_keeps_its_summary()
    {
        var summary = new ComplianceRunSummary(2, 3, new ComplianceTally(10, 6, 2, 2), 1);

        var run = new ComplianceRun(TestData.Today, RunTrigger.Scheduled, "system", summary, TestData.Now);

        Assert.Equal(TestData.Today, run.RunDate);
        Assert.Equal(RunTrigger.Scheduled, run.Trigger);
        Assert.Equal("system", run.RunBy);
        Assert.Equal(TestData.Now, run.RanAt);
        Assert.Equal((2, 3, 10, 6, 2, 2, 1), (run.RecordsExpired, run.ExpiryWarnings, run.EmployeesAssessed, run.EmployeesCompliant, run.EmployeesExpiringSoon, run.EmployeesNonCompliant, run.NewlyNonCompliant));
    }

    [Fact]
    public void A_run_needs_to_know_who_started_it()
    {
        var summary = new ComplianceRunSummary(0, 0, ComplianceTally.Empty, 0);

        Assert.Throws<BusinessRuleException>(() => new ComplianceRun(TestData.Today, RunTrigger.Manual, " ", summary, TestData.Now));
    }
}
