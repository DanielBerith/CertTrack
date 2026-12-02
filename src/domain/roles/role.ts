import type { Certification } from "../certifications/certification.js";
import type { DateOnly } from "../common/dates.js";
import { AggregateRoot, Entity } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";

export class RoleRequirement extends Entity {
  readonly certificationId: number;
  readonly requiredSince: DateOnly;

  constructor(id: number, certificationId: number, requiredSince: DateOnly) {
    super(id);
    this.certificationId = certificationId;
    this.requiredSince = requiredSince;
  }
}

export interface RoleState {
  id: number;
  version: number;
  code: string;
  name: string;
  description: string | null;
  createdAt: Date;
}

export class Role extends AggregateRoot {
  static readonly CodeMaxLength = 30;
  static readonly NameMaxLength = 100;
  static readonly DescriptionMaxLength = 500;
  static readonly MaxRequirements = 50;

  readonly code: string;
  readonly createdAt: Date;
  #name: string;
  #description: string | null;
  readonly #requirements: RoleRequirement[];

  private constructor(state: RoleState, requirements: RoleRequirement[]) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#name = state.name;
    this.#description = state.description;
    this.#requirements = [...requirements];
  }

  static create(code: string, name: string, description: string | null, now: Date): Role {
    const role = new Role(
      { id: 0, version: 0, code: Guard.code(code, "Code", Role.CodeMaxLength), name: "", description: null, createdAt: now },
      [],
    );
    role.update(name, description);
    return role;
  }

  static restore(state: RoleState, requirements: RoleRequirement[]): Role {
    return new Role(state, requirements);
  }

  get name(): string {
    return this.#name;
  }

  get description(): string | null {
    return this.#description;
  }

  get requirements(): readonly RoleRequirement[] {
    return this.#requirements;
  }

  get requiredCertificationIds(): number[] {
    return this.#requirements.map((r) => r.certificationId);
  }

  update(name: string, description: string | null): void {
    const checkedName = Guard.text(name, "Name", Role.NameMaxLength);
    this.#description = Guard.optionalText(description, "Description", Role.DescriptionMaxLength);
    this.#name = checkedName;
  }

  requires(certificationId: number): boolean {
    return this.#requirements.some((r) => r.certificationId === certificationId);
  }

  require(certification: Certification, today: DateOnly): RoleRequirement {
    certification.ensureActive();
    if (this.requires(certification.id)) {
      throw new BusinessRuleError("already_required", `Role ${this.code} already requires certification ${certification.code}.`);
    }
    if (this.#requirements.length >= Role.MaxRequirements) {
      throw new BusinessRuleError("too_many_requirements", `A role can require at most ${Role.MaxRequirements} certifications.`);
    }
    const requirement = new RoleRequirement(0, certification.id, today);
    this.#requirements.push(requirement);
    return requirement;
  }

  removeRequirement(certificationId: number): void {
    const index = this.#requirements.findIndex((r) => r.certificationId === certificationId);
    if (index < 0) {
      throw new BusinessRuleError("not_required", `Role ${this.code} does not require certification ${certificationId}.`);
    }
    this.#requirements.splice(index, 1);
  }
}
