import { afterAll, beforeAll, describe, expect, it } from "vitest";
import type { EmployeeNonCompliant } from "../../src/domain/compliance/compliance-events.js";
import { startApp, StartTime, Today, type TestApp } from "./support/harness.js";

let t: TestApp;
let employees: Map<string, any>;
let records: any[];

beforeAll(async () => {
  t = await startApp({ seed: true });
  employees = new Map((await t.api.list("/api/employees?pageSize=100")).items.map((e: any) => [e.employeeNumber, e]));
  records = (await t.api.list("/api/records?pageSize=100")).items;
});

afterAll(async () => {
  await t.close();
});

const numbersWith = (status: string) => [...employees.values()].filter((e) => e.complianceStatus === status).map((e) => e.employeeNumber).sort();
const pairs = (list: any[]) => list.map((r) => [r.employeeNumber, r.certificationCode]);

describe("the sample data", () => {
  it("ends with today's scheduled run, which expired one certificate and warned about two", async () => {
    const runs = (await t.api.list("/api/compliance/runs")).items;
    expect(runs).toHaveLength(1);
    expect(runs[0]).toMatchObject({
      trigger: "Scheduled",
      runBy: "system",
      runDate: Today,
      recordsExpired: 1,
      expiryWarnings: 2,
      employeesAssessed: 9,
      employeesCompliant: 5,
      employeesExpiringSoon: 2,
      employeesNonCompliant: 2,
      newlyNonCompliant: 1,
    });
  });

  it("has an employee in every compliance status", () => {
    expect(employees.size).toBe(10);
    expect(numbersWith("Compliant")).toEqual(["E001", "E005", "E006", "E007", "E010"]);
    expect(numbersWith("ExpiringSoon")).toEqual(["E002", "E009"]);
    expect(numbersWith("NonCompliant")).toEqual(["E003", "E004"]);
    expect([employees.get("E008").isActive, employees.get("E008").complianceStatus]).toEqual([false, null]);
    expect(employees.get("E010").roles).toEqual([]);
    expect(employees.get("E003").roles.map((r: any) => r.code)).toEqual(["WARDEN", "WH-OPERATOR"]);
  });

  it("has a missing, an expired and two expiring certificates as gaps", async () => {
    const gaps = (await t.api.list("/api/compliance/gaps")).items;
    expect(gaps.map((g: any) => [g.employeeNumber, g.certificationCode, g.state])).toEqual([
      ["E004", "HAZMAT", "Missing"],
      ["E003", "FIRST-AID", "Expired"],
      ["E002", "FORKLIFT", "ExpiringSoon"],
      ["E009", "FIRST-AID", "ExpiringSoon"],
    ]);
    expect(gaps[1].requiredByRoles).toEqual(["WARDEN", "WH-OPERATOR"]);
  });

  it("gives a report covering every department and role", async () => {
    const report = await t.client.getOk("/api/compliance/report");
    expect(report.totals).toEqual({ employees: 9, compliant: 5, expiringSoon: 2, nonCompliant: 2, compliancePercent: 77.8 });
    expect(report.departments.map((d: any) => d.code)).toEqual(["ADM", "LAB", "OPS", "WH"]);
    expect(report.departments.find((d: any) => d.code === "WH").totals.compliancePercent).toBe(66.7);
    expect(report.roles.map((r: any) => r.code)).toEqual(["LAB-TECH", "OFFICE", "WARDEN", "WH-OPERATOR"]);
    const firstAid = report.roles.find((r: any) => r.code === "WH-OPERATOR").requirements.find((q: any) => q.code === "FIRST-AID");
    expect([firstAid.valid, firstAid.expiringSoon, firstAid.expired, firstAid.missing]).toEqual([2, 1, 1, 0]);
  });

  it("keeps a renewal, a revoked renewal and expired certificates in the history", () => {
    expect(records).toHaveLength(25);
    expect(pairs(records.filter((r) => r.status === "Superseded"))).toEqual([["E005", "HAZMAT"]]);
    const revoked = records.filter((r) => r.status === "Revoked");
    expect(pairs(revoked)).toEqual([["E007", "FIRE-WARDEN"]]);
    expect([revoked[0].revocationReason, revoked[0].revokedBy]).toEqual(["Entered for the wrong employee", "hr2"]);
    expect(pairs(records.filter((r) => r.status === "Expired")).sort()).toEqual([
      ["E003", "FIRST-AID"],
      ["E008", "LEGACY-SAFETY"],
      ["E009", "FORKLIFT"],
    ]);
    expect(records.filter((r) => r.expiryWarningRaised)).toHaveLength(2);
  });

  it("has a retired certification and one that never expires", async () => {
    const certifications = (await t.api.list("/api/certifications")).items;
    expect(certifications).toHaveLength(6);
    expect(certifications.filter((c: any) => !c.isActive).map((c: any) => c.code)).toEqual(["LEGACY-SAFETY"]);
    const permanent = certifications.filter((c: any) => c.validityMonths === null);
    expect([permanent.map((c: any) => c.code), permanent[0].requiredByRoles]).toEqual([["INDUCTION"], 3]);
  });

  it("raised events of each kind", () => {
    expect(t.events.received("CertificationExpired")).toHaveLength(1);
    expect(t.events.received("CertificationExpiring")).toHaveLength(2);
    const nonCompliant = t.events.received<EmployeeNonCompliant>("EmployeeNonCompliant").map((e) => e.employeeId);
    expect(nonCompliant.sort()).toEqual([employees.get("E003").id, employees.get("E004").id].sort());
  });

  it("was recorded 30 days back by hr", () => {
    const recordedAt = new Date(StartTime.getTime() - 30 * 24 * 60 * 60_000).toISOString();
    expect(new Set(records.map((r) => r.recordedAt))).toEqual(new Set([recordedAt]));
    expect(new Set(records.map((r) => r.recordedBy))).toEqual(new Set(["hr1"]));
  });

  it("is only seeded into an empty database", async () => {
    const { seedSampleData } = await import("../../src/infrastructure/seeding/sample-data.js");
    expect(await seedSampleData(t.app.servicesAt, t.clock)).toBe(false);
    expect((await t.api.list("/api/employees")).totalCount).toBe(10);
  });
});
