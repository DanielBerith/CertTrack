import { z } from "zod";
import { addDays, dateOf, isDateOnly, type DateOnly } from "../../domain/common/dates.js";
import { RequirementStates, type ComplianceStatus, type RequirementState } from "../../domain/compliance/compliance-calculator.js";
import { ComplianceReportBuilder, type AssessedEmployee, type ComplianceTally } from "../../domain/compliance/compliance-report.js";
import type { RequirementCatalogue } from "../../domain/compliance/requirement-catalogue.js";
import type { Employee } from "../../domain/employees/employee.js";
import { DepartmentEntity } from "../catalogue/department-service.js";
import { RoleEntity } from "../catalogue/role-service.js";
import { pageOf, type Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { pagingShape, parse, query } from "../common/validation.js";
import { EmployeeEntity } from "../employees/employee-service.js";
import { Names, ordinal } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import { catalogueOf } from "./assessor.js";

type Tx = Transaction<Repositories>;

export const MaxDaysAhead = 365;
export const GapStates = ["Missing", "Expired", "ExpiringSoon"] as const;

function asOf(today: DateOnly) {
  const latest = addDays(today, MaxDaysAhead);
  return query.date().superRefine((value, ctx) => {
    if (value !== undefined && isDateOnly(value) && (value < today || value > latest)) {
      ctx.addIssue({ code: "custom", message: `Must be between today (${today}) and ${latest}.` });
    }
  });
}

export function complianceQuery(today: DateOnly) {
  return z.object({ asOf: asOf(today) });
}

export function reportQuery(today: DateOnly) {
  return z.object({ asOf: asOf(today), departmentId: query.id(), roleId: query.id() });
}

export function gapQuery(today: DateOnly) {
  return z.object({
    asOf: asOf(today),
    departmentId: query.id(),
    roleId: query.id(),
    certificationId: query.id(),
    state: query.oneOf(GapStates),
    ...pagingShape,
  });
}

export interface RequirementStatusDto {
  certificationId: number;
  code: string;
  name: string;
  requiredByRoles: string[];
  state: RequirementState;
  recordId: number | null;
  validUntil: DateOnly | null;
  daysRemaining: number | null;
}

export interface EmployeeComplianceDto {
  employeeId: number;
  employeeNumber: string;
  displayName: string;
  isActive: boolean;
  asOf: DateOnly;
  status: ComplianceStatus;
  missing: string[];
  expired: string[];
  expiringSoon: string[];
  requirements: RequirementStatusDto[];
}

export interface ComplianceTallyDto {
  employees: number;
  compliant: number;
  expiringSoon: number;
  nonCompliant: number;
  compliancePercent: number | null;
}

export interface RequirementTallyDto {
  certificationId: number;
  code: string;
  name: string;
  valid: number;
  expiringSoon: number;
  expired: number;
  missing: number;
}

export interface ComplianceReportDto {
  asOf: DateOnly;
  totals: ComplianceTallyDto;
  departments: Array<{ departmentId: number; code: string; name: string; totals: ComplianceTallyDto }>;
  roles: Array<{ roleId: number; code: string; name: string; totals: ComplianceTallyDto; requirements: RequirementTallyDto[] }>;
}

export interface ComplianceGapDto {
  employeeId: number;
  employeeNumber: string;
  displayName: string;
  departmentCode: string;
  certificationId: number;
  certificationCode: string;
  certificationName: string;
  requiredByRoles: string[];
  state: RequirementState;
  validUntil: DateOnly | null;
  daysRemaining: number | null;
}

function tallyDto(tally: ComplianceTally): ComplianceTallyDto {
  return {
    employees: tally.employees,
    compliant: tally.compliant,
    expiringSoon: tally.expiringSoon,
    nonCompliant: tally.nonCompliant,
    compliancePercent: tally.compliancePercent,
  };
}

interface Assessed {
  employee: Employee;
  assessed: AssessedEmployee;
}

export class ComplianceService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  employee(employeeId: number, input: unknown): EmployeeComplianceDto {
    return this.#uow.read((tx) => {
      const today = dateOf(tx.now);
      const request = parse(complianceQuery(today), input);
      const employee = found(tx.employees.get(employeeId), EmployeeEntity, employeeId);
      const catalogue = catalogueOf(tx);
      const records = tx.records.snapshotsOf([employeeId]).get(employeeId) ?? [];
      const compliance = catalogue.assess(employee.roleIds, records, request.asOf ?? today);
      const names = new Names(tx);

      return {
        employeeId: employee.id,
        employeeNumber: employee.employeeNumber,
        displayName: employee.displayName,
        isActive: employee.isActive,
        asOf: compliance.asOf,
        status: compliance.status,
        missing: names.certificationCodes(compliance.missing),
        expired: names.certificationCodes(compliance.expired),
        expiringSoon: names.certificationCodes(compliance.expiringSoon),
        requirements: compliance.requirements
          .map((r) => ({
            certificationId: r.certificationId,
            code: names.certification(r.certificationId).code,
            name: names.certification(r.certificationId).name,
            requiredByRoles: names.roleCodes(catalogue.rolesRequiring(employee.roleIds, r.certificationId)),
            state: r.state,
            recordId: r.recordId,
            validUntil: r.validUntil,
            daysRemaining: r.daysRemaining,
          }))
          .sort((a, b) => ordinal(a.code, b.code)),
      };
    });
  }

  report(input: unknown): ComplianceReportDto {
    return this.#uow.read((tx) => {
      const today = dateOf(tx.now);
      const request = parse(reportQuery(today), input);
      const date = request.asOf ?? today;
      const catalogue = catalogueOf(tx);
      const assessed = assess(tx, filtered(tx, request.departmentId, request.roleId), catalogue, date);
      const roleRequirements = new Map(
        [...catalogue.roleRequirements].filter(([roleId]) => request.roleId === undefined || roleId === request.roleId),
      );
      const report = ComplianceReportBuilder.build(
        assessed.map((a) => a.assessed),
        roleRequirements,
      );
      const names = new Names(tx);

      return {
        asOf: date,
        totals: tallyDto(report.overall),
        departments: report.departments
          .map((d) => ({ departmentId: d.departmentId, ...names.department(d.departmentId), totals: tallyDto(d.tally) }))
          .sort((a, b) => ordinal(a.code, b.code)),
        roles: report.roles
          .map((r) => ({
            roleId: r.roleId,
            ...names.role(r.roleId),
            totals: tallyDto(r.tally),
            requirements: r.requirements
              .map((q) => ({ certificationId: q.certificationId, ...names.certification(q.certificationId), ...countsOf(q) }))
              .sort((a, b) => ordinal(a.code, b.code)),
          }))
          .sort((a, b) => ordinal(a.code, b.code)),
      };
    });
  }

  /** Missing first, then expired, then expiring soon, each soonest first. */
  gaps(input: unknown): Paged<ComplianceGapDto> {
    return this.#uow.read((tx) => {
      const today = dateOf(tx.now);
      const request = parse(gapQuery(today), input);
      const catalogue = catalogueOf(tx);
      const assessed = assess(tx, filtered(tx, request.departmentId, request.roleId), catalogue, request.asOf ?? today);
      const names = new Names(tx);

      const gaps = assessed.flatMap(({ employee, assessed: a }) =>
        a.compliance.requirements
          .filter((r) => r.state !== "Valid")
          .filter((r) => request.certificationId === undefined || r.certificationId === request.certificationId)
          .filter((r) => request.state === undefined || r.state === request.state)
          .map((r) => ({
            employeeId: employee.id,
            employeeNumber: employee.employeeNumber,
            displayName: employee.displayName,
            departmentCode: names.department(employee.departmentId).code,
            certificationId: r.certificationId,
            certificationCode: names.certification(r.certificationId).code,
            certificationName: names.certification(r.certificationId).name,
            requiredByRoles: names.roleCodes(catalogue.rolesRequiring(employee.roleIds, r.certificationId)),
            state: r.state,
            validUntil: r.validUntil,
            daysRemaining: r.daysRemaining,
          })),
      );
      gaps.sort(
        (a, b) =>
          RequirementStates.indexOf(b.state) - RequirementStates.indexOf(a.state) ||
          (a.daysRemaining ?? Number.MIN_SAFE_INTEGER) - (b.daysRemaining ?? Number.MIN_SAFE_INTEGER) ||
          ordinal(a.employeeNumber, b.employeeNumber) ||
          ordinal(a.certificationCode, b.certificationCode),
      );
      return pageOf(gaps, request);
    });
  }
}

function countsOf(tally: { valid: number; expiringSoon: number; expired: number; missing: number }) {
  return { valid: tally.valid, expiringSoon: tally.expiringSoon, expired: tally.expired, missing: tally.missing };
}

function filtered(tx: Tx, departmentId: number | undefined, roleId: number | undefined): Employee[] {
  if (departmentId !== undefined) {
    found(tx.departments.get(departmentId), DepartmentEntity, departmentId);
  }
  if (roleId !== undefined) {
    found(tx.roles.get(roleId), RoleEntity, roleId);
  }
  return tx.employees.active({ departmentId, roleIds: roleId === undefined ? undefined : [roleId] });
}

function assess(tx: Tx, employees: readonly Employee[], catalogue: RequirementCatalogue, date: DateOnly): Assessed[] {
  const records = tx.records.snapshotsOf(employees.map((e) => e.id));
  return employees.map((employee) => ({
    employee,
    assessed: {
      employeeId: employee.id,
      departmentId: employee.departmentId,
      roleIds: employee.roleIds,
      compliance: catalogue.assess(employee.roleIds, records.get(employee.id) ?? [], date),
    },
  }));
}
