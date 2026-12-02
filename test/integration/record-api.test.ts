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

async function requiredCertification(validityMonths: number | null = 12, window: number | null = 30): Promise<{ employeeId: number; certificationId: number }> {
  const certification = await t.api.certification(validityMonths, window);
  const role = await t.api.role(certification.id);
  const employee = await t.api.newEmployee(role.id);
  return { employeeId: employee.id, certificationId: certification.id };
}

describe("recording a certificate", () => {
  it("works out its expiry and makes the employee compliant", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const response = await t.api.postRecord(employeeId, certificationId, "2026-01-31", "CERT-0001");
    const record = response.body;
    expect(response.status).toBe(201);
    expect(response.location).toBe(`/api/records/${record.id}`);
    expect([record.validUntil, record.daysRemaining, record.validity, record.status]).toEqual(["2027-01-30", 320, "Valid", "Active"]);
    expect([record.recordedBy, record.certificateNumber, record.expiryWarningRaised]).toEqual(["hr1", "CERT-0001", false]);
    expect(record.allowedTransitions).toEqual(["Expired", "Superseded", "Revoked"]);
    expect((await t.api.getEmployee(employeeId)).complianceStatus).toBe("Compliant");
  });

  it("shows a certificate close to its end as expiring soon", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const record = await t.api.recordValidUntil(employeeId, certificationId, addDays(Today, 12));
    expect([record.validity, record.daysRemaining]).toEqual(["ExpiringSoon", 12]);
    expect((await t.api.getEmployee(employeeId)).complianceStatus).toBe("ExpiringSoon");
  });

  it("keeps a certificate that already ended as expired history", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const record = await t.api.record(employeeId, certificationId, "2024-02-01");
    expect([record.status, record.validity]).toEqual(["Expired", "Expired"]);
    expect((await t.api.getEmployee(employeeId)).complianceStatus).toBe("NonCompliant");
  });

  it("gives a certificate that never expires no end", async () => {
    const { employeeId, certificationId } = await requiredCertification(null, null);
    const record = await t.api.record(employeeId, certificationId, "2015-06-01");
    expect([record.validUntil, record.daysRemaining, record.validity]).toEqual([null, null, "Valid"]);
  });

  it("supersedes the previous certificate with a renewal", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const old = await t.api.recordValidUntil(employeeId, certificationId, addDays(Today, 10));
    const renewal = await t.api.record(employeeId, certificationId, addDays(Today, -1));
    const previous = await t.api.getRecord(old.id);
    expect(renewal.status).toBe("Active");
    expect([previous.status, previous.supersededOn, previous.validity]).toEqual(["Superseded", Today, null]);
    expect((await t.api.getEmployee(employeeId)).complianceStatus).toBe("Compliant");
  });

  it("refuses the same certificate twice", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    await t.api.record(employeeId, certificationId, "2026-02-01", "DUP-0001");
    const sameDay = problem(await t.api.postRecord(employeeId, certificationId, "2026-02-01"), 409);
    const sameNumber = problem(await t.api.postRecord(employeeId, certificationId, "2026-02-02", "DUP-0001"), 409);
    expect(sameDay.detail).toContain("issued on 2026-02-01");
    expect(sameNumber.detail).toContain("Certificate number DUP-0001 is already recorded");
  });

  it("allows the same certificate number for another certification", async () => {
    const first = await requiredCertification();
    const second = await requiredCertification();
    await t.api.record(first.employeeId, first.certificationId, "2026-02-01", "SHARED-1");
    expect((await t.api.record(second.employeeId, second.certificationId, "2026-02-01", "SHARED-1")).status).toBe("Active");
  });

  it("allows a revoked certificate to be recorded again on the same day", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const record = await t.api.record(employeeId, certificationId, "2026-02-01");
    ok(await t.api.revoke(record.id));
    expect((await t.api.record(employeeId, certificationId, "2026-02-01")).status).toBe("Active");
  });

  it("refuses future issue dates and retired certifications", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const retired = await t.api.certification();
    ok(await t.client.post(`/api/certifications/${retired.id}/retire`));
    expect(problem(await t.api.postRecord(employeeId, certificationId, addDays(Today, 1)), 422).code).toBe("issue_date_in_future");
    expect(problem(await t.api.postRecord(employeeId, retired.id, Today), 422).code).toBe("certification_retired");
  });

  it("accepts a certificate no role requires", async () => {
    const employee = await t.api.newEmployee();
    const extra = await t.api.certification();
    expect((await t.api.record(employee.id, extra.id, Today)).status).toBe("Active");
    expect((await t.api.getEmployee(employee.id)).complianceStatus).toBe("Compliant");
  });
});

describe("revoking a certificate", () => {
  it("brings back the certificate a renewal replaced", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const old = await t.api.recordValidUntil(employeeId, certificationId, addDays(Today, 10));
    const renewal = await t.api.record(employeeId, certificationId, Today);
    const revoked = ok(await t.api.as("hr2").revoke(renewal.id, "Scanned the wrong certificate"));
    const restored = await t.api.getRecord(old.id);
    expect([revoked.status, revoked.revokedBy, revoked.revocationReason, revoked.revokedAt.slice(0, 10)]).toEqual([
      "Revoked",
      "hr2",
      "Scanned the wrong certificate",
      Today,
    ]);
    expect([restored.status, restored.supersededOn]).toEqual(["Active", null]);
    expect((await t.api.getEmployee(employeeId)).complianceStatus).toBe("ExpiringSoon");
  });

  it("makes the employee non-compliant when it was the only one", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const record = await t.api.record(employeeId, certificationId, Today);
    ok(await t.api.revoke(record.id));
    const compliance = await t.api.compliance(employeeId);
    expect(compliance.status).toBe("NonCompliant");
    expect(compliance.missing).toHaveLength(1);
  });

  it("needs a reason and happens once", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const record = await t.api.record(employeeId, certificationId, Today);
    expect(fieldErrors(problem(await t.api.revoke(record.id, " "), 400), "reason")).toEqual(["Required."]);
    ok(await t.api.revoke(record.id));
    const again = problem(await t.api.revoke(record.id), 409);
    expect(again.code).toBe("invalid_status_transition");
    expect(again.detail).toBe("CertificationRecord cannot move from Revoked to Revoked.");
  });

  it("works for expired history", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const history = await t.api.record(employeeId, certificationId, "2024-02-01");
    expect(ok(await t.api.revoke(history.id)).status).toBe("Revoked");
    expect((await t.api.getEmployee(employeeId)).complianceStatus).toBe("NonCompliant");
  });
});

describe("record lists", () => {
  it("can be filtered and list the soonest ending first", async () => {
    const { employeeId, certificationId } = await requiredCertification();
    const permanent = await t.api.certification(null, null);
    const later = await t.api.record(employeeId, certificationId, "2026-03-01");
    const never = await t.api.record(employeeId, permanent.id, "2020-01-01");
    const history = await t.api.record(employeeId, certificationId, "2024-01-01");

    const all = await t.api.list(`/api/records?employeeId=${employeeId}`);
    const expired = await t.api.list(`/api/records?employeeId=${employeeId}&status=Expired`);
    const window = await t.api.list(`/api/records?employeeId=${employeeId}&validUntilFrom=2027-01-01&validUntilTo=2027-12-31`);
    const byCertification = await t.api.list(`/api/records?employeeId=${employeeId}&certificationId=${permanent.id}`);
    expect(all.items.map((r: any) => r.id)).toEqual([history.id, later.id, never.id]);
    expect(expired.items.map((r: any) => r.id)).toEqual([history.id]);
    expect(window.items.map((r: any) => r.id)).toEqual([later.id]);
    expect(byCertification.items.map((r: any) => r.id)).toEqual([never.id]);
  });

  it("report unknown employees, certifications and records", async () => {
    const certification = await t.api.certification();
    const employee = await t.api.newEmployee();
    problem(await t.api.postRecord(999_999, certification.id, Today), 404);
    problem(await t.api.postRecord(employee.id, 999_999, Today), 404);
    expect(problem(await t.client.get("/api/records/999999"), 404).detail).toBe("Certification record 999999 was not found.");
    problem(await t.api.revoke(999_999), 404);
  });

  it("validate their requests", async () => {
    const create = problem(await t.client.post("/api/records", { issueDate: "1990-01-01" }), 400);
    const query = problem(await t.client.get("/api/records?validUntilFrom=2027-01-01&validUntilTo=2026-01-01"), 400);
    expect(fieldErrors(create, "employeeId")).toEqual(["Required."]);
    expect(fieldErrors(create, "certificationId")).toEqual(["Required."]);
    expect(fieldErrors(create, "issueDate")).toEqual(["Must be between 2000-01-01 and 2100-12-31."]);
    expect(fieldErrors(query, "validUntilTo")).toEqual(["Must be on or after validUntilFrom."]);
  });
});
