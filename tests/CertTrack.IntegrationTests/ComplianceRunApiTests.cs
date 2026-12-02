using System.Net;
using CertTrack.Application.Compliance;
using CertTrack.Application.Employees;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Records;
using CertTrack.Infrastructure.Jobs;
using CertTrack.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CertTrack.IntegrationTests;

/// <summary>Each test gets its own API, because the tests move the clock.</summary>
public class ComplianceRunApiTests
{
    /// <summary>An employee whose role requires a certificate they hold until <paramref name="daysLeft"/> days from today.</summary>
    private static async Task<(int EmployeeId, int CertificationId, int RecordId)> HolderAsync(TestApi api, int daysLeft)
    {
        var certification = await api.CreateCertificationAsync(12, 30);
        var role = await api.CreateRoleAsync(certification.Id);
        var employee = await api.NewEmployeeAsync();
        var record = await api.RecordValidUntilAsync(employee.Id, certification.Id, TestApi.Today.AddDays(daysLeft));
        await (await api.Client.PostJsonAsync($"/api/employees/{employee.Id}/roles", new AssignRoleRequest(role.Id))).ReadAsync<EmployeeDto>();
        return (employee.Id, certification.Id, record.Id);
    }

    [Fact]
    public async Task A_run_warns_about_certificates_entering_their_renewal_window()
    {
        await using var factory = new ApiFactory();
        var api = factory.Api();
        var (employeeId, certificationId, recordId) = await HolderAsync(api, 30);
        await HolderAsync(api, 31);

        var run = await api.As("officer1").RunAsync();

        Assert.Equal((RunTrigger.Manual, "officer1", 1, 0), (run.Trigger, run.RunBy, run.ExpiryWarnings, run.RecordsExpired));
        var warning = Assert.Single(factory.Events.Received<CertificationExpiring>());
        Assert.Equal(new CertificationExpiring(recordId, employeeId, certificationId, TestApi.Today.AddDays(30), 30, ApiFactory.StartTime), warning);
        Assert.True((await api.GetRecordAsync(recordId)).ExpiryWarningRaised);
    }

    [Fact]
    public async Task A_run_after_the_last_day_expires_the_certificate_and_the_employee_falls_out_of_compliance()
    {
        await using var factory = new ApiFactory();
        var api = factory.Api();
        var (employeeId, _, recordId) = await HolderAsync(api, 2);

        factory.Time.Advance(TimeSpan.FromDays(3));
        var run = await api.RunAsync();

        Assert.Equal((1, 1, 1), (run.RecordsExpired, run.EmployeesNonCompliant, run.NewlyNonCompliant));
        Assert.Equal(TestApi.Today.AddDays(3), run.RunDate);
        Assert.Equal(RecordStatus.Expired, (await api.GetRecordAsync(recordId)).Status);
        var expired = Assert.Single(factory.Events.Received<CertificationExpired>());
        Assert.Equal((recordId, employeeId, TestApi.Today.AddDays(2)), (expired.RecordId, expired.EmployeeId, expired.ValidUntil));
        var nonCompliant = Assert.Single(factory.Events.Received<EmployeeNonCompliant>());
        Assert.Equal(employeeId, nonCompliant.EmployeeId);
        Assert.Single(nonCompliant.ExpiredCertificationIds);
        Assert.Equal(ComplianceStatus.NonCompliant, (await api.GetEmployeeAsync(employeeId)).ComplianceStatus);
    }

    [Fact]
    public async Task Repeating_the_run_raises_each_event_once()
    {
        await using var factory = new ApiFactory();
        var api = factory.Api();
        await HolderAsync(api, 5);

        await api.RunAsync();
        var again = await api.RunAsync();
        factory.Time.Advance(TimeSpan.FromDays(6));
        await api.RunAsync();
        var last = await api.RunAsync();

        Assert.Equal((0, 0), (again.ExpiryWarnings, again.RecordsExpired));
        Assert.Equal((0, 0, 0), (last.ExpiryWarnings, last.RecordsExpired, last.NewlyNonCompliant));
        Assert.Single(factory.Events.Received<CertificationExpiring>());
        Assert.Single(factory.Events.Received<CertificationExpired>());
        Assert.Single(factory.Events.Received<EmployeeNonCompliant>());
    }

    [Fact]
    public async Task A_certificate_entered_close_to_its_end_and_never_warned_about_is_still_expired()
    {
        await using var factory = new ApiFactory();
        var api = factory.Api();
        var (_, _, recordId) = await HolderAsync(api, 0);

        factory.Time.Advance(TimeSpan.FromDays(1));
        var run = await api.RunAsync();

        Assert.Equal((1, 0), (run.RecordsExpired, run.ExpiryWarnings));
        Assert.False((await api.GetRecordAsync(recordId)).ExpiryWarningRaised);
    }

    [Fact]
    public async Task Renewed_revoked_and_inactive_employees_certificates_are_left_alone()
    {
        await using var factory = new ApiFactory();
        var api = factory.Api();
        var (renewedEmployee, renewedCertification, renewedRecord) = await HolderAsync(api, 3);
        await api.RecordAsync(renewedEmployee, renewedCertification, TestApi.Today);
        var (_, _, revokedRecord) = await HolderAsync(api, 3);
        await api.RevokeAsync(revokedRecord);
        var (leaver, _, leaverRecord) = await HolderAsync(api, 3);
        await api.Client.PostAsync($"/api/employees/{leaver}/deactivate", null);

        factory.Time.Advance(TimeSpan.FromDays(10));
        var run = await api.RunAsync();

        Assert.Equal((0, 0), (run.RecordsExpired, run.ExpiryWarnings));
        Assert.Equal(RecordStatus.Superseded, (await api.GetRecordAsync(renewedRecord)).Status);
        Assert.Equal(RecordStatus.Revoked, (await api.GetRecordAsync(revokedRecord)).Status);
        Assert.Equal(RecordStatus.Active, (await api.GetRecordAsync(leaverRecord)).Status);
        Assert.Equal(2, run.EmployeesAssessed);
    }

    [Fact]
    public async Task A_run_counts_employees_by_status()
    {
        await using var factory = new ApiFactory();
        var api = factory.Api();
        await HolderAsync(api, 100);
        await HolderAsync(api, 10);
        await HolderAsync(api, 10);
        var certification = await api.CreateCertificationAsync();
        await api.NewEmployeeAsync((await api.CreateRoleAsync(certification.Id)).Id);

        var run = await api.RunAsync();

        Assert.Equal((4, 1, 2, 1), (run.EmployeesAssessed, run.EmployeesCompliant, run.EmployeesExpiringSoon, run.EmployeesNonCompliant));
        Assert.Equal(0, run.NewlyNonCompliant);
    }

    [Fact]
    public async Task Runs_are_listed_newest_first_and_can_be_filtered()
    {
        await using var factory = new ApiFactory();
        var api = factory.Api();
        var first = await api.RunAsync();
        factory.Time.Advance(TimeSpan.FromDays(2));
        var second = await api.RunAsync();

        var all = await api.ListAsync<ComplianceRunDto>("/api/compliance/runs");
        var later = await api.ListAsync<ComplianceRunDto>($"/api/compliance/runs?from={TestApi.Today.AddDays(1):yyyy-MM-dd}");
        var scheduled = await api.ListAsync<ComplianceRunDto>("/api/compliance/runs?trigger=Scheduled");

        Assert.Equal([second.Id, first.Id], all.Items.Select(r => r.Id));
        Assert.Equal(second.Id, Assert.Single(later.Items).Id);
        Assert.Empty(scheduled.Items);
        Assert.Equal(first, await api.Client.GetOkAsync<ComplianceRunDto>($"/api/compliance/runs/{first.Id}"));
        await (await api.Client.GetAsync("/api/compliance/runs/999")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_enabled_job_runs_on_start_up_and_not_again_that_day()
    {
        await using var factory = new ScheduledJobApiFactory();
        var api = factory.Api();

        var startUp = await WaitForScheduledRunAsync(api);
        var sameDay = await factory.Services.GetRequiredService<DailyComplianceJob>().RunOnceAsync(CancellationToken.None);

        Assert.Equal((RunTrigger.Scheduled, "system", TestApi.Today), (startUp.Trigger, startUp.RunBy, startUp.RunDate));
        Assert.Null(sameDay);
    }

    [Fact]
    public async Task The_job_runs_once_a_day()
    {
        await using var factory = new ApiFactory();
        factory.Api();
        var job = factory.Services.GetRequiredService<DailyComplianceJob>();

        var first = await job.RunOnceAsync(CancellationToken.None);
        var sameDay = await job.RunOnceAsync(CancellationToken.None);
        factory.Time.Advance(TimeSpan.FromDays(1));
        var nextDay = await job.RunOnceAsync(CancellationToken.None);

        Assert.Equal(TestApi.Today, first!.RunDate);
        Assert.Null(sameDay);
        Assert.Equal(TestApi.Today.AddDays(1), nextDay!.RunDate);
    }

    [Fact]
    public async Task A_manual_run_does_not_stand_in_for_the_scheduled_one()
    {
        await using var factory = new ApiFactory();
        var api = factory.Api();
        await api.RunAsync();
        var job = factory.Services.GetRequiredService<DailyComplianceJob>();

        var scheduled = await job.RunOnceAsync(CancellationToken.None);

        Assert.Equal(RunTrigger.Scheduled, scheduled!.Trigger);
    }

    [Fact]
    public async Task Run_queries_are_validated()
    {
        await using var factory = new ApiFactory();
        var problem = await (await factory.Api().Client.GetAsync("/api/compliance/runs?from=2026-03-10&to=2026-03-01")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.NotEmpty(problem.FieldErrors("to"));
    }

    private static async Task<ComplianceRunDto> WaitForScheduledRunAsync(TestApi api)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var runs = await api.ListAsync<ComplianceRunDto>("/api/compliance/runs?trigger=Scheduled");
            if (runs.Items.Count > 0)
            {
                return runs.Items[0];
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("The scheduled run did not happen.");
    }
}
