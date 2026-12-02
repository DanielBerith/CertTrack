import { z } from "zod";
import { Department } from "../../domain/departments/department.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import { code, object, pagingShape, parse, query, text } from "../common/validation.js";
import { found, type AppUnitOfWork } from "../repositories.js";

export const DepartmentEntity = "Department";

export const createDepartmentRequest = object({ code: code(Department.CodeMaxLength), name: text(Department.NameMaxLength) });
export const renameDepartmentRequest = object({ name: text(Department.NameMaxLength) });
export const departmentQuery = z.object({ search: query.text(), ...pagingShape });

export interface DepartmentDto {
  id: number;
  code: string;
  name: string;
  createdAt: Date;
}

export function toDepartmentDto(department: Department): DepartmentDto {
  return { id: department.id, code: department.code, name: department.name, createdAt: department.createdAt };
}

export class DepartmentService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<DepartmentDto> {
    const filter = parse(departmentQuery, input);
    return this.#uow.read((tx) => mapPage(tx.departments.list(filter), toDepartmentDto));
  }

  get(id: number): DepartmentDto {
    return this.#uow.read((tx) => toDepartmentDto(found(tx.departments.get(id), DepartmentEntity, id)));
  }

  create(actor: string, input: unknown): Promise<DepartmentDto> {
    const request = parse(createDepartmentRequest, input);
    return this.#uow.write(actor, (tx) => {
      const department = Department.create(request.code, request.name, tx.now);
      if (tx.departments.codeTaken(department.code)) {
        throw new ConflictError(`Department code ${department.code} is already in use.`);
      }
      tx.departments.add(department);
      tx.save();
      return toDepartmentDto(department);
    });
  }

  rename(actor: string, id: number, input: unknown): Promise<DepartmentDto> {
    const request = parse(renameDepartmentRequest, input);
    return this.#uow.write(actor, (tx) => {
      const department = found(tx.departments.get(id), DepartmentEntity, id);
      department.rename(request.name);
      return toDepartmentDto(department);
    });
  }
}
