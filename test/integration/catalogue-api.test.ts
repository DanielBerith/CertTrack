import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { addDays } from "../../src/domain/common/dates.js";
import { created, fieldErrors, ok, problem } from "./support/client.js";
import { startApp, Today, type TestApp } from "./support/harness.js";

let t: TestApp;

beforeAll(async () => {
  t = await startApp();
});

afterAll(async () => {
  await t.close();
});

describe("departments", () => {
  it("can be created, found and renamed", async () => {
    const department = created(await t.client.post("/api/departments", { code: "dept-x1", name: "Department X1" }));
    const renamed = ok(await t.client.put(`/api/departments/${department.id}`, { name: "Renamed" }));
    const found = await t.api.list("/api/departments?search=dept-x1");
    expect(department.code).toBe("DEPT-X1");
    expect(renamed.name).toBe("Renamed");
    expect(found.items.map((d: any) => d.id)).toEqual([department.id]);
    expect(await t.client.getOk(`/api/departments/${department.id}`)).toEqual(renamed);
  });

  it("have unique codes", async () => {
    const department = await t.api.department();
    const body = problem(await t.client.post("/api/departments", { code: department.code.toLowerCase(), name: "Copy" }), 409);
    expect(body.detail).toBe(`Department code ${department.code} is already in use.`);
  });
});

describe("certifications", () => {
  it("get a default renewal window", async () => {
    const yearly = await t.api.certification(12, null);
    const monthly = await t.api.certification(1, null);
    const permanent = await t.api.certification(null, 90);
    expect([yearly.renewalWindowDays, monthly.renewalWindowDays, permanent.renewalWindowDays]).toEqual([30, 26, 0]);
    expect(permanent.validityMonths).toBeNull();
    expect([yearly.isActive, yearly.requiredByRoles]).toEqual([true, 0]);
  });

  it("refuse a renewal window too long for the validity", async () => {
    expect(problem(await t.api.postCertification(2, 60), 422).code).toBe("renewal_window_too_long");
  });

  it("have unique codes", async () => {
    const certification = await t.api.certification();
    problem(await t.api.postCertification(12, 30, certification.code), 409);
  });

  it("can be filtered by expiry and activity", async () => {
    const permanent = await t.api.certification(null, null);
    const retired = await t.api.certification();
    ok(await t.client.post(`/api/certifications/${retired.id}/retire`));

    const neverExpiring = await t.api.list("/api/certifications?expires=false&pageSize=100");
    const expiring = await t.api.list("/api/certifications?expires=true&pageSize=100");
    const inactive = await t.api.list("/api/certifications?isActive=false&pageSize=100");
    const search = await t.api.list(`/api/certifications?search=${permanent.code}`);
    expect(neverExpiring.items.map((c: any) => c.id)).toContain(permanent.id);
    expect(neverExpiring.items.every((c: any) => c.validityMonths === null)).toBe(true);
    expect(expiring.items.every((c: any) => c.validityMonths !== null)).toBe(true);
    expect(inactive.items.map((c: any) => c.id)).toContain(retired.id);
    expect(inactive.items.every((c: any) => !c.isActive)).toBe(true);
    expect(search.items.map((c: any) => c.id)).toEqual([permanent.id]);
  });

  it("cannot be retired while a role requires them", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    expect(problem(await t.client.post(`/api/certifications/${certification.id}/retire`), 422).code).toBe("certification_still_required");
    expect((await t.client.getOk(`/api/certifications/${certification.id}`)).requiredByRoles).toBe(1);

    ok(await t.client.delete(`/api/roles/${role.id}/requirements/${certification.id}`));
    const retired = ok(await t.client.post(`/api/certifications/${certification.id}/retire`));
    const reinstated = ok(await t.client.post(`/api/certifications/${certification.id}/reinstate`));
    expect([retired.isActive, reinstated.isActive]).toEqual([false, true]);
  });

  it("cannot be required by a role once retired", async () => {
    const certification = await t.api.certification();
    ok(await t.client.post(`/api/certifications/${certification.id}/retire`));
    expect(problem(await t.api.postRole(certification.id), 422).code).toBe("certification_retired");
  });

  it("can change their details, keeping the window when none is given", async () => {
    const certification = await t.api.certification(12, 30);
    const updated = ok(await t.client.put(`/api/certifications/${certification.id}`, { name: "Renamed", validityMonths: 24 }));
    expect([updated.name, updated.validityMonths, updated.renewalWindowDays]).toEqual(["Renamed", 24, 30]);
  });

  it("move holders to expiring soon when the renewal window widens", async () => {
    const certification = await t.api.certification(12, 10);
    const role = await t.api.role(certification.id);
    const employee = await t.api.newEmployee(role.id);
    await t.api.recordValidUntil(employee.id, certification.id, addDays(Today, 20));
    expect((await t.api.getEmployee(employee.id)).complianceStatus).toBe("Compliant");

    ok(await t.client.put(`/api/certifications/${certification.id}`, { name: "Certification", validityMonths: 12, renewalWindowDays: 30 }));
    expect((await t.api.getEmployee(employee.id)).complianceStatus).toBe("ExpiringSoon");
  });
});

describe("roles", () => {
  it("list their requirements and how many employees hold them", async () => {
    const firstAid = await t.api.certification(36, 60);
    const induction = await t.api.certification(null, null);
    const role = await t.api.role(firstAid.id, induction.id);
    await t.api.newEmployee(role.id);
    await t.api.newEmployee(role.id);

    const found = await t.client.getOk(`/api/roles/${role.id}`);
    expect(found.employeeCount).toBe(2);
    expect(found.requirements.map((r: any) => r.certificationId).sort()).toEqual([firstAid.id, induction.id].sort());
    expect(found.requirements.every((r: any) => r.requiredSince === Today)).toBe(true);
    expect(found.requirements.find((r: any) => r.certificationId === firstAid.id).validityMonths).toBe(36);
  });

  it("can be found by a certification they require", async () => {
    const certification = await t.api.certification();
    const requiring = await t.api.role(certification.id);
    await t.api.role();
    const roles = await t.api.list(`/api/roles?certificationId=${certification.id}`);
    expect(roles.items.map((r: any) => r.id)).toEqual([requiring.id]);
  });

  it("can be renamed and deleted while nobody holds them", async () => {
    const role = await t.api.role();
    const updated = ok(await t.client.put(`/api/roles/${role.id}`, { name: "Renamed", description: "What it does" }));
    const deleted = await t.client.delete(`/api/roles/${role.id}`);
    expect([updated.name, updated.description]).toEqual(["Renamed", "What it does"]);
    expect(deleted.status).toBe(204);
    problem(await t.client.get(`/api/roles/${role.id}`), 404);
  });

  it("cannot be deleted while someone holds them", async () => {
    const role = await t.api.role();
    await t.api.newEmployee(role.id);
    const body = problem(await t.client.delete(`/api/roles/${role.id}`), 422);
    expect(body.code).toBe("role_in_use");
    expect(body.detail).toBe(`Role ${role.code} is held by 1 employee(s) and cannot be deleted.`);
  });

  it("cannot require the same certification twice or an unknown one", async () => {
    const certification = await t.api.certification();
    const role = await t.api.role(certification.id);
    const twice = problem(await t.client.post(`/api/roles/${role.id}/requirements`, { certificationId: certification.id }), 422);
    const unknown = problem(await t.client.post(`/api/roles/${role.id}/requirements`, { certificationId: 999_999 }), 404);
    const notRequired = problem(await t.client.delete(`/api/roles/${role.id}/requirements/999999`), 422);
    expect(twice.code).toBe("already_required");
    expect(unknown.detail).toBe("Certification 999999 was not found.");
    expect(notRequired.code).toBe("not_required");
  });

  it("make their employees non-compliant at once when a requirement is added", async () => {
    const role = await t.api.role();
    const employee = await t.api.newEmployee(role.id);
    expect(employee.complianceStatus).toBe("Compliant");

    const certification = await t.api.certification();
    const withRequirement = ok(await t.client.post(`/api/roles/${role.id}/requirements`, { certificationId: certification.id }));
    const afterAdding = await t.api.getEmployee(employee.id);
    ok(await t.client.delete(`/api/roles/${role.id}/requirements/${certification.id}`));
    const afterRemoving = await t.api.getEmployee(employee.id);

    expect(withRequirement.requirements.map((r: any) => r.certificationId)).toEqual([certification.id]);
    expect([afterAdding.complianceStatus, afterRemoving.complianceStatus]).toEqual(["NonCompliant", "Compliant"]);
  });
});

describe("catalogue requests", () => {
  it("are validated", async () => {
    const department = problem(await t.client.post("/api/departments", { code: "A B", name: "" }), 400);
    const certification = problem(await t.api.postCertification(0, -1), 400);
    const role = problem(await t.api.postRole(1, 1), 400);
    expect(fieldErrors(department, "code")).toEqual(["Can only contain letters, digits and dashes."]);
    expect(fieldErrors(department, "name")).toEqual(["Required."]);
    expect(fieldErrors(certification, "validityMonths")).toEqual(["Must be between 1 and 120."]);
    expect(fieldErrors(certification, "renewalWindowDays")).toEqual(["Must be between 0 and 365."]);
    expect(fieldErrors(role, "certificationIds")).toEqual(["Must not repeat an item."]);
  });

  it("report unknown records", async () => {
    expect(problem(await t.client.get("/api/departments/999999"), 404).detail).toBe("Department 999999 was not found.");
    expect(problem(await t.client.put("/api/certifications/999999", { name: "Name" }), 404).detail).toBe("Certification 999999 was not found.");
    expect(problem(await t.client.delete("/api/roles/999999"), 404).detail).toBe("Role 999999 was not found.");
  });
});
