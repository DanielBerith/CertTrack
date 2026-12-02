import { z } from "zod";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import { BusinessRuleError } from "../../domain/common/errors.js";
import { Role } from "../../domain/roles/role.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { code, id, idList, object, optionalText, pagingShape, parse, query, text } from "../common/validation.js";
import { reassessRoles } from "../compliance/assessor.js";
import { ordinal } from "../names.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import { CertificationEntity } from "./certification-service.js";

export const RoleEntity = "Role";

const details = { name: text(Role.NameMaxLength), description: optionalText(Role.DescriptionMaxLength) };

export const createRoleRequest = object({ code: code(Role.CodeMaxLength), ...details, certificationIds: idList(Role.MaxRequirements).nullish() });
export const updateRoleRequest = object(details);
export const addRequirementRequest = object({ certificationId: id() });
export const roleQuery = z.object({ search: query.text(), certificationId: query.id(), ...pagingShape });

export interface RoleRequirementDto {
  certificationId: number;
  code: string;
  name: string;
  validityMonths: number | null;
  requiredSince: DateOnly;
}

export interface RoleDto {
  id: number;
  code: string;
  name: string;
  description: string | null;
  requirements: RoleRequirementDto[];
  employeeCount: number;
  createdAt: Date;
}

function toDtos(tx: Transaction<Repositories>, roles: readonly Role[]): RoleDto[] {
  const certifications = new Map(tx.certifications.all().map((c) => [c.id, c]));
  const holders = tx.employees.holderCounts(roles.map((r) => r.id));
  return roles.map((role) => ({
    id: role.id,
    code: role.code,
    name: role.name,
    description: role.description,
    requirements: role.requirements
      .flatMap((q) => {
        const c = certifications.get(q.certificationId);
        return c ? [{ certificationId: c.id, code: c.code, name: c.name, validityMonths: c.validityMonths, requiredSince: q.requiredSince }] : [];
      })
      .sort((a, b) => ordinal(a.code, b.code)),
    employeeCount: holders.get(role.id) ?? 0,
    createdAt: role.createdAt,
  }));
}

function toDto(tx: Transaction<Repositories>, role: Role): RoleDto {
  return toDtos(tx, [role])[0] as RoleDto;
}

export class RoleService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<RoleDto> {
    const filter = parse(roleQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.roles.list(filter);
      return { ...page, items: toDtos(tx, page.items) };
    });
  }

  get(id: number): RoleDto {
    return this.#uow.read((tx) => toDto(tx, found(tx.roles.get(id), RoleEntity, id)));
  }

  create(actor: string, input: unknown): Promise<RoleDto> {
    const request = parse(createRoleRequest, input);
    return this.#uow.write(actor, (tx) => {
      const role = Role.create(request.code, request.name, request.description, tx.now);
      if (tx.roles.codeTaken(role.code)) {
        throw new ConflictError(`Role code ${role.code} is already in use.`);
      }
      for (const certificationId of request.certificationIds ?? []) {
        role.require(found(tx.certifications.get(certificationId), CertificationEntity, certificationId), dateOf(tx.now));
      }
      tx.roles.add(role);
      tx.save();
      return toDto(tx, role);
    });
  }

  update(actor: string, id: number, input: unknown): Promise<RoleDto> {
    const request = parse(updateRoleRequest, input);
    return this.#uow.write(actor, (tx) => {
      const role = found(tx.roles.get(id), RoleEntity, id);
      role.update(request.name, request.description);
      return toDto(tx, role);
    });
  }

  delete(actor: string, id: number): Promise<void> {
    return this.#uow.write(actor, (tx) => {
      const role = found(tx.roles.get(id), RoleEntity, id);
      const holders = tx.employees.holderCounts([id]).get(id) ?? 0;
      if (holders > 0) {
        throw new BusinessRuleError("role_in_use", `Role ${role.code} is held by ${holders} employee(s) and cannot be deleted.`);
      }
      tx.roles.remove(role);
    });
  }

  /** Everyone in the role is reassessed against the new requirement straight away. */
  addRequirement(actor: string, id: number, input: unknown): Promise<RoleDto> {
    const request = parse(addRequirementRequest, input);
    return this.#uow.write(actor, (tx) => {
      const role = found(tx.roles.get(id), RoleEntity, id);
      const certification = found(tx.certifications.get(request.certificationId), CertificationEntity, request.certificationId);
      role.require(certification, dateOf(tx.now));
      reassessRoles(tx, [id]);
      return toDto(tx, role);
    });
  }

  removeRequirement(actor: string, id: number, certificationId: number): Promise<RoleDto> {
    return this.#uow.write(actor, (tx) => {
      const role = found(tx.roles.get(id), RoleEntity, id);
      role.removeRequirement(certificationId);
      reassessRoles(tx, [id]);
      return toDto(tx, role);
    });
  }
}
