import { Certification } from "../../domain/certifications/certification.js";
import type { ComplianceStatus } from "../../domain/compliance/compliance-calculator.js";
import { ComplianceRun, type RunTrigger } from "../../domain/compliance/compliance-run.js";
import { Department } from "../../domain/departments/department.js";
import { Employee, EmployeeRole } from "../../domain/employees/employee.js";
import { CertificationRecord, type RecordStatus } from "../../domain/records/certification-record.js";
import { Role, RoleRequirement } from "../../domain/roles/role.js";
import type { AggregateMapping, ChildMapping } from "./change-tracker.js";
import {
  certificationRecords,
  certifications,
  complianceRuns,
  departments,
  employeeRoles,
  employees,
  roleRequirements,
  roles,
} from "./schema.js";

type DepartmentRow = typeof departments.$inferSelect;
type CertificationRow = typeof certifications.$inferSelect;
type RoleRow = typeof roles.$inferSelect;
type RequirementRow = typeof roleRequirements.$inferSelect;
type EmployeeRow = typeof employees.$inferSelect;
type EmployeeRoleRow = typeof employeeRoles.$inferSelect;
type RecordRow = typeof certificationRecords.$inferSelect;
type RunRow = typeof complianceRuns.$inferSelect;

function iso(moment: Date | null): string | null {
  return moment === null ? null : moment.toISOString();
}

export const departmentMapping: AggregateMapping<Department> = {
  entityType: "Department",
  table: departments,
  row: (d) => ({ code: d.code, name: d.name, createdAt: d.createdAt.toISOString() }),
};

export function restoreDepartment(row: DepartmentRow): Department {
  return Department.restore({ ...row, createdAt: new Date(row.createdAt) });
}

export const certificationMapping: AggregateMapping<Certification> = {
  entityType: "Certification",
  table: certifications,
  row: (c) => ({
    code: c.code,
    name: c.name,
    validityMonths: c.validityMonths,
    renewalWindowDays: c.renewalWindowDays,
    isActive: c.isActive,
    createdAt: c.createdAt.toISOString(),
  }),
};

export function restoreCertification(row: CertificationRow): Certification {
  return Certification.restore({ ...row, createdAt: new Date(row.createdAt) });
}

const requirementMapping: ChildMapping<Role> = {
  entityType: "RoleRequirement",
  table: roleRequirements,
  rows: (role) =>
    role.requirements.map((q) => ({
      entity: q,
      row: { roleId: role.id, certificationId: q.certificationId, requiredSince: q.requiredSince },
    })),
};

export const roleMapping: AggregateMapping<Role> = {
  entityType: "Role",
  table: roles,
  row: (r) => ({ code: r.code, name: r.name, description: r.description, createdAt: r.createdAt.toISOString() }),
  children: [requirementMapping],
};

export function restoreRole(row: RoleRow, requirements: readonly RequirementRow[]): Role {
  return Role.restore(
    { ...row, createdAt: new Date(row.createdAt) },
    requirements.map((q) => new RoleRequirement(q.id, q.certificationId, q.requiredSince)),
  );
}

const employeeRoleMapping: ChildMapping<Employee> = {
  entityType: "EmployeeRole",
  table: employeeRoles,
  rows: (employee) =>
    employee.roles.map((r) => ({ entity: r, row: { employeeId: employee.id, roleId: r.roleId, assignedOn: r.assignedOn } })),
};

export const employeeMapping: AggregateMapping<Employee> = {
  entityType: "Employee",
  table: employees,
  row: (e) => ({
    employeeNumber: e.employeeNumber,
    displayName: e.displayName,
    email: e.email,
    departmentId: e.departmentId,
    isActive: e.isActive,
    complianceStatus: e.complianceStatus,
    complianceChangedOn: e.complianceChangedOn,
    createdAt: e.createdAt.toISOString(),
  }),
  children: [employeeRoleMapping],
};

export function restoreEmployee(row: EmployeeRow, roleRows: readonly EmployeeRoleRow[]): Employee {
  return Employee.restore(
    { ...row, complianceStatus: row.complianceStatus as ComplianceStatus | null, createdAt: new Date(row.createdAt) },
    roleRows.map((r) => new EmployeeRole(r.id, r.roleId, r.assignedOn)),
  );
}

export const recordMapping: AggregateMapping<CertificationRecord> = {
  entityType: "CertificationRecord",
  table: certificationRecords,
  row: (r) => ({
    employeeId: r.employeeId,
    certificationId: r.certificationId,
    issueDate: r.issueDate,
    validUntil: r.validUntil,
    certificateNumber: r.certificateNumber,
    status: r.status,
    recordedBy: r.recordedBy,
    recordedAt: r.recordedAt.toISOString(),
    expiryWarningRaised: r.expiryWarningRaised,
    supersededOn: r.supersededOn,
    revokedBy: r.revokedBy,
    revokedAt: iso(r.revokedAt),
    revocationReason: r.revocationReason,
  }),
};

export function restoreRecord(row: RecordRow): CertificationRecord {
  return CertificationRecord.restore({
    ...row,
    status: row.status as RecordStatus,
    recordedAt: new Date(row.recordedAt),
    revokedAt: row.revokedAt === null ? null : new Date(row.revokedAt),
  });
}

export const runMapping: AggregateMapping<ComplianceRun> = {
  entityType: "ComplianceRun",
  table: complianceRuns,
  row: (r) => ({ runDate: r.runDate, trigger: r.trigger, runBy: r.runBy, ranAt: r.ranAt.toISOString(), ...r.summary }),
};

export function restoreRun(row: RunRow): ComplianceRun {
  const { id, version, runDate, trigger, runBy, ranAt, ...summary } = row;
  return ComplianceRun.restore({ id, version, runDate, trigger: trigger as RunTrigger, runBy, ranAt: new Date(ranAt), summary });
}
