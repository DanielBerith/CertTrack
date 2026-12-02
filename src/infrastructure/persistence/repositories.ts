import { and, asc, count, desc, eq, exists, gte, inArray, isNotNull, lte, or, sql, type SQL } from "drizzle-orm";
import { paged, pageWindow, type Paged } from "../../application/common/paging.js";
import type {
  ActiveEmployeeFilter,
  CertificationFilter,
  CertificationRepository,
  ComplianceRunFilter,
  ComplianceRunRepository,
  DepartmentFilter,
  DepartmentRepository,
  EmployeeFilter,
  EmployeeRepository,
  RecordFilter,
  RecordRepository,
  Repositories,
  RoleFilter,
  RoleRepository,
} from "../../application/repositories.js";
import type { Certification } from "../../domain/certifications/certification.js";
import type { DateOnly } from "../../domain/common/dates.js";
import type { RecordSnapshot } from "../../domain/compliance/compliance-calculator.js";
import type { ComplianceRun, RunTrigger } from "../../domain/compliance/compliance-run.js";
import type { Department } from "../../domain/departments/department.js";
import type { Employee } from "../../domain/employees/employee.js";
import type { CertificationRecord } from "../../domain/records/certification-record.js";
import type { Role } from "../../domain/roles/role.js";
import { SqliteAuditRepository } from "./audit-repository.js";
import {
  certificationMapping,
  departmentMapping,
  employeeMapping,
  recordMapping,
  restoreCertification,
  restoreDepartment,
  restoreEmployee,
  restoreRecord,
  restoreRole,
  restoreRun,
  roleMapping,
  runMapping,
} from "./mappings.js";
import { contains, countRows, groupBy, Repository } from "./repository.js";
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
import type { RepositoryContext } from "./unit-of-work.js";

type RoleRow = typeof roles.$inferSelect;
type EmployeeRow = typeof employees.$inferSelect;

function where(conditions: (SQL | undefined)[]): SQL | undefined {
  const present = conditions.filter((c): c is SQL => c !== undefined);
  return present.length > 0 ? and(...present) : undefined;
}

function countsBy(rows: readonly { key: number; value: number }[]): Map<number, number> {
  return new Map(rows.map((r) => [r.key, r.value]));
}

export class SqliteDepartmentRepository extends Repository<Department> implements DepartmentRepository {
  protected readonly mapping = departmentMapping;

  get(id: number): Department | undefined {
    const row = this.db.select().from(departments).where(eq(departments.id, id)).get();
    return row ? this.loaded(row.id, () => restoreDepartment(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, departments, eq(departments.code, code)) > 0;
  }

  list(filter: DepartmentFilter): Paged<Department> {
    const condition = filter.search ? or(contains(departments.code, filter.search), contains(departments.name, filter.search)) : undefined;
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(departments).where(condition).orderBy(asc(departments.code)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreDepartment(row)));
    return paged(items, page, size, countRows(this.db, departments, condition));
  }

  all(): Department[] {
    return this.db
      .select()
      .from(departments)
      .orderBy(asc(departments.code))
      .all()
      .map((row) => this.loaded(row.id, () => restoreDepartment(row)));
  }
}

export class SqliteCertificationRepository extends Repository<Certification> implements CertificationRepository {
  protected readonly mapping = certificationMapping;

  get(id: number): Certification | undefined {
    const row = this.db.select().from(certifications).where(eq(certifications.id, id)).get();
    return row ? this.loaded(row.id, () => restoreCertification(row)) : undefined;
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, certifications, eq(certifications.code, code)) > 0;
  }

  list(filter: CertificationFilter): Paged<Certification> {
    const condition = where([
      filter.search ? or(contains(certifications.code, filter.search), contains(certifications.name, filter.search)) : undefined,
      filter.isActive === undefined ? undefined : eq(certifications.isActive, filter.isActive),
      filter.expires === undefined ? undefined : filter.expires ? isNotNull(certifications.validityMonths) : sql`${certifications.validityMonths} IS NULL`,
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(certifications).where(condition).orderBy(asc(certifications.code)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreCertification(row)));
    return paged(items, page, size, countRows(this.db, certifications, condition));
  }

  all(): Certification[] {
    return this.db
      .select()
      .from(certifications)
      .orderBy(asc(certifications.code))
      .all()
      .map((row) => this.loaded(row.id, () => restoreCertification(row)));
  }
}

export class SqliteRoleRepository extends Repository<Role> implements RoleRepository {
  protected readonly mapping = roleMapping;

  get(id: number): Role | undefined {
    return this.#restore(this.db.select().from(roles).where(eq(roles.id, id)).all())[0];
  }

  codeTaken(code: string): boolean {
    return countRows(this.db, roles, eq(roles.code, code)) > 0;
  }

  list(filter: RoleFilter): Paged<Role> {
    const condition = where([
      filter.search ? or(contains(roles.code, filter.search), contains(roles.name, filter.search)) : undefined,
      filter.certificationId === undefined
        ? undefined
        : exists(
            this.db
              .select({ id: roleRequirements.id })
              .from(roleRequirements)
              .where(and(eq(roleRequirements.roleId, roles.id), eq(roleRequirements.certificationId, filter.certificationId))),
          ),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(roles).where(condition).orderBy(asc(roles.code)).limit(size).offset(offset).all();
    return paged(this.#restore(rows), page, size, countRows(this.db, roles, condition));
  }

  all(): Role[] {
    return this.#restore(this.db.select().from(roles).orderBy(asc(roles.code)).all());
  }

  requiring(certificationId: number): number[] {
    return this.db
      .select({ roleId: roleRequirements.roleId })
      .from(roleRequirements)
      .where(eq(roleRequirements.certificationId, certificationId))
      .orderBy(asc(roleRequirements.roleId))
      .all()
      .map((r) => r.roleId);
  }

  requiringCounts(certificationIds: readonly number[]): Map<number, number> {
    if (certificationIds.length === 0) {
      return new Map();
    }
    const rows = this.db
      .select({ key: roleRequirements.certificationId, value: count() })
      .from(roleRequirements)
      .where(inArray(roleRequirements.certificationId, [...certificationIds]))
      .groupBy(roleRequirements.certificationId)
      .all();
    return countsBy(rows);
  }

  #restore(rows: readonly RoleRow[]): Role[] {
    if (rows.length === 0) {
      return [];
    }
    const ids = rows.map((r) => r.id);
    const requirements = groupBy(
      this.db.select().from(roleRequirements).where(inArray(roleRequirements.roleId, ids)).orderBy(asc(roleRequirements.id)).all(),
      (q) => q.roleId,
    );
    return rows.map((row) => this.loaded(row.id, () => restoreRole(row, requirements.get(row.id) ?? [])));
  }
}

export class SqliteEmployeeRepository extends Repository<Employee> implements EmployeeRepository {
  protected readonly mapping = employeeMapping;

  get(id: number): Employee | undefined {
    return this.#restore(this.db.select().from(employees).where(eq(employees.id, id)).all())[0];
  }

  numberTaken(employeeNumber: string): boolean {
    return countRows(this.db, employees, eq(employees.employeeNumber, employeeNumber)) > 0;
  }

  emailTaken(email: string, exceptEmployeeId: number | null): boolean {
    const condition = where([
      eq(employees.email, email),
      exceptEmployeeId === null ? undefined : sql`${employees.id} <> ${exceptEmployeeId}`,
    ]);
    return countRows(this.db, employees, condition) > 0;
  }

  list(filter: EmployeeFilter): Paged<Employee> {
    const condition = where([
      filter.search
        ? or(contains(employees.employeeNumber, filter.search), contains(employees.displayName, filter.search), contains(employees.email, filter.search))
        : undefined,
      filter.departmentId === undefined ? undefined : eq(employees.departmentId, filter.departmentId),
      filter.roleId === undefined ? undefined : this.#holding([filter.roleId]),
      filter.isActive === undefined ? undefined : eq(employees.isActive, filter.isActive),
      filter.complianceStatus === undefined ? undefined : eq(employees.complianceStatus, filter.complianceStatus),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(employees).where(condition).orderBy(asc(employees.employeeNumber)).limit(size).offset(offset).all();
    return paged(this.#restore(rows), page, size, countRows(this.db, employees, condition));
  }

  active(filter: ActiveEmployeeFilter = {}): Employee[] {
    const condition = where([
      eq(employees.isActive, true),
      filter.departmentId === undefined ? undefined : eq(employees.departmentId, filter.departmentId),
      filter.roleIds === undefined ? undefined : this.#holding(filter.roleIds),
    ]);
    return this.#restore(this.db.select().from(employees).where(condition).orderBy(asc(employees.employeeNumber)).all());
  }

  byIds(ids: readonly number[]): Map<number, Employee> {
    const wanted = [...new Set(ids)];
    if (wanted.length === 0) {
      return new Map();
    }
    const found = this.#restore(this.db.select().from(employees).where(inArray(employees.id, wanted)).all());
    return new Map(found.map((e) => [e.id, e]));
  }

  holderCounts(roleIds: readonly number[]): Map<number, number> {
    if (roleIds.length === 0) {
      return new Map();
    }
    const rows = this.db
      .select({ key: employeeRoles.roleId, value: count() })
      .from(employeeRoles)
      .where(inArray(employeeRoles.roleId, [...roleIds]))
      .groupBy(employeeRoles.roleId)
      .all();
    return countsBy(rows);
  }

  #holding(roleIds: readonly number[]): SQL {
    if (roleIds.length === 0) {
      return sql`0 = 1`;
    }
    return exists(
      this.db
        .select({ id: employeeRoles.id })
        .from(employeeRoles)
        .where(and(eq(employeeRoles.employeeId, employees.id), inArray(employeeRoles.roleId, [...roleIds]))),
    );
  }

  #restore(rows: readonly EmployeeRow[]): Employee[] {
    if (rows.length === 0) {
      return [];
    }
    const ids = rows.map((r) => r.id);
    const roleRows = groupBy(
      this.db.select().from(employeeRoles).where(inArray(employeeRoles.employeeId, ids)).orderBy(asc(employeeRoles.id)).all(),
      (r) => r.employeeId,
    );
    return rows.map((row) => this.loaded(row.id, () => restoreEmployee(row, roleRows.get(row.id) ?? [])));
  }
}

export class SqliteRecordRepository extends Repository<CertificationRecord> implements RecordRepository {
  protected readonly mapping = recordMapping;

  get(id: number): CertificationRecord | undefined {
    const row = this.db.select().from(certificationRecords).where(eq(certificationRecords.id, id)).get();
    return row ? this.loaded(row.id, () => restoreRecord(row)) : undefined;
  }

  list(filter: RecordFilter): Paged<CertificationRecord> {
    const condition = where([
      filter.employeeId === undefined ? undefined : eq(certificationRecords.employeeId, filter.employeeId),
      filter.certificationId === undefined ? undefined : eq(certificationRecords.certificationId, filter.certificationId),
      filter.status === undefined ? undefined : eq(certificationRecords.status, filter.status),
      filter.validUntilFrom === undefined ? undefined : gte(certificationRecords.validUntil, filter.validUntilFrom),
      filter.validUntilTo === undefined ? undefined : lte(certificationRecords.validUntil, filter.validUntilTo),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db
      .select()
      .from(certificationRecords)
      .where(condition)
      .orderBy(sql`${certificationRecords.validUntil} IS NULL`, asc(certificationRecords.validUntil), asc(certificationRecords.id))
      .limit(size)
      .offset(offset)
      .all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreRecord(row)));
    return paged(items, page, size, countRows(this.db, certificationRecords, condition));
  }

  ofEmployee(employeeId: number): CertificationRecord[] {
    return this.db
      .select()
      .from(certificationRecords)
      .where(eq(certificationRecords.employeeId, employeeId))
      .orderBy(asc(certificationRecords.id))
      .all()
      .map((row) => this.loaded(row.id, () => restoreRecord(row)));
  }

  snapshotsOf(employeeIds: readonly number[]): Map<number, RecordSnapshot[]> {
    const snapshots = new Map<number, RecordSnapshot[]>();
    if (employeeIds.length === 0) {
      return snapshots;
    }
    const rows = this.db
      .select({
        employeeId: certificationRecords.employeeId,
        recordId: certificationRecords.id,
        certificationId: certificationRecords.certificationId,
        issueDate: certificationRecords.issueDate,
        validUntil: certificationRecords.validUntil,
        status: certificationRecords.status,
      })
      .from(certificationRecords)
      .where(inArray(certificationRecords.employeeId, [...new Set(employeeIds)]))
      .orderBy(asc(certificationRecords.id))
      .all();
    for (const { employeeId, status, ...snapshot } of rows) {
      const list = snapshots.get(employeeId) ?? [];
      list.push({ ...snapshot, isRevoked: status === "Revoked" });
      snapshots.set(employeeId, list);
    }
    return snapshots;
  }

  dueBy(horizon: DateOnly): CertificationRecord[] {
    return this.db
      .select({ record: certificationRecords })
      .from(certificationRecords)
      .innerJoin(employees, eq(employees.id, certificationRecords.employeeId))
      .where(
        and(
          eq(certificationRecords.status, "Active"),
          isNotNull(certificationRecords.validUntil),
          lte(certificationRecords.validUntil, horizon),
          eq(employees.isActive, true),
        ),
      )
      .orderBy(asc(certificationRecords.id))
      .all()
      .map(({ record }) => this.loaded(record.id, () => restoreRecord(record)));
  }

  numberTaken(certificationId: number, certificateNumber: string): boolean {
    const condition = and(eq(certificationRecords.certificationId, certificationId), eq(certificationRecords.certificateNumber, certificateNumber));
    return countRows(this.db, certificationRecords, condition) > 0;
  }
}

export class SqliteComplianceRunRepository extends Repository<ComplianceRun> implements ComplianceRunRepository {
  protected readonly mapping = runMapping;

  get(id: number): ComplianceRun | undefined {
    const row = this.db.select().from(complianceRuns).where(eq(complianceRuns.id, id)).get();
    return row ? this.loaded(row.id, () => restoreRun(row)) : undefined;
  }

  list(filter: ComplianceRunFilter): Paged<ComplianceRun> {
    const condition = where([
      filter.from === undefined ? undefined : gte(complianceRuns.runDate, filter.from),
      filter.to === undefined ? undefined : lte(complianceRuns.runDate, filter.to),
      filter.trigger === undefined ? undefined : eq(complianceRuns.trigger, filter.trigger),
    ]);
    const { page, size, offset } = pageWindow(filter);
    const rows = this.db.select().from(complianceRuns).where(condition).orderBy(desc(complianceRuns.id)).limit(size).offset(offset).all();
    const items = rows.map((row) => this.loaded(row.id, () => restoreRun(row)));
    return paged(items, page, size, countRows(this.db, complianceRuns, condition));
  }

  hasRun(runDate: DateOnly, trigger: RunTrigger): boolean {
    return countRows(this.db, complianceRuns, and(eq(complianceRuns.runDate, runDate), eq(complianceRuns.trigger, trigger))) > 0;
  }
}

export function createRepositories(context: RepositoryContext): Repositories {
  return {
    departments: new SqliteDepartmentRepository(context),
    certifications: new SqliteCertificationRepository(context),
    roles: new SqliteRoleRepository(context),
    employees: new SqliteEmployeeRepository(context),
    records: new SqliteRecordRepository(context),
    complianceRuns: new SqliteComplianceRunRepository(context),
    audit: new SqliteAuditRepository(context.db),
  };
}
