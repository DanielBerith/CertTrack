using CertTrack.Application.Certifications;
using CertTrack.Application.Common;
using CertTrack.Application.Compliance;
using CertTrack.Application.Departments;
using CertTrack.Application.Employees;
using CertTrack.Application.Records;
using CertTrack.Application.Roles;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Records;

namespace CertTrack.UnitTests.Application;

public class RequestValidatorTests
{
    private static readonly DateOnly Today = TestData.Today;

    private static string[] Errors(ValidationResult result, string field) =>
        result.Errors.TryGetValue(field, out var errors) ? errors : [];

    [Fact]
    public void A_complete_department_is_valid()
    {
        Assert.True(DepartmentService.Validate(new CreateDepartmentRequest("WH", "Warehouse")).IsValid);
        Assert.True(DepartmentService.Validate(new RenameDepartmentRequest("Main warehouse")).IsValid);
    }

    [Fact]
    public void A_department_needs_a_code_of_letters_digits_and_dashes()
    {
        var result = DepartmentService.Validate(new CreateDepartmentRequest("W H", null));

        Assert.Equal(["Can only contain letters, digits and dashes."], Errors(result, "code"));
        Assert.Equal(["Required."], Errors(result, "name"));
    }

    [Fact]
    public void A_certification_may_leave_out_the_validity_and_window()
    {
        Assert.True(CertificationService.Validate(new CreateCertificationRequest("INDUCTION", "Induction", null, null)).IsValid);
        Assert.True(CertificationService.Validate(new UpdateCertificationRequest("Induction", 12, 30)).IsValid);
    }

    [Fact]
    public void A_certification_validity_and_window_have_limits()
    {
        var result = CertificationService.Validate(new CreateCertificationRequest("CERT", "Name", 121, 366));

        Assert.Equal(["Must be between 1 and 120."], Errors(result, "validityMonths"));
        Assert.Equal(["Must be between 0 and 365."], Errors(result, "renewalWindowDays"));
    }

    [Fact]
    public void A_code_longer_than_30_characters_is_refused() =>
        Assert.NotEmpty(Errors(CertificationService.Validate(new CreateCertificationRequest(new string('A', 31), "Name", 12, 30)), "code"));

    [Fact]
    public void A_role_lists_each_certification_once_by_positive_id()
    {
        Assert.True(RoleService.Validate(new CreateRoleRequest("OFFICE", "Office staff", null, [1, 2])).IsValid);
        Assert.Equal(["Must not repeat an item."], Errors(RoleService.Validate(new CreateRoleRequest("OFFICE", "Office", null, [1, 1])), "certificationIds"));
        Assert.Equal(["Must contain positive numbers."], Errors(RoleService.Validate(new CreateRoleRequest("OFFICE", "Office", null, [0])), "certificationIds"));
    }

    [Fact]
    public void A_role_requires_at_most_50_certifications()
    {
        var result = RoleService.Validate(new CreateRoleRequest("OFFICE", "Office", null, Enumerable.Range(1, 51).ToList()));

        Assert.Equal(["Can have at most 50 items."], Errors(result, "certificationIds"));
    }

    [Fact]
    public void Role_requests_check_their_fields()
    {
        Assert.Equal(["Must be at most 500 characters."], Errors(RoleService.Validate(new UpdateRoleRequest("Name", new string('x', 501))), "description"));
        Assert.Equal(["Required."], Errors(RoleService.Validate(new AddRequirementRequest(null)), "certificationId"));
        Assert.Equal(["Must be a positive number."], Errors(RoleService.Validate(new RoleQuery(CertificationId: -1)), "certificationId"));
    }

    [Fact]
    public void A_complete_employee_is_valid()
    {
        var result = EmployeeService.Validate(new CreateEmployeeRequest("E-100", "Employee 100", "employee100@example.com", 1, [1, 2]));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void An_employee_needs_a_valid_email_and_a_department()
    {
        var result = EmployeeService.Validate(new CreateEmployeeRequest("E 100", "", "not-an-email", null, null));

        Assert.Equal(["Can only contain letters, digits and dashes."], Errors(result, "employeeNumber"));
        Assert.Equal(["Required."], Errors(result, "displayName"));
        Assert.Equal(["Must be a valid email address."], Errors(result, "email"));
        Assert.Equal(["Required."], Errors(result, "departmentId"));
    }

    [Fact]
    public void An_employee_has_at_most_10_roles_when_created() =>
        Assert.Equal(["Can have at most 10 items."], Errors(EmployeeService.Validate(new CreateEmployeeRequest("E1", "Employee", "employee1@example.com", 1, Enumerable.Range(1, 11).ToList())), "roleIds"));

    [Fact]
    public void Employee_updates_role_requests_and_queries_check_their_fields()
    {
        Assert.Equal(["Must be a valid email address."], Errors(EmployeeService.Validate(new UpdateEmployeeRequest("Employee", "a@b", 1)), "email"));
        Assert.Equal(["Required."], Errors(EmployeeService.Validate(new AssignRoleRequest(null)), "roleId"));
        Assert.NotEmpty(Errors(EmployeeService.Validate(new EmployeeQuery(ComplianceStatus: (ComplianceStatus)9)), "complianceStatus"));
        Assert.NotEmpty(Errors(EmployeeService.Validate(new EmployeeQuery(PageSize: 101)), "pageSize"));
    }

    [Fact]
    public void A_record_needs_an_employee_a_certification_and_an_issue_date()
    {
        var result = RecordService.Validate(new CreateRecordRequest(null, 0, null, new string('9', 51)));

        Assert.Equal(["Required."], Errors(result, "employeeId"));
        Assert.Equal(["Must be a positive number."], Errors(result, "certificationId"));
        Assert.Equal(["Required."], Errors(result, "issueDate"));
        Assert.Equal(["Must be at most 50 characters."], Errors(result, "certificateNumber"));
    }

    [Fact]
    public void An_issue_date_before_2000_is_refused() =>
        Assert.Equal(["Must be between 2000-01-01 and 2100-12-31."], Errors(RecordService.Validate(new CreateRecordRequest(1, 1, new DateOnly(1999, 12, 31), null)), "issueDate"));

    [Fact]
    public void Revoking_needs_a_reason() =>
        Assert.Equal(["Required."], Errors(RecordService.Validate(new RevokeRecordRequest("  ")), "reason"));

    [Fact]
    public void A_record_query_needs_a_date_range_in_order()
    {
        var result = RecordService.Validate(new RecordQuery(ValidUntilFrom: Today, ValidUntilTo: Today.AddDays(-1), Status: (RecordStatus)7));

        Assert.NotEmpty(Errors(result, "validUntilTo"));
        Assert.NotEmpty(Errors(result, "status"));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(365, true)]
    [InlineData(366, false)]
    [InlineData(-1, false)]
    public void Compliance_can_be_looked_at_from_today_up_to_a_year_ahead(int days, bool valid)
    {
        var result = ComplianceService.Validate(new ComplianceQuery(Today.AddDays(days)), Today);

        Assert.Equal(valid, result.IsValid);
        if (!valid)
        {
            Assert.Equal(["Must be between today (2026-03-16) and 2027-03-16."], Errors(result, "asOf"));
        }
    }

    [Fact]
    public void Report_and_gap_queries_check_their_filters()
    {
        Assert.True(ComplianceService.Validate(new ReportQuery(null, 1, 2), Today).IsValid);
        Assert.NotEmpty(Errors(ComplianceService.Validate(new ReportQuery(null, 0, null), Today), "departmentId"));
        Assert.True(ComplianceService.Validate(new GapQuery(State: RequirementState.Missing), Today).IsValid);
        Assert.NotEmpty(Errors(ComplianceService.Validate(new GapQuery(CertificationId: -2), Today), "certificationId"));
    }

    [Fact]
    public void Valid_requirements_are_not_gaps() =>
        Assert.Equal(["Must be Missing, Expired or ExpiringSoon."], Errors(ComplianceService.Validate(new GapQuery(State: RequirementState.Valid), Today), "state"));

    [Fact]
    public void Run_queries_check_their_dates_and_trigger()
    {
        var result = ComplianceRunService.Validate(new ComplianceRunQuery(Today, Today.AddDays(-1), (RunTrigger)5));

        Assert.NotEmpty(Errors(result, "to"));
        Assert.NotEmpty(Errors(result, "trigger"));
        Assert.True(ComplianceRunService.Validate(new ComplianceRunQuery(Today, Today, RunTrigger.Manual)).IsValid);
    }
}
