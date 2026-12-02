import type { Certification } from "../domain/certifications/certification.js";
import type { DateOnly } from "../domain/common/dates.js";
import { NotFoundError } from "../domain/common/errors.js";
import type { ComplianceStatus, RecordSnapshot } from "../domain/compliance/compliance-calculator.js";
import type { ComplianceRun, RunTrigger } from "../domain/compliance/compliance-run.js";
import type { Department } from "../domain/departments/department.js";
import type { Employee } from "../domain/employees/employee.js";
import type { CertificationRecord, RecordStatus } from "../domain/records/certification-record.js";
import type { Role } from "../domain/roles/role.js";
import type { AuditRepositories } from "./audit/audit-service.js";
import type { PageRequest, Paged } from "./common/paging.js";
import type { UnitOfWork } from "./common/ports.js";

export interface DepartmentFilter extends PageRequest {
  search?: string | undefined;
}

export interface DepartmentRepository {
  get(id: number): Department | undefined;
  codeTaken(code: string): boolean;
  list(filter: DepartmentFilter): Paged<Department>;
  all(): Department[];
  add(department: Department): Department;
}

export interface CertificationFilter extends PageRequest {
  search?: string | undefined;
  isActive?: boolean | undefined;
  expires?: boolean | undefined;
}

export interface CertificationRepository {
  get(id: number): Certification | undefined;
  codeTaken(code: string): boolean;
  list(filter: CertificationFilter): Paged<Certification>;
  all(): Certification[];
  add(certification: Certification): Certification;
}

export interface RoleFilter extends PageRequest {
  search?: string | undefined;
  certificationId?: number | undefined;
}

export interface RoleRepository {
  get(id: number): Role | undefined;
  codeTaken(code: string): boolean;
  list(filter: RoleFilter): Paged<Role>;
  all(): Role[];
  requiring(certificationId: number): number[];
  requiringCounts(certificationIds: readonly number[]): Map<number, number>;
  add(role: Role): Role;
  remove(role: Role): void;
}

export interface EmployeeFilter extends PageRequest {
  search?: string | undefined;
  departmentId?: number | undefined;
  roleId?: number | undefined;
  isActive?: boolean | undefined;
  complianceStatus?: ComplianceStatus | undefined;
}

export interface ActiveEmployeeFilter {
  departmentId?: number | undefined;
  roleIds?: readonly number[] | undefined;
}

export interface EmployeeRepository {
  get(id: number): Employee | undefined;
  numberTaken(employeeNumber: string): boolean;
  emailTaken(email: string, exceptEmployeeId: number | null): boolean;
  list(filter: EmployeeFilter): Paged<Employee>;
  active(filter?: ActiveEmployeeFilter): Employee[];
  byIds(ids: readonly number[]): Map<number, Employee>;
  /** How many employees, active or not, hold each of the roles. */
  holderCounts(roleIds: readonly number[]): Map<number, number>;
  add(employee: Employee): Employee;
}

export interface RecordFilter extends PageRequest {
  employeeId?: number | undefined;
  certificationId?: number | undefined;
  status?: RecordStatus | undefined;
  validUntilFrom?: DateOnly | undefined;
  validUntilTo?: DateOnly | undefined;
}

export interface RecordRepository {
  get(id: number): CertificationRecord | undefined;
  /** Soonest last valid day first; certificates that never expire last. */
  list(filter: RecordFilter): Paged<CertificationRecord>;
  ofEmployee(employeeId: number): CertificationRecord[];
  snapshotsOf(employeeIds: readonly number[]): Map<number, RecordSnapshot[]>;
  /** Active certificates of active employees whose last valid day is on or before <horizon>. */
  dueBy(horizon: DateOnly): CertificationRecord[];
  numberTaken(certificationId: number, certificateNumber: string): boolean;
  add(record: CertificationRecord): CertificationRecord;
}

export interface ComplianceRunFilter extends PageRequest {
  from?: DateOnly | undefined;
  to?: DateOnly | undefined;
  trigger?: RunTrigger | undefined;
}

export interface ComplianceRunRepository {
  get(id: number): ComplianceRun | undefined;
  list(filter: ComplianceRunFilter): Paged<ComplianceRun>;
  hasRun(runDate: DateOnly, trigger: RunTrigger): boolean;
  add(run: ComplianceRun): ComplianceRun;
}

export interface Repositories extends AuditRepositories {
  departments: DepartmentRepository;
  certifications: CertificationRepository;
  roles: RoleRepository;
  employees: EmployeeRepository;
  records: RecordRepository;
  complianceRuns: ComplianceRunRepository;
}

export type AppUnitOfWork = UnitOfWork<Repositories>;

export function found<T>(value: T | undefined, entityName: string, id: number): T {
  if (value === undefined) {
    throw new NotFoundError(entityName, id);
  }
  return value;
}
