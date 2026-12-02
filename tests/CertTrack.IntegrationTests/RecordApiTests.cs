using System.Net;
using CertTrack.Application.Records;
using CertTrack.Domain.Certifications;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Records;
using CertTrack.IntegrationTests.Infrastructure;

namespace CertTrack.IntegrationTests;

public class RecordApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<(int EmployeeId, int CertificationId)> RequiredCertificationAsync(int? validityMonths = 12, int? window = 30)
    {
        var certification = await _api.CreateCertificationAsync(validityMonths, window);
        var role = await _api.CreateRoleAsync(certification.Id);
        var employee = await _api.NewEmployeeAsync(role.Id);
        return (employee.Id, certification.Id);
    }

    [Fact]
    public async Task Recording_a_certificate_works_out_its_expiry_and_makes_the_employee_compliant()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();

        var response = await _api.PostRecordAsync(employeeId, certificationId, new DateOnly(2026, 1, 31), "CERT-0001");
        var record = await response.ReadAsync<RecordDto>(HttpStatusCode.Created);

        Assert.Equal($"/api/records/{record.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(new DateOnly(2027, 1, 30), record.ValidUntil);
        Assert.Equal(320, record.DaysRemaining);
        Assert.Equal(ValidityState.Valid, record.Validity);
        Assert.Equal(RecordStatus.Active, record.Status);
        Assert.Equal("hr1", record.RecordedBy);
        Assert.Equal([RecordStatus.Expired, RecordStatus.Superseded, RecordStatus.Revoked], record.AllowedTransitions);
        Assert.Equal(ComplianceStatus.Compliant, (await _api.GetEmployeeAsync(employeeId)).ComplianceStatus);
    }

    [Fact]
    public async Task A_certificate_close_to_its_end_shows_as_expiring_soon()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();

        var record = await _api.RecordValidUntilAsync(employeeId, certificationId, TestApi.Today.AddDays(12));

        Assert.Equal(ValidityState.ExpiringSoon, record.Validity);
        Assert.Equal(12, record.DaysRemaining);
        Assert.Equal(ComplianceStatus.ExpiringSoon, (await _api.GetEmployeeAsync(employeeId)).ComplianceStatus);
    }

    [Fact]
    public async Task A_certificate_that_already_ended_is_kept_as_expired_history()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();

        var record = await _api.RecordAsync(employeeId, certificationId, new DateOnly(2024, 2, 1));

        Assert.Equal(RecordStatus.Expired, record.Status);
        Assert.Equal(ValidityState.Expired, record.Validity);
        Assert.Equal(ComplianceStatus.NonCompliant, (await _api.GetEmployeeAsync(employeeId)).ComplianceStatus);
    }

    [Fact]
    public async Task A_certificate_that_never_expires_has_no_end()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync(null, null);

        var record = await _api.RecordAsync(employeeId, certificationId, new DateOnly(2015, 6, 1));

        Assert.Null(record.ValidUntil);
        Assert.Null(record.DaysRemaining);
        Assert.Equal(ValidityState.Valid, record.Validity);
    }

    [Fact]
    public async Task A_renewal_supersedes_the_previous_certificate()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();
        var old = await _api.RecordValidUntilAsync(employeeId, certificationId, TestApi.Today.AddDays(10));

        var renewal = await _api.RecordAsync(employeeId, certificationId, TestApi.Today.AddDays(-1));
        var previous = await _api.GetRecordAsync(old.Id);

        Assert.Equal(RecordStatus.Active, renewal.Status);
        Assert.Equal(RecordStatus.Superseded, previous.Status);
        Assert.Equal(TestApi.Today, previous.SupersededOn);
        Assert.Null(previous.Validity);
        Assert.Equal(ComplianceStatus.Compliant, (await _api.GetEmployeeAsync(employeeId)).ComplianceStatus);
    }

    [Fact]
    public async Task Revoking_a_renewal_brings_back_the_previous_certificate()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();
        var old = await _api.RecordValidUntilAsync(employeeId, certificationId, TestApi.Today.AddDays(10));
        var renewal = await _api.RecordAsync(employeeId, certificationId, TestApi.Today);

        var revoked = await (await _api.As("hr2").RevokeAsync(renewal.Id, "Scanned the wrong certificate")).ReadAsync<RecordDto>();
        var restored = await _api.GetRecordAsync(old.Id);

        Assert.Equal(RecordStatus.Revoked, revoked.Status);
        Assert.Equal(("hr2", "Scanned the wrong certificate", TestApi.Today), (revoked.RevokedBy, revoked.RevocationReason, DateOnly.FromDateTime(revoked.RevokedAt!.Value.UtcDateTime)));
        Assert.Equal(RecordStatus.Active, restored.Status);
        Assert.Equal(ComplianceStatus.ExpiringSoon, (await _api.GetEmployeeAsync(employeeId)).ComplianceStatus);
    }

    [Fact]
    public async Task Revoking_the_only_certificate_makes_the_employee_non_compliant()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();
        var record = await _api.RecordAsync(employeeId, certificationId, TestApi.Today);

        await (await _api.RevokeAsync(record.Id)).ReadAsync<RecordDto>();

        var compliance = await _api.ComplianceAsync(employeeId);
        Assert.Equal(ComplianceStatus.NonCompliant, compliance.Status);
        Assert.Single(compliance.Missing);
    }

    [Fact]
    public async Task A_revoked_certificate_cannot_be_revoked_again_and_needs_a_reason()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();
        var record = await _api.RecordAsync(employeeId, certificationId, TestApi.Today);

        var noReason = await (await _api.RevokeAsync(record.Id, " ")).ProblemAsync(HttpStatusCode.BadRequest);
        await (await _api.RevokeAsync(record.Id)).ReadAsync<RecordDto>();
        var again = await (await _api.RevokeAsync(record.Id)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal(["Required."], noReason.FieldErrors("reason"));
        Assert.Equal("invalid_status_transition", again.Code());
    }

    [Fact]
    public async Task The_same_certificate_cannot_be_recorded_twice()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();
        await _api.RecordAsync(employeeId, certificationId, new DateOnly(2026, 2, 1), "DUP-0001");

        var sameDay = await (await _api.PostRecordAsync(employeeId, certificationId, new DateOnly(2026, 2, 1))).ProblemAsync(HttpStatusCode.Conflict);
        var sameNumber = await (await _api.PostRecordAsync(employeeId, certificationId, new DateOnly(2026, 2, 2), "DUP-0001")).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Contains("issued on 2026-02-01", sameDay.GetProperty("detail").GetString());
        Assert.Contains("Certificate number DUP-0001 is already recorded", sameNumber.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_revoked_certificate_can_be_recorded_again_on_the_same_day()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();
        var record = await _api.RecordAsync(employeeId, certificationId, new DateOnly(2026, 2, 1));
        await _api.RevokeAsync(record.Id);

        var again = await _api.RecordAsync(employeeId, certificationId, new DateOnly(2026, 2, 1));

        Assert.Equal(RecordStatus.Active, again.Status);
    }

    [Fact]
    public async Task Future_issue_dates_and_retired_certifications_are_refused()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();
        var retired = await _api.CreateCertificationAsync();
        await _api.Client.PostAsync($"/api/certifications/{retired.Id}/retire", null);

        var future = await (await _api.PostRecordAsync(employeeId, certificationId, TestApi.Today.AddDays(1))).ProblemAsync(HttpStatusCode.UnprocessableEntity);
        var retiredProblem = await (await _api.PostRecordAsync(employeeId, retired.Id, TestApi.Today)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("issue_date_in_future", future.Code());
        Assert.Equal("certification_retired", retiredProblem.Code());
    }

    [Fact]
    public async Task A_certificate_not_required_by_any_role_can_still_be_held()
    {
        var employee = await _api.NewEmployeeAsync();
        var extra = await _api.CreateCertificationAsync();

        var record = await _api.RecordAsync(employee.Id, extra.Id, TestApi.Today);

        Assert.Equal(RecordStatus.Active, record.Status);
        Assert.Equal(ComplianceStatus.Compliant, (await _api.GetEmployeeAsync(employee.Id)).ComplianceStatus);
    }

    [Fact]
    public async Task Records_can_be_filtered_and_are_listed_soonest_ending_first()
    {
        var (employeeId, certificationId) = await RequiredCertificationAsync();
        var permanent = await _api.CreateCertificationAsync(null, null);
        var later = await _api.RecordAsync(employeeId, certificationId, new DateOnly(2026, 3, 1));
        var never = await _api.RecordAsync(employeeId, permanent.Id, new DateOnly(2020, 1, 1));
        var history = await _api.RecordAsync(employeeId, certificationId, new DateOnly(2024, 1, 1));

        var all = await _api.ListAsync<RecordDto>($"/api/records?employeeId={employeeId}");
        var expired = await _api.ListAsync<RecordDto>($"/api/records?employeeId={employeeId}&status=Expired");
        var window = await _api.ListAsync<RecordDto>($"/api/records?employeeId={employeeId}&validUntilFrom=2027-01-01&validUntilTo=2027-12-31");
        var byCertification = await _api.ListAsync<RecordDto>($"/api/records?employeeId={employeeId}&certificationId={permanent.Id}");

        Assert.Equal([history.Id, later.Id, never.Id], all.Items.Select(r => r.Id));
        Assert.Equal(history.Id, Assert.Single(expired.Items).Id);
        Assert.Equal(later.Id, Assert.Single(window.Items).Id);
        Assert.Equal(never.Id, Assert.Single(byCertification.Items).Id);
    }

    [Fact]
    public async Task Unknown_employees_certifications_and_records_are_reported()
    {
        var certification = await _api.CreateCertificationAsync();
        var employee = await _api.NewEmployeeAsync();

        await (await _api.PostRecordAsync(999_999, certification.Id, TestApi.Today)).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.PostRecordAsync(employee.Id, 999_999, TestApi.Today)).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.Client.GetAsync("/api/records/999999")).ProblemAsync(HttpStatusCode.NotFound);
        await (await _api.RevokeAsync(999_999)).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Record_requests_are_validated()
    {
        var create = await (await _api.Client.PostJsonAsync("/api/records", new CreateRecordRequest(null, null, new DateOnly(1990, 1, 1), null))).ProblemAsync(HttpStatusCode.BadRequest);
        var query = await (await _api.Client.GetAsync("/api/records?validUntilFrom=2027-01-01&validUntilTo=2026-01-01")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Required."], create.FieldErrors("employeeId"));
        Assert.Equal(["Required."], create.FieldErrors("certificationId"));
        Assert.Equal(["Must be between 2000-01-01 and 2100-12-31."], create.FieldErrors("issueDate"));
        Assert.NotEmpty(query.FieldErrors("validUntilTo"));
    }
}
