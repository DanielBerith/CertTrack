using System.Net;
using System.Text;
using CertTrack.IntegrationTests.Infrastructure;

namespace CertTrack.IntegrationTests;

public class ProblemDetailsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Unknown_records_return_404_problem_details()
    {
        var problem = await (await _api.Client.GetAsync("/api/employees/424242")).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal(404, problem.GetProperty("status").GetInt32());
        Assert.Equal("Not found.", problem.GetProperty("title").GetString());
        Assert.Equal("Employee 424242 was not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Invalid_input_returns_400_with_field_errors()
    {
        var problem = await (await _api.Client.GetAsync("/api/certifications?search=" + new string('x', 101))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be at most 100 characters."], problem.FieldErrors("search"));
    }

    [Fact]
    public async Task Unreadable_bodies_and_query_values_return_400()
    {
        using var content = new StringContent("{ not json", Encoding.UTF8, "application/json");
        var body = await (await _api.Client.PostAsync("/api/departments", content)).ProblemAsync(HttpStatusCode.BadRequest);
        var query = await (await _api.Client.GetAsync("/api/records?status=Lost")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal("The request could not be read.", body.GetProperty("title").GetString());
        Assert.Equal("The request could not be read.", query.GetProperty("title").GetString());
        Assert.Contains("Lost", query.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Broken_business_rules_return_422_with_a_code()
    {
        var certification = await _api.CreateCertificationAsync();
        var employee = await _api.NewEmployeeAsync();

        var problem = await (await _api.PostRecordAsync(employee.Id, certification.Id, TestApi.Today.AddDays(5))).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("A business rule was broken.", problem.GetProperty("title").GetString());
        Assert.Equal("issue_date_in_future", problem.Code());
    }

    [Fact]
    public async Task Invalid_status_changes_return_409_with_a_code()
    {
        var certification = await _api.CreateCertificationAsync();
        var employee = await _api.NewEmployeeAsync();
        var history = await _api.RecordAsync(employee.Id, certification.Id, new DateOnly(2023, 1, 1));
        await _api.RevokeAsync(history.Id);

        var problem = await (await _api.RevokeAsync(history.Id)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("Invalid status transition.", problem.GetProperty("title").GetString());
        Assert.Equal("CertificationRecord cannot move from Revoked to Revoked.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Duplicates_return_409()
    {
        var certification = await _api.CreateCertificationAsync();

        var problem = await (await _api.PostCertificationAsync(code: certification.Code)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("Conflict.", problem.GetProperty("title").GetString());
    }
}
