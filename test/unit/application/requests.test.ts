import { describe, expect, it } from "vitest";
import type { z } from "zod";
import { createCertificationRequest, updateCertificationRequest } from "../../../src/application/catalogue/certification-service.js";
import { createDepartmentRequest, renameDepartmentRequest } from "../../../src/application/catalogue/department-service.js";
import { addRequirementRequest, createRoleRequest, roleQuery, updateRoleRequest } from "../../../src/application/catalogue/role-service.js";
import { RequestValidationError } from "../../../src/application/common/errors.js";
import { parse } from "../../../src/application/common/validation.js";
import { complianceRunQuery } from "../../../src/application/compliance/compliance-run-service.js";
import { complianceQuery, gapQuery, reportQuery } from "../../../src/application/compliance/compliance-service.js";
import { assignRoleRequest, createEmployeeRequest, employeeQuery, updateEmployeeRequest } from "../../../src/application/employees/employee-service.js";
import { createRecordRequest, recordQuery, revokeRecordRequest } from "../../../src/application/records/record-service.js";
import { addDays } from "../../../src/domain/common/dates.js";
import { Today } from "../support/test-data.js";

function errorsOf(schema: z.ZodType, input: unknown): Record<string, string[]> {
  try {
    parse(schema, input);
    return {};
  } catch (error) {
    expect(error).toBeInstanceOf(RequestValidationError);
    return (error as RequestValidationError).errors;
  }
}

const ids = (count: number) => Array.from({ length: count }, (_, i) => i + 1);

describe("department requests", () => {
  it("accept a complete department", () => {
    expect(errorsOf(createDepartmentRequest, { code: "WH", name: "Warehouse" })).toEqual({});
    expect(errorsOf(renameDepartmentRequest, { name: "Main warehouse" })).toEqual({});
  });

  it("need a code of letters, digits and dashes and a name", () => {
    expect(errorsOf(createDepartmentRequest, { code: "W H", name: null })).toEqual({
      code: ["Can only contain letters, digits and dashes."],
      name: ["Required."],
    });
  });
});

describe("certification requests", () => {
  it("may leave out the validity and window", () => {
    expect(parse(createCertificationRequest, { code: "INDUCTION", name: "Induction" })).toEqual({
      code: "INDUCTION",
      name: "Induction",
      validityMonths: null,
      renewalWindowDays: null,
    });
    expect(errorsOf(updateCertificationRequest, { name: "Induction", validityMonths: 12, renewalWindowDays: 30 })).toEqual({});
  });

  it("limit the validity and window", () => {
    expect(errorsOf(createCertificationRequest, { code: "CERT", name: "Name", validityMonths: 121, renewalWindowDays: 366 })).toEqual({
      validityMonths: ["Must be between 1 and 120."],
      renewalWindowDays: ["Must be between 0 and 365."],
    });
    expect(errorsOf(updateCertificationRequest, { name: "Name", validityMonths: 1.5 })).toEqual({ validityMonths: ["Must be a whole number."] });
  });

  it("refuse a code longer than 30 characters", () => {
    expect(errorsOf(createCertificationRequest, { code: "A".repeat(31), name: "Name" })).toEqual({ code: ["Must be at most 30 characters."] });
  });
});

describe("role requests", () => {
  it("list each certification once by positive id", () => {
    expect(errorsOf(createRoleRequest, { code: "OFFICE", name: "Office staff", certificationIds: [1, 2] })).toEqual({});
    expect(errorsOf(createRoleRequest, { code: "OFFICE", name: "Office", certificationIds: [1, 1] })).toEqual({
      certificationIds: ["Must not repeat an item."],
    });
    expect(errorsOf(createRoleRequest, { code: "OFFICE", name: "Office", certificationIds: [0] })).toEqual({
      certificationIds: ["Must contain positive numbers."],
    });
  });

  it("require at most 50 certifications", () => {
    expect(errorsOf(createRoleRequest, { code: "OFFICE", name: "Office", certificationIds: ids(51) })).toEqual({
      certificationIds: ["Can have at most 50 items."],
    });
  });

  it("check their fields", () => {
    expect(errorsOf(updateRoleRequest, { name: "Name", description: "x".repeat(501) })).toEqual({ description: ["Must be at most 500 characters."] });
    expect(errorsOf(addRequirementRequest, { certificationId: null })).toEqual({ certificationId: ["Required."] });
    expect(errorsOf(roleQuery, { certificationId: "-1" })).toEqual({ certificationId: ["Must be a positive number."] });
  });
});

describe("employee requests", () => {
  it("accept a complete employee", () => {
    const input = { employeeNumber: "E-100", displayName: "Employee 100", email: "employee100@example.com", departmentId: 1, roleIds: [1, 2] };
    expect(errorsOf(createEmployeeRequest, input)).toEqual({});
  });

  it("need a valid email and a department", () => {
    expect(errorsOf(createEmployeeRequest, { employeeNumber: "E 100", displayName: "", email: "not-an-email" })).toEqual({
      employeeNumber: ["Can only contain letters, digits and dashes."],
      displayName: ["Required."],
      email: ["Must be a valid email address."],
      departmentId: ["Required."],
    });
  });

  it("allow at most 10 roles on creation", () => {
    const input = { employeeNumber: "E1", displayName: "Employee", email: "employee1@example.com", departmentId: 1, roleIds: ids(11) };
    expect(errorsOf(createEmployeeRequest, input)).toEqual({ roleIds: ["Can have at most 10 items."] });
  });

  it("check updates, role requests and queries", () => {
    expect(errorsOf(updateEmployeeRequest, { displayName: "Employee", email: "a@b", departmentId: 1 })).toEqual({ email: ["Must be a valid email address."] });
    expect(errorsOf(assignRoleRequest, {})).toEqual({ roleId: ["Required."] });
    expect(errorsOf(employeeQuery, { complianceStatus: "Unknown" })).toEqual({
      complianceStatus: ["Must be one of: Compliant, ExpiringSoon, NonCompliant."],
    });
    expect(errorsOf(employeeQuery, { pageSize: "101" })).toEqual({ pageSize: ["Must be between 1 and 100."] });
    expect(parse(employeeQuery, { complianceStatus: "noncompliant", isActive: "true" })).toEqual({ complianceStatus: "NonCompliant", isActive: true });
  });
});

describe("record requests", () => {
  it("need an employee, a certification and an issue date", () => {
    expect(errorsOf(createRecordRequest, { certificationId: 0, certificateNumber: "9".repeat(51) })).toEqual({
      employeeId: ["Required."],
      certificationId: ["Must be a positive number."],
      issueDate: ["Required."],
      certificateNumber: ["Must be at most 50 characters."],
    });
  });

  it("refuse an issue date before 2000", () => {
    expect(errorsOf(createRecordRequest, { employeeId: 1, certificationId: 1, issueDate: "1999-12-31" })).toEqual({
      issueDate: ["Must be between 2000-01-01 and 2100-12-31."],
    });
  });

  it("need a reason to revoke", () => {
    expect(errorsOf(revokeRecordRequest, { reason: "  " })).toEqual({ reason: ["Required."] });
  });

  it("need a known status and a date range in order", () => {
    expect(errorsOf(recordQuery, { status: "Lost" })).toEqual({ status: ["Must be one of: Active, Expired, Superseded, Revoked."] });
    expect(errorsOf(recordQuery, { validUntilFrom: Today, validUntilTo: addDays(Today, -1) })).toEqual({
      validUntilTo: ["Must be on or after validUntilFrom."],
    });
  });
});

describe("compliance queries", () => {
  it.each([
    [0, true],
    [365, true],
    [366, false],
    [-1, false],
  ])("look from today up to a year ahead: %i days is %s", (days, valid) => {
    const errors = errorsOf(complianceQuery(Today), { asOf: addDays(Today, days) });
    expect(errors).toEqual(valid ? {} : { asOf: ["Must be between today (2026-03-16) and 2027-03-16."] });
  });

  it("report a date that cannot be read once", () => {
    expect(errorsOf(complianceQuery(Today), { asOf: "2026-02-30" })).toEqual({ asOf: ["Must be a date in the form yyyy-mm-dd."] });
  });

  it("check the report and gap filters", () => {
    expect(errorsOf(reportQuery(Today), { departmentId: "1", roleId: "2" })).toEqual({});
    expect(errorsOf(reportQuery(Today), { departmentId: "0" })).toEqual({ departmentId: ["Must be a positive number."] });
    expect(errorsOf(gapQuery(Today), { state: "missing" })).toEqual({});
    expect(errorsOf(gapQuery(Today), { certificationId: "-2" })).toEqual({ certificationId: ["Must be a positive number."] });
  });

  it("do not take valid requirements as gaps", () => {
    expect(errorsOf(gapQuery(Today), { state: "Valid" })).toEqual({ state: ["Must be one of: Missing, Expired, ExpiringSoon."] });
  });

  it("check run dates and triggers", () => {
    expect(errorsOf(complianceRunQuery, { trigger: "Hourly" })).toEqual({ trigger: ["Must be one of: Manual, Scheduled."] });
    expect(errorsOf(complianceRunQuery, { from: Today, to: addDays(Today, -1) })).toEqual({ to: ["Must be on or after from."] });
    expect(errorsOf(complianceRunQuery, { from: Today, to: Today, trigger: "Manual" })).toEqual({});
  });
});
