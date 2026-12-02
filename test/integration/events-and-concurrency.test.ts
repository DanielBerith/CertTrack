import { eq } from "drizzle-orm";
import { afterAll, beforeAll, beforeEach, describe, expect, it } from "vitest";
import { ConflictError } from "../../src/application/common/errors.js";
import type { EmployeeNonCompliant } from "../../src/domain/compliance/compliance-events.js";
import { ChangeTracker } from "../../src/infrastructure/persistence/change-tracker.js";
import { createRepositories } from "../../src/infrastructure/persistence/repositories.js";
import { employees } from "../../src/infrastructure/persistence/schema.js";
import { ok, problem } from "./support/client.js";
import { startApp, StartTime, Today, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeAll(async () => {
  t = await startApp();
});

afterAll(async () => {
  await t.close();
});

beforeEach(() => t.events.clear());

const nonCompliantEventsFor = (employeeId: number) =>
  t.events.received<EmployeeNonCompliant>("EmployeeNonCompliant").filter((e) => e.employeeId === employeeId);

const versionOf = (id: number) => t.database.db.select({ version: employees.version }).from(employees).where(eq(employees.id, id)).get()?.version;

function session(actor: string) {
  const tracker = new ChangeTracker(t.database.db, actor, t.clock.now());
  return { tracker, repositories: createRepositories({ db: t.database.db, tracker, now: t.clock.now() }) };
}

describe("domain events", () => {
  it("announce falling out of compliance once, with what is missing", async () => {
    const first = await t.api.certification();
    const second = await t.api.certification();
    const role = await t.api.role(first.id);
    const employee = await t.api.newEmployee();
    ok(await t.client.post(`/api/employees/${employee.id}/roles`, { roleId: role.id }));
    ok(await t.client.post(`/api/roles/${role.id}/requirements`, { certificationId: second.id }));

    expect(nonCompliantEventsFor(employee.id)).toEqual([
      {
        type: "EmployeeNonCompliant",
        employeeId: employee.id,
        departmentId: employee.departmentId,
        missingCertificationIds: [first.id],
        expiredCertificationIds: [],
        occurredAt: StartTime,
      },
    ]);
  });

  it("announce falling out again after recovering", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const employee = await t.api.newEmployee(role.id);
    const record = await t.api.record(employee.id, certification.id, Today);
    ok(await t.api.revoke(record.id));
    expect(nonCompliantEventsFor(employee.id)).toHaveLength(2);
  });

  it("are not raised for a refused request", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const employee = await t.api.newEmployee();
    problem(await t.api.postEmployee(employee.departmentId, role.id, role.id), 400);
    const duplicate = { employeeNumber: employee.employeeNumber, displayName: "Copy", email: "copy@example.com", departmentId: employee.departmentId, roleIds: [role.id] };
    problem(await t.client.post("/api/employees", duplicate), 409);
    expect(t.events.received("EmployeeNonCompliant")).toEqual([]);
  });

  it("are not raised by a run that only records what was already known", async () => {
    const certification = await t.api.certification();
    await t.api.newEmployee((await t.api.role(certification.id)).id);
    t.events.clear();
    expect((await t.api.run()).newlyNonCompliant).toBe(0);
    expect(t.events.received("EmployeeNonCompliant")).toEqual([]);
  });
});

describe("concurrency", () => {
  it("moves an employee's version on when only their roles change", async () => {
    const role = await t.api.role();
    const employee = await t.api.newEmployee();
    const before = versionOf(employee.id) as number;
    ok(await t.client.post(`/api/employees/${employee.id}/roles`, { roleId: role.id }));
    expect((await t.api.getEmployee(employee.id)).complianceStatus).toBe("Compliant");
    expect(versionOf(employee.id)).toBe(before + 1);
  });

  it("refuses to save a stale copy of an employee", async () => {
    const role = await t.api.role();
    const employee = await t.api.newEmployee();
    const stale = session("hr2");
    const copy = stale.repositories.employees.get(employee.id)!;

    ok(await t.client.post(`/api/employees/${employee.id}/roles`, { roleId: role.id }));
    copy.updateDetails({ displayName: "Changed meanwhile", email: copy.email, departmentId: copy.departmentId });

    expect(() => stale.tracker.flush()).toThrow(ConflictError);
    expect(() => stale.tracker.flush()).toThrow(`Employee ${employee.id} was changed by someone else; reload it and try again.`);
    expect((await t.api.getEmployee(employee.id)).displayName).toBe(employee.displayName);
  });

  it("never loses a role assigned at the same time as another", async () => {
    const roles = [];
    for (let i = 0; i < 4; i++) {
      roles.push(await t.api.role());
    }
    const employee = await t.api.newEmployee();
    const responses = await Promise.all(roles.map((role) => t.client.as("hr2").post(`/api/employees/${employee.id}/roles`, { roleId: role.id })));

    expect(responses.every((r) => r.status === 200 || r.status === 409)).toBe(true);
    const assigned = responses.filter((r) => r.status === 200).length;
    expect(assigned).toBeGreaterThanOrEqual(1);
    expect((await t.api.getEmployee(employee.id)).roles).toHaveLength(assigned);
  });

  it("keeps every certificate recorded for one employee at the same time", async () => {
    const certifications = [];
    for (let i = 0; i < 4; i++) {
      certifications.push((await t.api.certification()).id);
    }
    const employee = await t.api.newEmployee();
    const responses = await Promise.all(certifications.map((id) => t.api.postRecord(employee.id, id, Today)));
    expect(responses.map((r) => r.status)).toEqual([201, 201, 201, 201]);
    expect((await t.api.list(`/api/records?employeeId=${employee.id}`)).totalCount).toBe(4);
  });
});
