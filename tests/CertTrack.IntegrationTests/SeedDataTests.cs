using CertTrack.Application.Certifications;
using CertTrack.Application.Common;
using CertTrack.Application.Compliance;
using CertTrack.Application.Employees;
using CertTrack.Application.Records;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Records;
using CertTrack.IntegrationTests.Infrastructure;

namespace CertTrack.IntegrationTests;

/// <summary>The sample data is entered 30 days back, then today's scheduled run follows.</summary>
public class SeedDataTests(SeededApiFactory factory) : IClassFixture<SeededApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<Dictionary<string, EmployeeDto>> EmployeesAsync() =>
        (await _api.ListAsync<EmployeeDto>("/api/employees?pageSize=100")).Items.ToDictionary(e => e.EmployeeNumber);

    private async Task<List<RecordDto>> RecordsAsync() =>
        (await _api.ListAsync<RecordDto>("/api/records?pageSize=100")).Items.ToList();

    [Fact]
    public async Task Todays_scheduled_run_expired_one_certificate_and_warned_about_two()
    {
        var run = Assert.Single((await _api.ListAsync<ComplianceRunDto>("/api/compliance/runs")).Items);

        Assert.Equal((RunTrigger.Scheduled, "system", TestApi.Today), (run.Trigger, run.RunBy, run.RunDate));
        Assert.Equal((1, 2), (run.RecordsExpired, run.ExpiryWarnings));
        Assert.Equal((9, 5, 2, 2, 1), (run.EmployeesAssessed, run.EmployeesCompliant, run.EmployeesExpiringSoon, run.EmployeesNonCompliant, run.NewlyNonCompliant));
    }

    [Fact]
    public async Task Every_compliance_status_is_present()
    {
        var employees = await EmployeesAsync();

        Assert.Equal(10, employees.Count);
        Assert.Equal(
            ["E001", "E005", "E006", "E007", "E010"],
            employees.Values.Where(e => e.ComplianceStatus == ComplianceStatus.Compliant).Select(e => e.EmployeeNumber).Order());
        Assert.Equal(["E002", "E009"], employees.Values.Where(e => e.ComplianceStatus == ComplianceStatus.ExpiringSoon).Select(e => e.EmployeeNumber).Order());
        Assert.Equal(["E003", "E004"], employees.Values.Where(e => e.ComplianceStatus == ComplianceStatus.NonCompliant).Select(e => e.EmployeeNumber).Order());
        Assert.False(employees["E008"].IsActive);
        Assert.Empty(employees["E010"].Roles);
        Assert.Equal(["WARDEN", "WH-OPERATOR"], employees["E003"].Roles.Select(r => r.Code));
    }

    [Fact]
    public async Task The_gaps_are_a_missing_an_expired_and_two_expiring_certificates()
    {
        var gaps = await _api.ListAsync<ComplianceGapDto>("/api/compliance/gaps");

        Assert.Equal(
            [("E004", "HAZMAT", RequirementState.Missing), ("E003", "FIRST-AID", RequirementState.Expired), ("E002", "FORKLIFT", RequirementState.ExpiringSoon), ("E009", "FIRST-AID", RequirementState.ExpiringSoon)],
            gaps.Items.Select(g => (g.EmployeeNumber, g.CertificationCode, g.State)));
        Assert.Equal(["WARDEN", "WH-OPERATOR"], gaps.Items[1].RequiredByRoles);
    }

    [Fact]
    public async Task The_report_covers_every_department_and_role()
    {
        var report = await _api.Client.GetOkAsync<ComplianceReportDto>("/api/compliance/report");

        Assert.Equal(new ComplianceTallyDto(9, 5, 2, 2, 77.8m), report.Totals);
        Assert.Equal(["ADM", "LAB", "OPS", "WH"], report.Departments.Select(d => d.Code));
        Assert.Equal(66.7m, report.Departments.Single(d => d.Code == "WH").Totals.CompliancePercent);
        Assert.Equal(["LAB-TECH", "OFFICE", "WARDEN", "WH-OPERATOR"], report.Roles.Select(r => r.Code));
        var firstAid = report.Roles.Single(r => r.Code == "WH-OPERATOR").Requirements.Single(q => q.Code == "FIRST-AID");
        Assert.Equal((2, 1, 1, 0), (firstAid.Valid, firstAid.ExpiringSoon, firstAid.Expired, firstAid.Missing));
    }

    [Fact]
    public async Task The_history_shows_a_renewal_a_revoked_renewal_and_expired_certificates()
    {
        var records = await RecordsAsync();

        Assert.Equal(25, records.Count);
        Assert.Equal(("E005", "HAZMAT"), Single(records, RecordStatus.Superseded));
        Assert.Equal(("E007", "FIRE-WARDEN"), Single(records, RecordStatus.Revoked));
        Assert.Equal(
            [("E003", "FIRST-AID"), ("E008", "LEGACY-SAFETY"), ("E009", "FORKLIFT")],
            records.Where(r => r.Status == RecordStatus.Expired).Select(r => (r.EmployeeNumber, r.CertificationCode)).Order());
        Assert.Equal("Entered for the wrong employee", records.Single(r => r.Status == RecordStatus.Revoked).RevocationReason);
        Assert.Equal(2, records.Count(r => r.ExpiryWarningRaised));
    }

    [Fact]
    public async Task The_catalogue_has_a_retired_certification_and_one_that_never_expires()
    {
        var certifications = (await _api.ListAsync<CertificationDto>("/api/certifications")).Items;

        Assert.Equal(6, certifications.Count);
        Assert.Equal("LEGACY-SAFETY", Assert.Single(certifications, c => !c.IsActive).Code);
        Assert.Equal("INDUCTION", Assert.Single(certifications, c => c.ValidityMonths is null).Code);
        Assert.Equal(3, certifications.Single(c => c.Code == "INDUCTION").RequiredByRoles);
    }

    [Fact]
    public async Task The_seeding_raised_the_events_of_each_kind()
    {
        Assert.Single(factory.Events.Received<CertificationExpired>());
        Assert.Equal(2, factory.Events.Received<CertificationExpiring>().Count);
        Assert.Equal(2, factory.Events.Received<EmployeeNonCompliant>().Count);
        var employees = await EmployeesAsync();
        Assert.Equal(
            [employees["E003"].Id, employees["E004"].Id],
            factory.Events.Received<EmployeeNonCompliant>().Select(e => e.EmployeeId).Order());
    }

    [Fact]
    public async Task Certificates_were_recorded_in_the_past_by_hr()
    {
        var records = await RecordsAsync();

        Assert.All(records, r => Assert.Equal(ApiFactory.StartTime.AddDays(-30), r.RecordedAt));
        Assert.Equal(["hr1"], records.Select(r => r.RecordedBy).Distinct());
    }

    private static (string, string) Single(IEnumerable<RecordDto> records, RecordStatus status)
    {
        var record = Assert.Single(records, r => r.Status == status);
        return (record.EmployeeNumber, record.CertificationCode);
    }
}
