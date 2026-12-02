import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { addDays } from "../../src/domain/common/dates.js";
import { created, ok, problem, uniqueCode } from "./support/client.js";
import { startApp, Today, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeAll(async () => {
  t = await startApp();
});

afterAll(async () => {
  await t.close();
});

async function audit(query: string): Promise<any[]> {
  return (await t.client.getOk(`/api/audit?${query}&pageSize=100`)).items;
}

describe("the audit trail", () => {
  it("records the compliance changes of an employee", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const employee = await t.api.newEmployee();
    ok(await t.client.post(`/api/employees/${employee.id}/roles`, { roleId: role.id }));
    await t.api.record(employee.id, certification.id, Today);

    const entries = await audit(`entityType=Employee&entityId=${employee.id}`);
    expect(entries.map((e) => e.summary)).toEqual([
      "Compliance changed from NonCompliant to Compliant",
      "Compliance changed from Compliant to NonCompliant",
      "Employee created",
    ]);
    expect(entries[2].changes).toMatchObject({ employeeNumber: employee.employeeNumber, complianceStatus: "Compliant", isActive: true });
  });

  it("records assigning and removing a role even when compliance stays the same", async () => {
    const role = await t.api.role();
    const employee = await t.api.newEmployee();
    ok(await t.client.as("hr2").post(`/api/employees/${employee.id}/roles`, { roleId: role.id }));
    ok(await t.client.as("hr3").delete(`/api/employees/${employee.id}/roles/${role.id}`));

    const entries = (await audit("entityType=EmployeeRole")).filter((e) => e.changes.roleId === role.id);
    expect(entries.map((e) => [e.action, e.actor])).toEqual([
      ["Deleted", "hr3"],
      ["Created", "hr2"],
    ]);
    expect(entries[1].changes).toMatchObject({ employeeId: employee.id, assignedOn: Today });
  });

  it("records role requirements", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role();
    ok(await t.client.post(`/api/roles/${role.id}/requirements`, { certificationId: certification.id }));
    ok(await t.client.delete(`/api/roles/${role.id}/requirements/${certification.id}`));

    const entries = (await audit("entityType=RoleRequirement")).filter((e) => e.changes.roleId === role.id);
    expect(entries.map((e) => e.action)).toEqual(["Deleted", "Created"]);
    expect(entries[1].changes).toMatchObject({ certificationId: certification.id, requiredSince: "2026-03-16" });
  });

  it("records renewals and revocations with their actor", async () => {
    const certification = await t.api.certification();
    const employee = await t.api.newEmployee();
    const old = await t.api.record(employee.id, certification.id, "2025-06-01");
    const renewal = await t.api.as("hr2").record(employee.id, certification.id, Today);
    ok(await t.api.as("hr3").revoke(renewal.id));

    const oldEntries = await audit(`entityType=CertificationRecord&entityId=${old.id}`);
    const renewalEntries = await audit(`entityType=CertificationRecord&entityId=${renewal.id}`);
    expect(oldEntries.map((e) => [e.summary, e.actor])).toEqual([
      ["Status changed from Superseded to Active", "hr3"],
      ["Status changed from Active to Superseded", "hr2"],
      ["CertificationRecord created", "hr1"],
    ]);
    expect([renewalEntries[0].summary, renewalEntries[0].actor]).toEqual(["Status changed from Active to Revoked", "hr3"]);
    expect(renewalEntries[0].changes.revocationReason).toEqual({ from: null, to: "Recorded in error" });
  });

  it("records runs and the warnings they raise as the caller", async () => {
    const certification = await t.api.certification();
    const employee = await t.api.newEmployee();
    await t.api.recordValidUntil(employee.id, certification.id, addDays(Today, 3));
    const run = await t.api.as("officer1").run();

    const [entry] = await audit(`entityType=ComplianceRun&entityId=${run.id}`);
    expect([entry.action, entry.actor]).toEqual(["Created", "officer1"]);
    expect(entry.changes).toMatchObject({ trigger: "Manual", runDate: Today, expiryWarnings: 1 });
    const warned = await audit("entityType=CertificationRecord&action=Updated&actor=officer1");
    expect(warned.map((e) => e.summary)).toContain("Changed expiryWarningRaised");
  });

  it("gives retiring a certification and deactivating an employee clear summaries", async () => {
    const certification = await t.api.certification();
    const employee = await t.api.newEmployee();
    ok(await t.client.post(`/api/certifications/${certification.id}/retire`));
    ok(await t.client.post(`/api/employees/${employee.id}/deactivate`));
    expect((await audit(`entityType=Certification&entityId=${certification.id}&action=Updated`))[0].summary).toBe("Certification deactivated");
    expect((await audit(`entityType=Employee&entityId=${employee.id}&action=Updated`))[0].summary).toBe("Employee deactivated");
  });

  it("records anonymous when no actor is given", async () => {
    const department = created(await t.client.as(" ").post("/api/departments", { code: uniqueCode("D"), name: "Department" }));
    expect((await audit(`entityType=Department&entityId=${department.id}`)).map((e) => e.actor)).toEqual(["anonymous"]);
  });

  it("leaves no entries for refused requests", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const count = async () => (await t.client.getOk("/api/audit?pageSize=1")).totalCount;
    const before = await count();

    problem(await t.client.post(`/api/certifications/${certification.id}/retire`), 422);
    problem(await t.client.delete(`/api/roles/${role.id}/requirements/999999`), 422);
    problem(await t.api.postCertification(12, 30, certification.code), 409);

    expect(await count()).toBe(before);
  });
});

describe("problem details", () => {
  it("answer 404 for unknown records and routes", async () => {
    expect(problem(await t.client.get("/api/employees/424242"), 404)).toMatchObject({
      status: 404,
      title: "Not found.",
      detail: "Employee 424242 was not found.",
    });
    expect(problem(await t.client.get("/api/does-not-exist"), 404).detail).toBe("No endpoint answers GET /api/does-not-exist.");
    problem(await t.client.get("/api/employees/abc"), 404);
    problem(await t.client.get("/api/roles/0"), 404);
  });

  it("answer 400 with field errors for invalid input", async () => {
    const body = problem(await t.client.get(`/api/certifications?search=${"x".repeat(101)}`), 400);
    expect(body).toMatchObject({ status: 400, title: "One or more validation errors occurred." });
    expect(body.errors).toEqual({ search: ["Must be at most 100 characters."] });
  });

  it("answer 400 for unreadable bodies and unknown query values", async () => {
    expect(problem(await t.client.raw("POST", "/api/departments", "{ not json"), 400).title).toBe("The request could not be read.");
    expect(problem(await t.client.get("/api/records?status=Lost"), 400).errors).toEqual({
      status: ["Must be one of: Active, Expired, Superseded, Revoked."],
    });
    expect(problem(await t.client.raw("POST", "/api/roles", "[1]"), 400).errors.body).toEqual(["Must be an object."]);
  });

  it("answer 415 for a body that is not JSON", async () => {
    problem(await t.client.raw("POST", "/api/departments", "code=x", "application/x-www-form-urlencoded"), 415);
  });

  it("answer 422 with a code for broken business rules", async () => {
    const certification = await t.api.certification();
    const employee = await t.api.newEmployee();
    const body = problem(await t.api.postRecord(employee.id, certification.id, addDays(Today, 5)), 422);
    expect(body).toMatchObject({ status: 422, title: "A business rule was broken.", code: "issue_date_in_future" });
  });

  it("answer 409 with a code for invalid status changes", async () => {
    const certification = await t.api.certification();
    const employee = await t.api.newEmployee();
    const history = await t.api.record(employee.id, certification.id, "2023-01-01");
    ok(await t.api.revoke(history.id));
    expect(problem(await t.api.revoke(history.id), 409)).toMatchObject({
      title: "Invalid status transition.",
      code: "invalid_status_transition",
      detail: "CertificationRecord cannot move from Revoked to Revoked.",
    });
  });

  it("answer 409 for duplicates", async () => {
    const certification = await t.api.certification();
    expect(problem(await t.api.postCertification(12, 30, certification.code), 409).title).toBe("Conflict.");
  });
});
