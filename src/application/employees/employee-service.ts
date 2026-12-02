import { z } from "zod";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import { ComplianceStatuses, type ComplianceStatus } from "../../domain/compliance/compliance-calculator.js";
import { Employee } from "../../domain/employees/employee.js";
import { DepartmentEntity } from "../catalogue/department-service.js";
import { RoleEntity } from "../catalogue/role-service.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { code, email, id, idList, object, pagingShape, parse, query, text } from "../common/validation.js";
import { refresh } from "../compliance/assessor.js";
import { ordinal } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

export const EmployeeEntity = "Employee";

const details = {
  displayName: text(Employee.NameMaxLength),
  email: email(Employee.EmailMaxLength),
  departmentId: id(),
};

export const createEmployeeRequest = object({
  employeeNumber: code(Employee.NumberMaxLength),
  ...details,
  roleIds: idList(Employee.MaxRoles).nullish(),
});
export const updateEmployeeRequest = object(details);
export const assignRoleRequest = object({ roleId: id() });
export const employeeQuery = z.object({
  search: query.text(),
  departmentId: query.id(),
  roleId: query.id(),
  isActive: query.boolean(),
  complianceStatus: query.oneOf(ComplianceStatuses),
  ...pagingShape,
});

export interface EmployeeRoleDto {
  roleId: number;
  code: string;
  name: string;
  assignedOn: DateOnly;
}

export interface EmployeeDto {
  id: number;
  employeeNumber: string;
  displayName: string;
  email: string;
  departmentId: number;
  departmentCode: string;
  departmentName: string;
  isActive: boolean;
  roles: EmployeeRoleDto[];
  complianceStatus: ComplianceStatus | null;
  complianceChangedOn: DateOnly | null;
  createdAt: Date;
}

function toDtos(tx: Transaction<Repositories>, employees: readonly Employee[]): EmployeeDto[] {
  const departments = new Map(tx.departments.all().map((d) => [d.id, d]));
  const roles = new Map(tx.roles.all().map((r) => [r.id, r]));
  return employees.map((e) => {
    const department = departments.get(e.departmentId);
    return {
      id: e.id,
      employeeNumber: e.employeeNumber,
      displayName: e.displayName,
      email: e.email,
      departmentId: e.departmentId,
      departmentCode: department?.code ?? "",
      departmentName: department?.name ?? "",
      isActive: e.isActive,
      roles: e.roles
        .flatMap((r) => {
          const role = roles.get(r.roleId);
          return role ? [{ roleId: role.id, code: role.code, name: role.name, assignedOn: r.assignedOn }] : [];
        })
        .sort((a, b) => ordinal(a.code, b.code)),
      complianceStatus: e.complianceStatus,
      complianceChangedOn: e.complianceChangedOn,
      createdAt: e.createdAt,
    };
  });
}

function toDto(tx: Transaction<Repositories>, employee: Employee): EmployeeDto {
  return toDtos(tx, [employee])[0] as EmployeeDto;
}

export class EmployeeService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<EmployeeDto> {
    const filter = parse(employeeQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.employees.list(filter);
      return { ...page, items: toDtos(tx, page.items) };
    });
  }

  get(id: number): EmployeeDto {
    return this.#uow.read((tx) => toDto(tx, found(tx.employees.get(id), EmployeeEntity, id)));
  }

  create(actor: string, input: unknown): Promise<EmployeeDto> {
    const request = parse(createEmployeeRequest, input);
    return this.#uow.write(actor, (tx) => {
      found(tx.departments.get(request.departmentId), DepartmentEntity, request.departmentId);
      const employee = Employee.create(request.employeeNumber, request, tx.now);
      if (tx.employees.numberTaken(employee.employeeNumber)) {
        throw new ConflictError(`Employee number ${employee.employeeNumber} is already in use.`);
      }
      ensureEmailFree(tx, employee.email, null);
      for (const roleId of request.roleIds ?? []) {
        found(tx.roles.get(roleId), RoleEntity, roleId);
        employee.assignRole(roleId, dateOf(tx.now));
      }
      refresh(tx, employee, []);
      tx.employees.add(employee);
      tx.save();
      return toDto(tx, employee);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<EmployeeDto> {
    const request = parse(updateEmployeeRequest, input);
    return this.#uow.write(actor, (tx) => {
      const employee = found(tx.employees.get(id), EmployeeEntity, id);
      found(tx.departments.get(request.departmentId), DepartmentEntity, request.departmentId);
      ensureEmailFree(tx, Employee.normalizeEmail(request.email), id);
      employee.updateDetails(request);
      return toDto(tx, employee);
    });
  }

  assignRole(actor: string, id: number, input: unknown): Promise<EmployeeDto> {
    const request = parse(assignRoleRequest, input);
    return this.#uow.write(actor, (tx) => {
      const employee = found(tx.employees.get(id), EmployeeEntity, id);
      found(tx.roles.get(request.roleId), RoleEntity, request.roleId);
      employee.assignRole(request.roleId, dateOf(tx.now));
      refresh(tx, employee);
      return toDto(tx, employee);
    });
  }

  removeRole(actor: string, id: number, roleId: number): Promise<EmployeeDto> {
    return this.#uow.write(actor, (tx) => {
      const employee = found(tx.employees.get(id), EmployeeEntity, id);
      employee.removeRole(roleId);
      refresh(tx, employee);
      return toDto(tx, employee);
    });
  }

  deactivate(actor: string, id: number): Promise<EmployeeDto> {
    return this.#uow.write(actor, (tx) => {
      const employee = found(tx.employees.get(id), EmployeeEntity, id);
      employee.deactivate();
      return toDto(tx, employee);
    });
  }

  activate(actor: string, id: number): Promise<EmployeeDto> {
    return this.#uow.write(actor, (tx) => {
      const employee = found(tx.employees.get(id), EmployeeEntity, id);
      employee.activate();
      refresh(tx, employee);
      return toDto(tx, employee);
    });
  }
}

function ensureEmailFree(tx: Transaction<Repositories>, email: string, exceptEmployeeId: number | null): void {
  if (tx.employees.emailTaken(email, exceptEmployeeId)) {
    throw new ConflictError(`Email address ${email} is already in use.`);
  }
}
