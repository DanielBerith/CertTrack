import { expect } from "vitest";
import { Certification } from "../../../src/domain/certifications/certification.js";
import { addDays, addMonths, type DateOnly } from "../../../src/domain/common/dates.js";
import type { AggregateRoot, DomainEvent } from "../../../src/domain/common/entity.js";
import { BusinessRuleError } from "../../../src/domain/common/errors.js";
import type { RecordSnapshot, RequiredCertification } from "../../../src/domain/compliance/compliance-calculator.js";
import { Employee } from "../../../src/domain/employees/employee.js";
import { CertificationRecord } from "../../../src/domain/records/certification-record.js";
import { Role } from "../../../src/domain/roles/role.js";

export const Now = new Date("2026-03-16T09:00:00Z");
export const Today: DateOnly = "2026-03-16";
export const Warehouse = 1;
export const Laboratory = 2;

export function certification(id: number, validityMonths: number | null = 12, renewalWindowDays = 30, code = "CERT"): Certification {
  const created = Certification.create(`${code}${id}`, `Certification ${id}`, validityMonths, renewalWindowDays, Now);
  created.assignId(id);
  return created;
}

export function role(id: number, ...required: Certification[]): Role {
  const created = Role.create(`ROLE${id}`, `Role ${id}`, null, Now);
  created.assignId(id);
  for (const c of required) {
    created.require(c, Today);
  }
  return created;
}

export function employee(id = 1, departmentId = Warehouse, ...roleIds: number[]): Employee {
  const label = String(id).padStart(3, "0");
  const created = Employee.create(`E${label}`, { displayName: `Employee ${label}`, email: `employee${label}@example.com`, departmentId }, Now);
  created.assignId(id);
  for (const roleId of roleIds) {
    created.assignRole(roleId, Today);
  }
  return created;
}

/** A certificate recorded on <today> for <c>, issued on <issueDate>. */
export function record(id: number, c: Certification, issueDate: DateOnly, options: { employeeId?: number; today?: DateOnly; recordedAt?: Date } = {}): CertificationRecord {
  const created = CertificationRecord.create(options.employeeId ?? 1, c, issueDate, null, "hr1", options.today ?? Today, options.recordedAt ?? Now);
  created.assignId(id);
  return created;
}

/** A certificate of <c> whose last valid day is <validUntil>, recorded on its issue date. */
export function recordValidUntil(id: number, c: Certification, validUntil: DateOnly, employeeId = 1): CertificationRecord {
  const issueDate = addMonths(addDays(validUntil, 1), -(c.validityMonths ?? 0));
  const created = record(id, c, issueDate, { employeeId, today: issueDate });
  expect(created.validUntil).toBe(validUntil);
  return created;
}

export function snapshot(recordId: number, certificationId: number, issueDate: DateOnly, validUntil: DateOnly | null, revoked = false): RecordSnapshot {
  return { recordId, certificationId, issueDate, validUntil, isRevoked: revoked };
}

export function required(certificationId: number, renewalWindowDays = 30): RequiredCertification {
  return { certificationId, renewalWindowDays };
}

export function ruleError(act: () => unknown): BusinessRuleError {
  try {
    act();
  } catch (error) {
    expect(error).toBeInstanceOf(BusinessRuleError);
    return error as BusinessRuleError;
  }
  throw new Error("Expected a business rule error.");
}

export function singleEvent<E extends DomainEvent>(aggregate: AggregateRoot): E {
  const events = aggregate.dequeueEvents();
  expect(events).toHaveLength(1);
  return events[0] as E;
}
