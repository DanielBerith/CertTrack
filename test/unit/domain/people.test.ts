import { describe, expect, it } from "vitest";
import { addDays } from "../../../src/domain/common/dates.js";
import { Guard } from "../../../src/domain/common/guard.js";
import { EmployeeCompliance, type ComplianceStatus, type RequirementResult } from "../../../src/domain/compliance/compliance-calculator.js";
import type { EmployeeNonCompliant } from "../../../src/domain/compliance/compliance-events.js";
import { Department } from "../../../src/domain/departments/department.js";
import { Employee } from "../../../src/domain/employees/employee.js";
import { Role } from "../../../src/domain/roles/role.js";
import { certification, employee, Laboratory, Now, role, ruleError, singleEvent, Today, Warehouse } from "../support/test-data.js";

function compliance(status: ComplianceStatus, ...requirements: RequirementResult[]): EmployeeCompliance {
  return new EmployeeCompliance(Today, status, requirements);
}

function missing(certificationId: number): RequirementResult {
  return { certificationId, state: "Missing", recordId: null, validUntil: null, daysRemaining: null };
}

function expired(certificationId: number): RequirementResult {
  return { certificationId, state: "Expired", recordId: 7, validUntil: addDays(Today, -3), daysRemaining: -3 };
}

describe("an employee", () => {
  it("starts active and not yet assessed", () => {
    const created = Employee.create(" e-001 ", { displayName: " Employee 001 ", email: " Employee001@Example.com ", departmentId: Warehouse }, Now);
    expect([created.employeeNumber, created.displayName, created.email]).toEqual(["E-001", "Employee 001", "employee001@example.com"]);
    expect([created.isActive, created.complianceStatus, created.roles]).toEqual([true, null, []]);
  });

  it("gets roles with the day they start", () => {
    const e = employee(1, Warehouse, 3);
    e.assignRole(5, addDays(Today, 1));
    expect(e.roleIds).toEqual([3, 5]);
    expect([e.roles[1]?.roleId, e.roles[1]?.assignedOn]).toEqual([5, "2026-03-17"]);
  });

  it("gets a role only once", () => {
    const e = employee(1, Warehouse, 3);
    const error = ruleError(() => e.assignRole(3, Today));
    expect([error.code, error.message]).toEqual(["role_already_assigned", "Employee E001 already has role 3."]);
  });

  it("has at most 10 roles", () => {
    const e = employee(1, Warehouse, ...Array.from({ length: Employee.MaxRoles }, (_, i) => i + 1));
    expect(ruleError(() => e.assignRole(11, Today)).code).toBe("too_many_roles");
  });

  it("can lose a role it has, and only that", () => {
    const e = employee(1, Warehouse, 3, 4);
    e.removeRole(3);
    expect(e.roleIds).toEqual([4]);
    expect(ruleError(() => e.removeRole(3)).code).toBe("role_not_assigned");
  });

  it("cannot get a role while inactive", () => {
    const e = employee();
    e.deactivate();
    expect(ruleError(() => e.assignRole(1, Today)).code).toBe("employee_inactive");
  });

  it("loses its compliance status when deactivated and comes back when activated", () => {
    const e = employee();
    e.recordCompliance(compliance("Compliant"), Now);
    e.deactivate();
    expect([e.isActive, e.complianceStatus, e.complianceChangedOn]).toEqual([false, null, null]);
    e.activate();
    expect(e.isActive).toBe(true);
  });

  it("cannot be deactivated or activated twice", () => {
    const e = employee();
    expect(ruleError(() => e.activate()).code).toBe("employee_already_active");
    e.deactivate();
    expect(ruleError(() => e.deactivate()).code).toBe("employee_already_inactive");
  });

  it("raises an event with what is missing and expired on becoming non-compliant", () => {
    const e = employee(4, Laboratory);
    e.recordCompliance(compliance("Compliant"), Now);
    expect(e.recordCompliance(compliance("NonCompliant", missing(2), expired(5)), Now)).toBe(true);
    expect([e.complianceStatus, e.complianceChangedOn]).toEqual(["NonCompliant", Today]);
    expect(singleEvent<EmployeeNonCompliant>(e)).toEqual({
      type: "EmployeeNonCompliant",
      employeeId: 4,
      departmentId: Laboratory,
      missingCertificationIds: [2],
      expiredCertificationIds: [5],
      occurredAt: Now,
    });
  });

  it.each<[ComplianceStatus | null]>([[null], ["ExpiringSoon"]])("raises the event coming from %s", (previous) => {
    const e = employee();
    if (previous !== null) {
      e.recordCompliance(compliance(previous), Now);
    }
    expect(e.recordCompliance(compliance("NonCompliant", missing(1)), Now)).toBe(true);
  });

  it("raises no second event while staying non-compliant", () => {
    const e = employee();
    e.recordCompliance(compliance("NonCompliant", missing(1)), Now);
    e.dequeueEvents();
    expect(e.recordCompliance(compliance("NonCompliant", missing(1), missing(2)), Now)).toBe(false);
    expect(e.hasEvents).toBe(false);
  });

  it("keeps the day its status last changed while it stays the same", () => {
    const e = employee();
    e.recordCompliance(compliance("Compliant"), Now);
    e.recordCompliance(new EmployeeCompliance(addDays(Today, 5), "Compliant", []), Now);
    expect(e.complianceChangedOn).toBe(Today);
  });

  it("raises the event again after recovering and falling out again", () => {
    const e = employee();
    e.recordCompliance(compliance("NonCompliant", missing(1)), Now);
    e.recordCompliance(compliance("Compliant"), Now);
    expect(e.recordCompliance(compliance("NonCompliant", expired(1)), Now)).toBe(true);
    expect(e.dequeueEvents()).toHaveLength(2);
  });

  it("is not assessed while inactive", () => {
    const e = employee();
    e.deactivate();
    expect(ruleError(() => e.recordCompliance(compliance("Compliant"), Now)).code).toBe("employee_inactive");
  });

  it("lower-cases a new email and can move department", () => {
    const e = employee();
    e.updateDetails({ displayName: "Employee 101", email: "EMPLOYEE101@EXAMPLE.COM", departmentId: Laboratory });
    expect([e.displayName, e.email, e.departmentId]).toEqual(["Employee 101", "employee101@example.com", Laboratory]);
  });

  it("keeps its details when a change is refused", () => {
    const e = employee();
    ruleError(() => e.updateDetails({ displayName: "Employee 101", email: " ", departmentId: Laboratory }));
    expect([e.displayName, e.departmentId]).toEqual(["Employee 001", Warehouse]);
  });
});

describe("a role", () => {
  it("records its required certifications and since when", () => {
    const created = Role.create("wh-operator", "Warehouse operator", "  ", Now);
    created.require(certification(1), Today);
    created.require(certification(2), addDays(Today, 3));
    expect([created.code, created.description, created.requiredCertificationIds]).toEqual(["WH-OPERATOR", null, [1, 2]]);
    expect([created.requirements[1]?.certificationId, created.requirements[1]?.requiredSince]).toEqual([2, "2026-03-19"]);
    expect([created.requires(1), created.requires(3)]).toEqual([true, false]);
  });

  it("requires a certification only once", () => {
    const c = certification(1);
    const r = role(1, c);
    const error = ruleError(() => r.require(c, Today));
    expect([error.code, error.message]).toEqual(["already_required", "Role ROLE1 already requires certification CERT1."]);
  });

  it("cannot require a retired certification", () => {
    const c = certification(1);
    c.retire(0);
    expect(ruleError(() => role(1, c)).code).toBe("certification_retired");
  });

  it("requires at most 50 certifications", () => {
    const r = role(1, ...Array.from({ length: Role.MaxRequirements }, (_, i) => certification(i + 1)));
    expect(ruleError(() => r.require(certification(51), Today)).code).toBe("too_many_requirements");
  });

  it("can drop a requirement", () => {
    const r = role(1, certification(1), certification(2));
    r.removeRequirement(1);
    expect(r.requiredCertificationIds).toEqual([2]);
  });

  it("refuses to drop a certification it does not require", () => {
    const error = ruleError(() => role(1, certification(1)).removeRequirement(9));
    expect([error.code, error.message]).toEqual(["not_required", "Role ROLE1 does not require certification 9."]);
  });

  it("can change its name and description", () => {
    const r = role(1);
    r.update(" Lab technician ", " Handles samples ");
    expect([r.name, r.description]).toEqual(["Lab technician", "Handles samples"]);
  });

  it("refuses a description longer than 500 characters", () => {
    expect(ruleError(() => role(1).update("Name", "x".repeat(501))).code).toBe("too_long");
  });
});

describe("guards and departments", () => {
  it("trim and limit text", () => {
    expect(Guard.text("  Name ", "Name", 4)).toBe("Name");
    expect(ruleError(() => Guard.text("Names", "Name", 4)).code).toBe("too_long");
    expect(ruleError(() => Guard.text("  ", "Name", 4)).message).toBe("Name is required.");
  });

  it("turn blank optional text into nothing", () => {
    expect(Guard.optionalText(null, "Note", 10)).toBeNull();
    expect(Guard.optionalText("   ", "Note", 10)).toBeNull();
    expect(Guard.optionalText(" Note ", "Note", 10)).toBe("Note");
  });

  it.each([
    ["wh-1", "WH-1"],
    [" Lab ", "LAB"],
  ])("upper-case codes: %s", (value, expected) => {
    expect(Guard.code(value, "Code", 20)).toBe(expected);
  });

  it("include both ends of a range", () => {
    expect(Guard.range(1, "Months", 1, 12)).toBe(1);
    expect(Guard.range(12, "Months", 1, 12)).toBe(12);
    expect(ruleError(() => Guard.range(13, "Months", 1, 12)).message).toBe("Months must be between 1 and 12.");
  });

  it("give a department a code and a name that can change", () => {
    const department = Department.create("wh", " Warehouse ", Now);
    department.rename("Main warehouse");
    expect([department.code, department.name, department.createdAt]).toEqual(["WH", "Main warehouse", Now]);
    expect(ruleError(() => department.rename(" ")).code).toBe("required");
  });
});
