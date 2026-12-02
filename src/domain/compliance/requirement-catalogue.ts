import type { Certification } from "../certifications/certification.js";
import type { DateOnly } from "../common/dates.js";
import type { Role } from "../roles/role.js";
import { ComplianceCalculator, type EmployeeCompliance, type RecordSnapshot, type RequiredCertification } from "./compliance-calculator.js";

/** What each role requires, with the renewal window of every certification, for assessing employees. */
export class RequirementCatalogue {
  readonly roleRequirements: ReadonlyMap<number, readonly number[]>;
  readonly #renewalWindows: ReadonlyMap<number, number>;

  constructor(roleRequirements: ReadonlyMap<number, readonly number[]>, renewalWindows: ReadonlyMap<number, number>) {
    for (const ids of roleRequirements.values()) {
      const unknown = ids.find((id) => !renewalWindows.has(id));
      if (unknown !== undefined) {
        throw new RangeError(`Unknown certification ${unknown} in the role requirements.`);
      }
    }
    this.roleRequirements = roleRequirements;
    this.#renewalWindows = renewalWindows;
  }

  static from(roles: readonly Role[], certifications: readonly Certification[]): RequirementCatalogue {
    return new RequirementCatalogue(
      new Map(roles.map((r) => [r.id, r.requiredCertificationIds])),
      new Map(certifications.map((c) => [c.id, c.renewalWindowDays])),
    );
  }

  /** The certifications someone with these roles needs, each once, ordered by id. */
  requiredFor(roleIds: readonly number[]): RequiredCertification[] {
    const ids = new Set<number>();
    for (const roleId of roleIds) {
      for (const id of this.roleRequirements.get(roleId) ?? []) {
        ids.add(id);
      }
    }
    return [...ids].sort((a, b) => a - b).map((id) => ({ certificationId: id, renewalWindowDays: this.#renewalWindows.get(id) ?? 0 }));
  }

  rolesRequiring(roleIds: readonly number[], certificationId: number): number[] {
    return roleIds.filter((roleId) => this.roleRequirements.get(roleId)?.includes(certificationId)).sort((a, b) => a - b);
  }

  assess(roleIds: readonly number[], records: readonly RecordSnapshot[], asOf: DateOnly): EmployeeCompliance {
    return ComplianceCalculator.assess(this.requiredFor(roleIds), records, asOf);
  }
}
