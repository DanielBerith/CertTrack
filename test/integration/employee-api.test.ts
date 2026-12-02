import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { fieldErrors, ok, problem, uniqueCode } from "./support/client.js";
import { startApp, Today, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeAll(async () => {
  t = await startApp();
});

afterAll(async () => {
  await t.close();
});

describe("employees", () => {
  it("are assessed straight away", async () => {
    const department = await t.api.department();
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const response = await t.api.postEmployee(department.id, role.id);
    const employee = response.body;

    expect(response.status).toBe(201);
    expect(response.location).toBe(`/api/employees/${employee.id}`);
    expect(employee.departmentCode).toBe(department.code);
    expect(employee.roles.map((r: any) => [r.code, r.assignedOn])).toEqual([[role.code, Today]]);
    expect([employee.complianceStatus, employee.complianceChangedOn, employee.isActive]).toEqual(["NonCompliant", Today, true]);
  });

  it("are compliant without roles", async () => {
    const employee = await t.api.newEmployee();
    expect([employee.complianceStatus, employee.roles]).toEqual(["Compliant", []]);
  });

  it("have unique numbers and email addresses", async () => {
    const existing = await t.api.newEmployee();
    const base = { displayName: "Employee", departmentId: existing.departmentId };
    const sameNumber = problem(await t.client.post("/api/employees", { ...base, employeeNumber: existing.employeeNumber, email: "other@example.com" }), 409);
    const sameEmail = problem(
      await t.client.post("/api/employees", { ...base, employeeNumber: uniqueCode("E"), email: existing.email.toUpperCase() }),
      409,
    );
    expect(sameNumber.detail).toBe(`Employee number ${existing.employeeNumber} is already in use.`);
    expect(sameEmail.detail).toBe(`Email address ${existing.email} is already in use.`);
  });

  it("need a known department and known roles", async () => {
    const department = await t.api.department();
    expect(problem(await t.api.postEmployee(999_999), 404).detail).toBe("Department 999999 was not found.");
    expect(problem(await t.api.postEmployee(department.id, 999_999), 404).detail).toBe("Role 999999 was not found.");
  });

  it("can change their details while keeping the email unique", async () => {
    const employee = await t.api.newEmployee();
    const other = await t.api.newEmployee();
    const department = await t.api.department();
    const updated = ok(await t.client.put(`/api/employees/${employee.id}`, { displayName: "Renamed", email: employee.email, departmentId: department.id }));
    expect([updated.displayName, updated.departmentId, updated.departmentCode]).toEqual(["Renamed", department.id, department.code]);
    problem(await t.client.put(`/api/employees/${employee.id}`, { displayName: "Renamed", email: other.email, departmentId: department.id }), 409);
  });

  it("change compliance when roles are assigned and removed", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const employee = await t.api.newEmployee();
    const assigned = ok(await t.client.post(`/api/employees/${employee.id}/roles`, { roleId: role.id }));
    const removed = ok(await t.client.delete(`/api/employees/${employee.id}/roles/${role.id}`));
    expect([assigned.complianceStatus, removed.complianceStatus]).toEqual(["NonCompliant", "Compliant"]);
    expect(removed.roles).toEqual([]);
  });

  it("get a role once and lose only a role they hold", async () => {
    const role = await t.api.role();
    const employee = await t.api.newEmployee(role.id);
    expect(problem(await t.client.post(`/api/employees/${employee.id}/roles`, { roleId: role.id }), 422).code).toBe("role_already_assigned");
    expect(problem(await t.client.delete(`/api/employees/${employee.id}/roles/999999`), 422).code).toBe("role_not_assigned");
  });

  it("are not tracked while deactivated", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const employee = await t.api.newEmployee(role.id);
    const inactive = ok(await t.client.post(`/api/employees/${employee.id}/deactivate`));
    const refused = problem(await t.api.postRecord(employee.id, certification.id, Today), 422);
    const removed = ok(await t.client.delete(`/api/employees/${employee.id}/roles/${role.id}`));
    const active = ok(await t.client.post(`/api/employees/${employee.id}/activate`));

    expect([inactive.isActive, inactive.complianceStatus]).toEqual([false, null]);
    expect(refused.code).toBe("employee_inactive");
    expect(removed.complianceStatus).toBeNull();
    expect([active.isActive, active.complianceStatus]).toEqual([true, "Compliant"]);
  });

  it("come back non-compliant when activated without what their roles need", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const employee = await t.api.newEmployee(role.id);
    ok(await t.client.post(`/api/employees/${employee.id}/deactivate`));
    expect(ok(await t.client.post(`/api/employees/${employee.id}/activate`)).complianceStatus).toBe("NonCompliant");
  });

  it("cannot be deactivated twice", async () => {
    const employee = await t.api.newEmployee();
    ok(await t.client.post(`/api/employees/${employee.id}/deactivate`));
    expect(problem(await t.client.post(`/api/employees/${employee.id}/deactivate`), 422).code).toBe("employee_already_inactive");
  });

  it("can be filtered by department, role, status and activity", async () => {
    const department = await t.api.department();
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const nonCompliant = await t.api.employee(department.id, role.id);
    const compliant = await t.api.employee(department.id);
    const inactive = await t.api.employee(department.id);
    ok(await t.client.post(`/api/employees/${inactive.id}/deactivate`));

    const inDepartment = await t.api.list(`/api/employees?departmentId=${department.id}`);
    const withRole = await t.api.list(`/api/employees?roleId=${role.id}`);
    const failing = await t.api.list(`/api/employees?departmentId=${department.id}&complianceStatus=NonCompliant`);
    const active = await t.api.list(`/api/employees?departmentId=${department.id}&isActive=true`);
    const search = await t.api.list(`/api/employees?search=${compliant.email}`);

    expect(inDepartment.totalCount).toBe(3);
    expect(withRole.items.map((e: any) => e.id)).toEqual([nonCompliant.id]);
    expect(failing.items.map((e: any) => e.id)).toEqual([nonCompliant.id]);
    expect(active.items.map((e: any) => e.id).sort()).toEqual([compliant.id, nonCompliant.id].sort());
    expect(search.items.map((e: any) => e.id)).toEqual([compliant.id]);
  });

  it("are listed in pages by employee number", async () => {
    const department = await t.api.department();
    for (let i = 0; i < 3; i++) {
      await t.api.employee(department.id);
    }
    const first = await t.api.list(`/api/employees?departmentId=${department.id}&pageSize=2`);
    const second = await t.api.list(`/api/employees?departmentId=${department.id}&pageSize=2&page=2`);
    expect([first.totalCount, first.totalPages, first.hasNextPage]).toEqual([3, 2, true]);
    expect(second.items).toHaveLength(1);
    const numbers = [...first.items, ...second.items].map((e: any) => e.employeeNumber);
    expect(numbers).toEqual([...numbers].sort());
  });

  it("take search wildcards literally", async () => {
    await t.api.newEmployee();
    expect((await t.api.list("/api/employees?search=%25")).totalCount).toBe(0);
  });
});

describe("employee requests", () => {
  it("are validated", async () => {
    const create = problem(await t.client.post("/api/employees", { employeeNumber: "", displayName: "Employee", email: "employee@", roleIds: [1, 1] }), 400);
    const query = problem(await t.client.get("/api/employees?pageSize=0"), 400);
    expect(fieldErrors(create, "employeeNumber")).toEqual(["Required."]);
    expect(fieldErrors(create, "email")).toEqual(["Must be a valid email address."]);
    expect(fieldErrors(create, "departmentId")).toEqual(["Required."]);
    expect(fieldErrors(create, "roleIds")).toEqual(["Must not repeat an item."]);
    expect(fieldErrors(query, "pageSize")).toEqual(["Must be between 1 and 100."]);
  });

  it("report unknown employees", async () => {
    expect(problem(await t.client.get("/api/employees/999999"), 404).detail).toBe("Employee 999999 was not found.");
    expect(problem(await t.client.post("/api/employees/999999/activate"), 404).detail).toBe("Employee 999999 was not found.");
  });
});
