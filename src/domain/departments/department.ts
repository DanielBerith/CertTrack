import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";

export interface DepartmentState {
  id: number;
  version: number;
  code: string;
  name: string;
  createdAt: Date;
}

export class Department extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;

  readonly code: string;
  readonly createdAt: Date;
  #name: string;

  private constructor(state: DepartmentState) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#name = state.name;
  }

  static create(code: string, name: string, now: Date): Department {
    return new Department({
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", Department.CodeMaxLength),
      name: Guard.text(name, "Name", Department.NameMaxLength),
      createdAt: now,
    });
  }

  static restore(state: DepartmentState): Department {
    return new Department(state);
  }

  get name(): string {
    return this.#name;
  }

  rename(name: string): void {
    this.#name = Guard.text(name, "Name", Department.NameMaxLength);
  }
}
