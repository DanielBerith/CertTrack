import { afterEach, beforeEach, describe, expect, it } from "vitest";
import type { CertificationExpired, CertificationExpiring, EmployeeNonCompliant } from "../../src/domain/compliance/compliance-events.js";
import { addDays } from "../../src/domain/common/dates.js";
import { createComplianceJob } from "../../src/infrastructure/jobs/compliance-job.js";
import { fieldErrors, ok, problem } from "./support/client.js";
import { startApp, StartTime, Today, type CertApi, type TestApp } from "./support/harness.js";

const day = 24 * 60 * 60_000;
const hour = 60 * 60_000;

let t: TestApp;

beforeEach(async () => {
  t = await startApp();
});

afterEach(() => t.close());

/** An employee whose role requires a certificate they hold until <daysLeft> days from today. */
async function holder(api: CertApi, daysLeft: number): Promise<{ employeeId: number; certificationId: number; recordId: number }> {
  const certification = await api.certification(12, 30);
  const role = await api.role(certification.id);
  const employee = await api.newEmployee();
  const record = await api.recordValidUntil(employee.id, certification.id, addDays(Today, daysLeft));
  ok(await api.client.post(`/api/employees/${employee.id}/roles`, { roleId: role.id }));
  return { employeeId: employee.id, certificationId: certification.id, recordId: record.id };
}

describe("a compliance run", () => {
  it("warns about certificates entering their renewal window", async () => {
    const { employeeId, certificationId, recordId } = await holder(t.api, 30);
    await holder(t.api, 31);
    const run = await t.api.as("officer1").run();

    expect([run.trigger, run.runBy, run.expiryWarnings, run.recordsExpired]).toEqual(["Manual", "officer1", 1, 0]);
    expect(t.events.received<CertificationExpiring>("CertificationExpiring")).toEqual([
      { type: "CertificationExpiring", recordId, employeeId, certificationId, validUntil: addDays(Today, 30), daysRemaining: 30, occurredAt: StartTime },
    ]);
    expect((await t.api.getRecord(recordId)).expiryWarningRaised).toBe(true);
  });

  it("expires a certificate after its last day and the employee falls out of compliance", async () => {
    const { employeeId, recordId } = await holder(t.api, 2);
    t.clock.set(new Date(StartTime.getTime() + 3 * day));
    const run = await t.api.run();

    expect([run.recordsExpired, run.employeesNonCompliant, run.newlyNonCompliant, run.runDate]).toEqual([1, 1, 1, addDays(Today, 3)]);
    expect((await t.api.getRecord(recordId)).status).toBe("Expired");
    const expired = t.events.received<CertificationExpired>("CertificationExpired");
    expect(expired.map((e) => [e.recordId, e.employeeId, e.validUntil])).toEqual([[recordId, employeeId, addDays(Today, 2)]]);
    const nonCompliant = t.events.received<EmployeeNonCompliant>("EmployeeNonCompliant");
    expect(nonCompliant.map((e) => [e.employeeId, e.expiredCertificationIds.length, e.missingCertificationIds.length])).toEqual([[employeeId, 1, 0]]);
    expect((await t.api.getEmployee(employeeId)).complianceStatus).toBe("NonCompliant");
  });

  it("raises each event once when repeated", async () => {
    await holder(t.api, 5);
    await t.api.run();
    const again = await t.api.run();
    t.clock.set(new Date(StartTime.getTime() + 6 * day));
    await t.api.run();
    const last = await t.api.run();

    expect([again.expiryWarnings, again.recordsExpired]).toEqual([0, 0]);
    expect([last.expiryWarnings, last.recordsExpired, last.newlyNonCompliant]).toEqual([0, 0, 0]);
    expect(t.events.received("CertificationExpiring")).toHaveLength(1);
    expect(t.events.received("CertificationExpired")).toHaveLength(1);
    expect(t.events.received("EmployeeNonCompliant")).toHaveLength(1);
  });

  it("still expires a certificate entered close to its end and never warned about", async () => {
    const { recordId } = await holder(t.api, 0);
    t.clock.set(new Date(StartTime.getTime() + day));
    const run = await t.api.run();
    expect([run.recordsExpired, run.expiryWarnings]).toEqual([1, 0]);
    expect((await t.api.getRecord(recordId)).expiryWarningRaised).toBe(false);
  });

  it("leaves renewed, revoked and inactive employees' certificates alone", async () => {
    const renewed = await holder(t.api, 3);
    await t.api.record(renewed.employeeId, renewed.certificationId, Today);
    const revoked = await holder(t.api, 3);
    ok(await t.api.revoke(revoked.recordId));
    const leaver = await holder(t.api, 3);
    ok(await t.client.post(`/api/employees/${leaver.employeeId}/deactivate`));
    t.clock.set(new Date(StartTime.getTime() + 10 * day));
    const run = await t.api.run();

    expect([run.recordsExpired, run.expiryWarnings, run.employeesAssessed]).toEqual([0, 0, 2]);
    expect((await t.api.getRecord(renewed.recordId)).status).toBe("Superseded");
    expect((await t.api.getRecord(revoked.recordId)).status).toBe("Revoked");
    expect((await t.api.getRecord(leaver.recordId)).status).toBe("Active");
  });

  it("counts employees by status", async () => {
    await holder(t.api, 100);
    await holder(t.api, 10);
    await holder(t.api, 10);
    const certification = await t.api.certification();
    await t.api.newEmployee((await t.api.role(certification.id)).id);
    const run = await t.api.run();
    expect([run.employeesAssessed, run.employeesCompliant, run.employeesExpiringSoon, run.employeesNonCompliant, run.newlyNonCompliant]).toEqual([
      4, 1, 2, 1, 0,
    ]);
  });

  it("is audited with its totals", async () => {
    const run = await t.api.run();
    const audit = await t.client.getOk(`/api/audit?entityType=ComplianceRun&entityId=${run.id}`);
    expect(audit.items.map((e: any) => [e.action, e.actor])).toEqual([["Created", "hr1"]]);
  });
});

describe("compliance runs", () => {
  it("are listed newest first and can be filtered", async () => {
    const first = await t.api.run();
    t.clock.set(new Date(StartTime.getTime() + 2 * day));
    const second = await t.api.run();

    const all = await t.api.list("/api/compliance/runs");
    const later = await t.api.list(`/api/compliance/runs?from=${addDays(Today, 1)}`);
    const scheduled = await t.api.list("/api/compliance/runs?trigger=Scheduled");
    expect(all.items.map((r: any) => r.id)).toEqual([second.id, first.id]);
    expect(later.items.map((r: any) => r.id)).toEqual([second.id]);
    expect(scheduled.items).toEqual([]);
    expect(await t.client.getOk(`/api/compliance/runs/${first.id}`)).toEqual(first);
    expect(problem(await t.client.get("/api/compliance/runs/999"), 404).detail).toBe("Compliance run 999 was not found.");
  });

  it("validate their queries", async () => {
    const range = problem(await t.client.get("/api/compliance/runs?from=2026-03-10&to=2026-03-01"), 400);
    const trigger = problem(await t.client.get("/api/compliance/runs?trigger=Hourly"), 400);
    expect(fieldErrors(range, "to")).toEqual(["Must be on or after from."]);
    expect(fieldErrors(trigger, "trigger")).toEqual(["Must be one of: Manual, Scheduled."]);
  });
});

describe("the daily compliance job", () => {
  it("runs on start-up and then once a day", async () => {
    await holder(t.api, 2);
    const messages: string[] = [];
    const job = createComplianceJob({
      runs: t.app.services.runs,
      clock: t.clock,
      intervalMs: hour,
      logger: { info: (message) => messages.push(message), error: (message) => messages.push(message) },
    });

    job.start();
    await t.clock.advance(0);
    await t.clock.advance(hour);
    t.clock.set(new Date(StartTime.getTime() + 3 * day));
    await t.clock.advance(hour);
    job.stop();

    const runs = (await t.client.getOk("/api/compliance/runs")).items;
    expect(runs.map((r: any) => [r.runDate, r.trigger, r.runBy, r.recordsExpired])).toEqual([
      [addDays(Today, 3), "Scheduled", "system", 1],
      [Today, "Scheduled", "system", 0],
    ]);
    expect(messages).toEqual([
      "Daily compliance job started.",
      "Compliance run for 2026-03-16: 0 certificates expired, 1 expiry warnings, 0 employees non-compliant.",
      "Compliance run for 2026-03-19: 1 certificates expired, 0 expiry warnings, 1 employees non-compliant.",
    ]);
    expect(t.clock.pendingTimers).toBe(0);
  });

  it("is not stood in for by a manual run, and skips a day already run", async () => {
    await t.api.run();
    const scheduled = await t.app.services.runs.runDue();
    expect(scheduled?.trigger).toBe("Scheduled");
    expect(await t.app.services.runs.runDue()).toBeNull();
  });

  it("keeps running after a failure", async () => {
    const errors: string[] = [];
    const job = createComplianceJob({
      runs: t.app.services.runs,
      clock: t.clock,
      intervalMs: hour,
      logger: { info: () => {}, error: (message) => errors.push(message) },
    });
    t.database.close();

    job.start();
    await t.clock.advance(0);

    expect(errors).toEqual(["Daily compliance job failed; it will try again at its next run."]);
    expect(t.clock.pendingTimers).toBe(1);
    job.stop();
  });
});
