using CertTrack.Domain.Common;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Employees;

namespace CertTrack.UnitTests.Domain;

public class EmployeeTests
{
    private static EmployeeCompliance Compliance(ComplianceStatus status, params RequirementResult[] requirements) =>
        new(TestData.Today, status, requirements);

    private static RequirementResult Missing(int certificationId) => new(certificationId, RequirementState.Missing, null, null, null);

    private static RequirementResult Expired(int certificationId) =>
        new(certificationId, RequirementState.Expired, 7, TestData.Today.AddDays(-3), -3);

    [Fact]
    public void A_new_employee_is_active_and_not_yet_assessed()
    {
        var employee = new Employee(" e-001 ", " Employee 001 ", " Employee001@Example.com ", TestData.Warehouse, TestData.Now);

        Assert.Equal("E-001", employee.EmployeeNumber);
        Assert.Equal("Employee 001", employee.DisplayName);
        Assert.Equal("employee001@example.com", employee.Email);
        Assert.True(employee.IsActive);
        Assert.Null(employee.ComplianceStatus);
        Assert.Empty(employee.Roles);
    }

    [Fact]
    public void Roles_are_assigned_with_the_day_they_start()
    {
        var employee = TestData.Employee(1, TestData.Warehouse, 3);
        employee.AssignRole(5, TestData.Today.AddDays(1));

        Assert.Equal([3, 5], employee.RoleIds);
        Assert.Equal(new EmployeeRole(5, TestData.Today.AddDays(1)), employee.Roles[1]);
    }

    [Fact]
    public void A_role_is_assigned_only_once()
    {
        var employee = TestData.Employee(1, TestData.Warehouse, 3);

        var error = Assert.Throws<BusinessRuleException>(() => employee.AssignRole(3, TestData.Today));

        Assert.Equal("role_already_assigned", error.Code);
        Assert.Equal("Employee E001 already has role 3.", error.Message);
    }

    [Fact]
    public void An_employee_has_at_most_10_roles()
    {
        var employee = TestData.Employee(1, TestData.Warehouse, Enumerable.Range(1, Employee.MaxRoles).ToArray());

        var error = Assert.Throws<BusinessRuleException>(() => employee.AssignRole(11, TestData.Today));

        Assert.Equal("too_many_roles", error.Code);
    }

    [Fact]
    public void A_role_can_be_removed_but_only_if_assigned()
    {
        var employee = TestData.Employee(1, TestData.Warehouse, 3, 4);

        employee.RemoveRole(3);

        Assert.Equal([4], employee.RoleIds);
        Assert.Equal("role_not_assigned", Assert.Throws<BusinessRuleException>(() => employee.RemoveRole(3)).Code);
    }

    [Fact]
    public void An_inactive_employee_cannot_be_given_a_role()
    {
        var employee = TestData.Employee();
        employee.Deactivate();

        var error = Assert.Throws<BusinessRuleException>(() => employee.AssignRole(1, TestData.Today));

        Assert.Equal("employee_inactive", error.Code);
    }

    [Fact]
    public void Deactivating_clears_the_compliance_status_and_activating_restores_the_employee()
    {
        var employee = TestData.Employee();
        employee.RecordCompliance(Compliance(ComplianceStatus.Compliant), TestData.Now);

        employee.Deactivate();
        Assert.False(employee.IsActive);
        Assert.Null(employee.ComplianceStatus);
        Assert.Null(employee.ComplianceChangedOn);

        employee.Activate();
        Assert.True(employee.IsActive);
    }

    [Fact]
    public void Deactivating_or_activating_twice_is_refused()
    {
        var employee = TestData.Employee();

        Assert.Equal("employee_already_active", Assert.Throws<BusinessRuleException>(employee.Activate).Code);
        employee.Deactivate();
        Assert.Equal("employee_already_inactive", Assert.Throws<BusinessRuleException>(employee.Deactivate).Code);
    }

    [Fact]
    public void Becoming_non_compliant_raises_an_event_with_what_is_missing_and_expired()
    {
        var employee = TestData.Employee(4, TestData.Laboratory);
        employee.RecordCompliance(Compliance(ComplianceStatus.Compliant), TestData.Now);

        var raised = employee.RecordCompliance(Compliance(ComplianceStatus.NonCompliant, Missing(2), Expired(5)), TestData.Now);

        Assert.True(raised);
        Assert.Equal(ComplianceStatus.NonCompliant, employee.ComplianceStatus);
        Assert.Equal(TestData.Today, employee.ComplianceChangedOn);
        var nonCompliant = TestData.SingleEvent<EmployeeNonCompliant>(employee);
        Assert.Equal(4, nonCompliant.EmployeeId);
        Assert.Equal(TestData.Laboratory, nonCompliant.DepartmentId);
        Assert.Equal([2], nonCompliant.MissingCertificationIds);
        Assert.Equal([5], nonCompliant.ExpiredCertificationIds);
        Assert.Equal(TestData.Now, nonCompliant.OccurredAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ComplianceStatus.ExpiringSoon)]
    public void The_event_is_raised_from_any_other_status(ComplianceStatus? previous)
    {
        var employee = TestData.Employee();
        if (previous is { } status)
        {
            employee.RecordCompliance(Compliance(status), TestData.Now);
        }

        Assert.True(employee.RecordCompliance(Compliance(ComplianceStatus.NonCompliant, Missing(1)), TestData.Now));
    }

    [Fact]
    public void Staying_non_compliant_raises_no_second_event()
    {
        var employee = TestData.Employee();
        employee.RecordCompliance(Compliance(ComplianceStatus.NonCompliant, Missing(1)), TestData.Now);
        employee.DequeueDomainEvents();

        var raised = employee.RecordCompliance(Compliance(ComplianceStatus.NonCompliant, Missing(1), Missing(2)), TestData.Now.AddDays(1));

        Assert.False(raised);
        Assert.False(employee.HasDomainEvents);
    }

    [Fact]
    public void An_unchanged_status_keeps_the_day_it_last_changed()
    {
        var employee = TestData.Employee();
        employee.RecordCompliance(Compliance(ComplianceStatus.Compliant), TestData.Now);

        employee.RecordCompliance(new EmployeeCompliance(TestData.Today.AddDays(5), ComplianceStatus.Compliant, []), TestData.Now.AddDays(5));

        Assert.Equal(TestData.Today, employee.ComplianceChangedOn);
    }

    [Fact]
    public void Recovering_and_falling_out_again_raises_the_event_again()
    {
        var employee = TestData.Employee();
        employee.RecordCompliance(Compliance(ComplianceStatus.NonCompliant, Missing(1)), TestData.Now);
        employee.RecordCompliance(Compliance(ComplianceStatus.Compliant), TestData.Now);

        var raised = employee.RecordCompliance(Compliance(ComplianceStatus.NonCompliant, Expired(1)), TestData.Now);

        Assert.True(raised);
        Assert.Equal(2, employee.DequeueDomainEvents().Count);
    }

    [Fact]
    public void An_inactive_employee_is_not_assessed()
    {
        var employee = TestData.Employee();
        employee.Deactivate();

        Assert.Throws<BusinessRuleException>(() => employee.RecordCompliance(Compliance(ComplianceStatus.Compliant), TestData.Now));
    }

    [Fact]
    public void Updating_details_lower_cases_the_email_and_moves_the_department()
    {
        var employee = TestData.Employee();

        employee.UpdateDetails("Employee 101", "EMPLOYEE101@EXAMPLE.COM", TestData.Laboratory);

        Assert.Equal("Employee 101", employee.DisplayName);
        Assert.Equal("employee101@example.com", employee.Email);
        Assert.Equal(TestData.Laboratory, employee.DepartmentId);
    }
}
