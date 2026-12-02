import { describe, expect, it } from "vitest";
import { addDays, addMonths } from "../../../src/domain/common/dates.js";
import {
  ComplianceCalculator,
  EmployeeCompliance,
  type ComplianceStatus,
  type RequirementResult,
  type RequirementState,
} from "../../../src/domain/compliance/compliance-calculator.js";
import { ComplianceReportBuilder, ComplianceTally, type AssessedEmployee } from "../../../src/domain/compliance/compliance-report.js";
import { ComplianceRun, summarise } from "../../../src/domain/compliance/compliance-run.js";
import { RequirementCatalogue } from "../../../src/domain/compliance/requirement-catalogue.js";
import { certification, Laboratory, Now, required, role, ruleError, snapshot, Today, Warehouse } from "../support/test-data.js";

const longAgo = "2024-01-01";

function tally(employees: number, compliant: number, expiringSoon: number, nonCompliant: number) {
  return { employees, compliant, expiringSoon, nonCompliant };
}

describe("the compliance calculator", () => {
  it("finds someone without requirements compliant", () => {
    const compliance = ComplianceCalculator.assess([], [snapshot(1, 1, longAgo, null)], Today);
    expect([compliance.status, compliance.requirements, compliance.asOf]).toEqual(["Compliant", [], Today]);
  });

  it("finds someone holding every required certification compliant", () => {
    const compliance = ComplianceCalculator.assess(
      [required(1), required(2)],
      [snapshot(10, 1, longAgo, null), snapshot(11, 2, longAgo, addDays(Today, 200))],
      Today,
    );
    expect(compliance.status).toBe("Compliant");
    expect(compliance.requirements).toEqual([
      { certificationId: 1, state: "Valid", recordId: 10, validUntil: null, daysRemaining: null },
      { certificationId: 2, state: "Valid", recordId: 11, validUntil: "2026-10-02", daysRemaining: 200 },
    ]);
  });

  it("finds someone missing a certification non-compliant", () => {
    const compliance = ComplianceCalculator.assess([required(1), required(2)], [snapshot(10, 1, longAgo, null)], Today);
    expect(compliance.status).toBe("NonCompliant");
    expect([compliance.missing, compliance.expired]).toEqual([[2], []]);
    expect(compliance.requirements[1]).toEqual({ certificationId: 2, state: "Missing", recordId: null, validUntil: null, daysRemaining: null });
  });

  it("finds someone with an expired certificate non-compliant", () => {
    const compliance = ComplianceCalculator.assess([required(1)], [snapshot(10, 1, longAgo, addDays(Today, -1))], Today);
    expect(compliance.status).toBe("NonCompliant");
    expect(compliance.expired).toEqual([1]);
    expect(compliance.requirements[0]?.daysRemaining).toBe(-1);
  });

  it("finds someone with a certificate inside its renewal window expiring soon", () => {
    const compliance = ComplianceCalculator.assess(
      [required(1, 45), required(2)],
      [snapshot(10, 1, longAgo, addDays(Today, 45)), snapshot(11, 2, longAgo, null)],
      Today,
    );
    expect(compliance.status).toBe("ExpiringSoon");
    expect(compliance.expiringSoon).toEqual([1]);
  });

  it("puts non-compliance above expiring soon", () => {
    const compliance = ComplianceCalculator.assess([required(1), required(2)], [snapshot(10, 1, longAgo, addDays(Today, 5))], Today);
    expect(compliance.status).toBe("NonCompliant");
    expect([compliance.expiringSoon, compliance.missing]).toEqual([[1], [2]]);
  });

  it("ignores revoked certificates", () => {
    expect(ComplianceCalculator.assess([required(1)], [snapshot(10, 1, longAgo, null, true)], Today).missing).toEqual([1]);
  });

  it("ignores certificates issued after the day of the assessment", () => {
    const compliance = ComplianceCalculator.assess([required(1)], [snapshot(10, 1, addDays(Today, 1), addMonths(Today, 12))], Today);
    expect(compliance.missing).toEqual([1]);
  });

  it("counts the best certificate when there are several", () => {
    const compliance = ComplianceCalculator.assess(
      [required(1)],
      [snapshot(10, 1, longAgo, addDays(Today, -30)), snapshot(11, 1, longAgo, addDays(Today, 300)), snapshot(12, 1, longAgo, addDays(Today, 10))],
      Today,
    );
    expect(compliance.status).toBe("Compliant");
    expect(compliance.requirements[0]?.recordId).toBe(11);
  });

  it("takes a certificate that never expires as the best", () => {
    expect(ComplianceCalculator.best([snapshot(10, 1, longAgo, addMonths(Today, 60)), snapshot(11, 1, longAgo, null)])?.recordId).toBe(11);
  });

  it("takes the latest issue, then the latest record, as the best of equal certificates", () => {
    expect(ComplianceCalculator.best([snapshot(10, 1, longAgo, Today), snapshot(11, 1, addDays(longAgo, 5), Today)])?.recordId).toBe(11);
    expect(ComplianceCalculator.best([snapshot(12, 1, longAgo, Today), snapshot(10, 1, longAgo, Today)])?.recordId).toBe(12);
    expect(ComplianceCalculator.best([])).toBeUndefined();
  });

  it("assesses a certification two roles require once", () => {
    expect(ComplianceCalculator.assess([required(1), required(1)], [], Today).requirements).toHaveLength(1);
  });

  it("lists the requirements by certification", () => {
    const compliance = ComplianceCalculator.assess([required(3), required(1), required(2)], [], Today);
    expect(compliance.requirements.map((r) => r.certificationId)).toEqual([1, 2, 3]);
  });

  it("shows ahead of time who will fall out of compliance", () => {
    const records = [snapshot(10, 1, longAgo, addDays(Today, 40))];
    expect(ComplianceCalculator.assess([required(1)], records, Today).status).toBe("Compliant");
    expect(ComplianceCalculator.assess([required(1)], records, addDays(Today, 10)).status).toBe("ExpiringSoon");
    expect(ComplianceCalculator.assess([required(1)], records, addDays(Today, 41)).status).toBe("NonCompliant");
  });

  it.each<[RequirementState[], ComplianceStatus]>([
    [[], "Compliant"],
    [["Valid", "Valid"], "Compliant"],
    [["Valid", "ExpiringSoon"], "ExpiringSoon"],
    [["ExpiringSoon", "Expired"], "NonCompliant"],
    [["Missing"], "NonCompliant"],
  ])("takes the worst requirement as the overall status: %j", (states, expected) => {
    const results: RequirementResult[] = states.map((state, i) => ({ certificationId: i, state, recordId: null, validUntil: null, daysRemaining: null }));
    expect(ComplianceCalculator.overall(results)).toBe(expected);
  });
});

describe("the requirement catalogue", () => {
  const induction = certification(1, null);
  const firstAid = certification(2, 36, 60);
  const forklift = certification(3, 24, 30);
  const catalogue = () => RequirementCatalogue.from([role(10, induction, firstAid, forklift), role(11, firstAid), role(12)], [induction, firstAid, forklift]);

  it("combines the requirements of several roles once each, with their windows", () => {
    expect(catalogue().requiredFor([11, 10])).toEqual([required(1, 0), required(2, 60), required(3, 30)]);
  });

  it("adds nothing for a role without requirements or one it does not know", () => {
    expect(catalogue().requiredFor([12, 99])).toEqual([]);
  });

  it("tells which of an employee's roles require a certification", () => {
    expect(catalogue().rolesRequiring([11, 12, 10], 2)).toEqual([10, 11]);
    expect(catalogue().rolesRequiring([10, 11], 3)).toEqual([10]);
    expect(catalogue().rolesRequiring([12], 1)).toEqual([]);
  });

  it("assesses with the roles' requirements", () => {
    const records = [snapshot(1, 1, addMonths(Today, -12), null), snapshot(2, 2, addMonths(Today, -12), addDays(Today, 59))];
    const compliance = catalogue().assess([11, 12], records, Today);
    expect(compliance.status).toBe("ExpiringSoon");
    expect(compliance.requirements.map((r) => r.certificationId)).toEqual([2]);
  });

  it("exposes the requirements by role", () => {
    expect(catalogue().roleRequirements.get(10)).toEqual([1, 2, 3]);
    expect(catalogue().roleRequirements.get(12)).toEqual([]);
  });

  it("refuses a requirement for an unknown certification", () => {
    expect(() => new RequirementCatalogue(new Map([[1, [5]]]), new Map())).toThrow("Unknown certification 5 in the role requirements.");
  });
});

describe("the compliance report", () => {
  const operator = 10;
  const warden = 11;
  const roleRequirements = new Map<number, number[]>([
    [operator, [1, 2]],
    [warden, [2, 3]],
  ]);
  const result = (certificationId: number, state: RequirementState): RequirementResult => ({
    certificationId,
    state,
    recordId: null,
    validUntil: null,
    daysRemaining: null,
  });
  const assessed = (employeeId: number, departmentId: number, roleIds: number[], ...requirements: RequirementResult[]): AssessedEmployee => ({
    employeeId,
    departmentId,
    roleIds,
    compliance: new EmployeeCompliance(Today, ComplianceCalculator.overall(requirements), requirements),
  });
  const employees = [
    assessed(1, Warehouse, [operator], result(1, "Valid"), result(2, "Valid")),
    assessed(2, Warehouse, [operator, warden], result(1, "Valid"), result(2, "Expired"), result(3, "Valid")),
    assessed(3, Laboratory, [operator], result(1, "ExpiringSoon"), result(2, "Valid")),
    assessed(4, Laboratory, [warden], result(2, "Valid"), result(3, "Missing")),
  ];

  it("counts each employee once overall", () => {
    const report = ComplianceReportBuilder.build(employees, roleRequirements);
    expect(report.overall).toMatchObject(tally(4, 1, 1, 2));
    expect(report.overall.compliancePercent).toBe(50);
  });

  it("tallies departments separately", () => {
    const report = ComplianceReportBuilder.build(employees, roleRequirements);
    expect(report.departments.map((d) => [d.departmentId, { ...d.tally }])).toEqual([
      [Warehouse, tally(2, 1, 0, 1)],
      [Laboratory, tally(2, 0, 1, 1)],
    ]);
  });

  it("counts an employee in each of their roles with their overall status", () => {
    const report = ComplianceReportBuilder.build(employees, roleRequirements);
    expect(report.roles[0]?.tally).toMatchObject(tally(3, 1, 1, 1));
    expect(report.roles[1]?.tally).toMatchObject(tally(2, 0, 0, 2));
  });

  it("breaks each role requirement down by state", () => {
    const report = ComplianceReportBuilder.build(employees, roleRequirements);
    expect(report.roles[0]?.requirements).toEqual([
      { certificationId: 1, valid: 2, expiringSoon: 1, expired: 0, missing: 0 },
      { certificationId: 2, valid: 2, expiringSoon: 0, expired: 1, missing: 0 },
    ]);
    expect(report.roles[1]?.requirements).toEqual([
      { certificationId: 2, valid: 1, expiringSoon: 0, expired: 1, missing: 0 },
      { certificationId: 3, valid: 1, expiringSoon: 0, expired: 0, missing: 1 },
    ]);
  });

  it("lists a role nobody holds with no employees", () => {
    const roles = new Map(roleRequirements).set(12, [4]);
    const unheld = ComplianceReportBuilder.build(employees, roles).roles.find((r) => r.roleId === 12);
    expect(unheld?.tally).toMatchObject(tally(0, 0, 0, 0));
    expect(unheld?.tally.compliancePercent).toBeNull();
    expect(unheld?.requirements).toEqual([{ certificationId: 4, valid: 0, expiringSoon: 0, expired: 0, missing: 0 }]);
  });

  it("has no percentage without employees", () => {
    const report = ComplianceReportBuilder.build([], roleRequirements);
    expect(report.overall).toMatchObject(tally(0, 0, 0, 0));
    expect(report.departments).toEqual([]);
    expect(report.overall.compliancePercent).toBeNull();
  });

  it.each([
    [1, 0, 2, 33.3],
    [2, 0, 1, 66.7],
    [0, 1, 0, 100],
    [0, 0, 7, 0],
  ])("counts expiring soon as compliant today: %i, %i, %i gives %d%", (compliant, expiringSoon, nonCompliant, expected) => {
    const statuses: ComplianceStatus[] = [
      ...Array<ComplianceStatus>(compliant).fill("Compliant"),
      ...Array<ComplianceStatus>(expiringSoon).fill("ExpiringSoon"),
      ...Array<ComplianceStatus>(nonCompliant).fill("NonCompliant"),
    ];
    const counted = ComplianceTally.of(statuses);
    expect(counted.compliancePercent).toBe(expected);
    expect(counted.employees).toBe(compliant + expiringSoon + nonCompliant);
  });
});

describe("a compliance run", () => {
  it("keeps what it found", () => {
    const summary = summarise(1, 2, ComplianceTally.of(["Compliant", "ExpiringSoon", "NonCompliant", "NonCompliant"]), 1);
    const run = ComplianceRun.record(Today, "Manual", " hr1 ", summary, Now);
    expect([run.runDate, run.trigger, run.runBy, run.ranAt]).toEqual([Today, "Manual", "hr1", Now]);
    expect(run.summary).toEqual({
      recordsExpired: 1,
      expiryWarnings: 2,
      employeesAssessed: 4,
      employeesCompliant: 1,
      employeesExpiringSoon: 1,
      employeesNonCompliant: 2,
      newlyNonCompliant: 1,
    });
  });

  it("needs to know who ran it", () => {
    const summary = summarise(0, 0, ComplianceTally.of([]), 0);
    expect(ruleError(() => ComplianceRun.record(Today, "Scheduled", " ", summary, Now)).code).toBe("required");
  });
});
