import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { addDays } from "../../src/domain/common/dates.js";
import { fieldErrors, ok, problem } from "./support/client.js";
import { startApp, Today, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeAll(async () => {
  t = await startApp();
});

afterAll(async () => {
  await t.close();
});

interface Scenario {
  department: number;
  operatorRole: number;
  wardenRole: number;
  induction: number;
  forklift: number;
  fireWarden: number;
  a: number;
  b: number;
  c: number;
  d: number;
}

/**
 * Operators need induction (never expires) and forklift (12 months, 30-day window); wardens need fire warden.
 * A holds everything, B's forklift certificate ends in 20 days, C never took the forklift course and D's fire
 * warden certificate has expired.
 */
async function scenario(): Promise<Scenario> {
  const department = await t.api.department();
  const induction = await t.api.certification(null, null);
  const forklift = await t.api.certification(12, 30);
  const fireWarden = await t.api.certification(12, 30);
  const operatorRole = await t.api.role(induction.id, forklift.id);
  const wardenRole = await t.api.role(fireWarden.id);

  const a = await t.api.employee(department.id, operatorRole.id);
  await t.api.record(a.id, induction.id, "2020-01-01");
  await t.api.record(a.id, forklift.id, "2026-01-10");
  const b = await t.api.employee(department.id, operatorRole.id);
  await t.api.record(b.id, induction.id, "2021-01-01");
  await t.api.recordValidUntil(b.id, forklift.id, addDays(Today, 20));
  const c = await t.api.employee(department.id, operatorRole.id, wardenRole.id);
  await t.api.record(c.id, induction.id, "2022-01-01");
  await t.api.record(c.id, fireWarden.id, "2026-02-01");
  const d = await t.api.employee(department.id, wardenRole.id);
  await t.api.record(d.id, fireWarden.id, "2025-01-01");

  return {
    department: department.id,
    operatorRole: operatorRole.id,
    wardenRole: wardenRole.id,
    induction: induction.id,
    forklift: forklift.id,
    fireWarden: fireWarden.id,
    a: a.id,
    b: b.id,
    c: c.id,
    d: d.id,
  };
}

function totals(employees: number, compliant: number, expiringSoon: number, nonCompliant: number, compliancePercent: number | null) {
  return { employees, compliant, expiringSoon, nonCompliant, compliancePercent };
}

function counts(tally: any): number[] {
  return [tally.valid, tally.expiringSoon, tally.expired, tally.missing];
}

describe("employee compliance", () => {
  it("shows each requirement of someone holding everything", async () => {
    const s = await scenario();
    const compliance = await t.api.compliance(s.a);
    expect([compliance.status, compliance.asOf, compliance.missing, compliance.isActive]).toEqual(["Compliant", Today, [], true]);
    expect(compliance.requirements).toHaveLength(2);
    const forklift = compliance.requirements.find((r: any) => r.certificationId === s.forklift);
    expect([forklift.state, forklift.validUntil, forklift.daysRemaining]).toEqual(["Valid", "2027-01-09", 299]);
    expect(forklift.recordId).toBeGreaterThan(0);
    expect(forklift.requiredByRoles).toHaveLength(1);
  });

  it("names what is expiring, missing or expired", async () => {
    const s = await scenario();
    const b = await t.api.compliance(s.b);
    const c = await t.api.compliance(s.c);
    const d = await t.api.compliance(s.d);

    expect([b.status, b.expiringSoon.length]).toEqual(["ExpiringSoon", 1]);
    expect(b.requirements.find((r: any) => r.certificationId === s.forklift).daysRemaining).toBe(20);
    expect([c.status, c.missing.length, c.requirements.length]).toEqual(["NonCompliant", 1, 3]);
    expect(c.requirements.find((r: any) => r.state === "Missing").recordId).toBeNull();
    expect([d.status, d.expired.length, d.requirements[0].validUntil]).toEqual(["NonCompliant", 1, "2025-12-31"]);
  });

  it("can be looked at on a later day", async () => {
    const s = await scenario();
    const inTenDays = await t.api.compliance(s.b, addDays(Today, 10));
    const inThirtyDays = await t.api.compliance(s.b, addDays(Today, 30));
    expect(inTenDays.status).toBe("ExpiringSoon");
    expect([inThirtyDays.status, inThirtyDays.asOf]).toEqual(["NonCompliant", "2026-04-15"]);
    expect(inThirtyDays.requirements.find((r: any) => r.state === "Expired").daysRemaining).toBe(-10);
  });

  it("lists the roles requiring each certification", async () => {
    const s = await scenario();
    const compliance = await t.api.compliance(s.c);
    const roles = await t.api.list(`/api/roles?certificationId=${s.fireWarden}`);
    expect(compliance.requirements.find((r: any) => r.certificationId === s.fireWarden).requiredByRoles).toEqual(roles.items.map((r: any) => r.code));
  });
});

describe("the compliance report", () => {
  it("tallies a department and each role", async () => {
    const s = await scenario();
    const report = await t.client.getOk(`/api/compliance/report?departmentId=${s.department}`);
    expect(report.totals).toEqual(totals(4, 1, 1, 2, 50));
    expect(report.departments.map((d: any) => d.totals)).toEqual([report.totals]);

    const operators = report.roles.find((r: any) => r.roleId === s.operatorRole);
    expect(operators.totals).toEqual(totals(3, 1, 1, 1, 66.7));
    expect(counts(operators.requirements.find((q: any) => q.certificationId === s.forklift))).toEqual([1, 1, 0, 1]);
    expect(counts(operators.requirements.find((q: any) => q.certificationId === s.induction))).toEqual([3, 0, 0, 0]);

    const wardens = report.roles.find((r: any) => r.roleId === s.wardenRole);
    expect(wardens.totals).toEqual(totals(2, 0, 0, 2, 0));
    expect(wardens.requirements.map(counts)).toEqual([[1, 0, 1, 0]]);
  });

  it("can be narrowed to one role and looked at ahead", async () => {
    const s = await scenario();
    const report = await t.client.getOk(`/api/compliance/report?departmentId=${s.department}&roleId=${s.operatorRole}&asOf=2026-04-30`);
    expect(report.asOf).toBe("2026-04-30");
    expect(report.roles.map((r: any) => r.roleId)).toEqual([s.operatorRole]);
    expect(report.totals).toEqual(totals(3, 1, 0, 2, 33.3));
  });

  it("leaves out inactive employees", async () => {
    const s = await scenario();
    ok(await t.client.post(`/api/employees/${s.d}/deactivate`));
    const report = await t.client.getOk(`/api/compliance/report?departmentId=${s.department}`);
    expect(report.totals).toEqual(totals(3, 1, 1, 1, 66.7));
  });

  it("shows codes and names, sorted by code", async () => {
    const s = await scenario();
    const report = await t.client.getOk(`/api/compliance/report?departmentId=${s.department}`);
    const codes = report.roles.map((r: any) => r.code);
    expect(codes).toEqual([...codes].sort());
    expect(report.departments[0]).toMatchObject({ departmentId: s.department, name: "Department" });
  });
});

describe("compliance gaps", () => {
  it("list missing, then expired, then expiring soon", async () => {
    const s = await scenario();
    const gaps = await t.api.list(`/api/compliance/gaps?departmentId=${s.department}`);
    expect(gaps.items.map((g: any) => [g.employeeId, g.certificationId, g.state])).toEqual([
      [s.c, s.forklift, "Missing"],
      [s.d, s.fireWarden, "Expired"],
      [s.b, s.forklift, "ExpiringSoon"],
    ]);
    expect(gaps.items[2].daysRemaining).toBe(20);
    expect(gaps.items[0].requiredByRoles).toHaveLength(1);
  });

  it("can be filtered by state, certification and role, and paged", async () => {
    const s = await scenario();
    const base = `/api/compliance/gaps?departmentId=${s.department}`;
    const expired = await t.api.list(`${base}&state=Expired`);
    const forklift = await t.api.list(`${base}&certificationId=${s.forklift}`);
    const wardens = await t.api.list(`${base}&roleId=${s.wardenRole}`);
    const paged = await t.api.list(`${base}&pageSize=1&page=3`);
    expect(expired.items.map((g: any) => g.employeeId)).toEqual([s.d]);
    expect(forklift.items.map((g: any) => g.employeeId)).toEqual([s.c, s.b]);
    expect(wardens.items.map((g: any) => g.employeeId)).toEqual([s.c, s.d]);
    expect([paged.totalCount, paged.items.map((g: any) => g.employeeId)]).toEqual([3, [s.b]]);
  });

  it("show what will be missing ahead of time", async () => {
    const s = await scenario();
    const ahead = await t.api.list(`/api/compliance/gaps?departmentId=${s.department}&asOf=2026-04-30&state=Expired`);
    expect(ahead.items.map((g: any) => g.employeeId).sort()).toEqual([s.b, s.d].sort());
  });
});

describe("compliance queries", () => {
  it("are validated", async () => {
    const employee = await t.api.newEmployee();
    const past = problem(await t.client.get(`/api/employees/${employee.id}/compliance?asOf=2026-03-15`), 400);
    const tooFar = problem(await t.client.get("/api/compliance/report?asOf=2027-03-17"), 400);
    const valid = problem(await t.client.get("/api/compliance/gaps?state=Valid"), 400);
    const unknownDepartment = problem(await t.client.get("/api/compliance/report?departmentId=999999"), 404);
    const unknownRole = problem(await t.client.get("/api/compliance/gaps?roleId=999999"), 404);
    const unknownEmployee = problem(await t.client.get("/api/employees/999999/compliance"), 404);

    expect(fieldErrors(past, "asOf")).toEqual(["Must be between today (2026-03-16) and 2027-03-16."]);
    expect(fieldErrors(tooFar, "asOf")).toHaveLength(1);
    expect(fieldErrors(valid, "state")).toEqual(["Must be one of: Missing, Expired, ExpiringSoon."]);
    expect(unknownDepartment.detail).toBe("Department 999999 was not found.");
    expect(unknownRole.detail).toBe("Role 999999 was not found.");
    expect(unknownEmployee.detail).toBe("Employee 999999 was not found.");
  });
});
