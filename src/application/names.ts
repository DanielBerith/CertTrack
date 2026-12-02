import type { Transaction } from "./common/ports.js";
import type { Repositories } from "./repositories.js";

export interface CodeAndName {
  code: string;
  name: string;
}

export class Names {
  readonly #departments: Map<number, CodeAndName>;
  readonly #roles: Map<number, CodeAndName>;
  readonly #certifications: Map<number, CodeAndName>;

  constructor(tx: Transaction<Repositories>) {
    const pick = ({ id, code, name }: { id: number; code: string; name: string }): [number, CodeAndName] => [id, { code, name }];
    this.#departments = new Map(tx.departments.all().map(pick));
    this.#roles = new Map(tx.roles.all().map(pick));
    this.#certifications = new Map(tx.certifications.all().map(pick));
  }

  department(id: number): CodeAndName {
    return this.#departments.get(id) ?? unknown(id);
  }

  role(id: number): CodeAndName {
    return this.#roles.get(id) ?? unknown(id);
  }

  certification(id: number): CodeAndName {
    return this.#certifications.get(id) ?? unknown(id);
  }

  roleCodes(roleIds: readonly number[]): string[] {
    return roleIds.map((id) => this.role(id).code).sort(ordinal);
  }

  certificationCodes(certificationIds: readonly number[]): string[] {
    return certificationIds.map((id) => this.certification(id).code).sort(ordinal);
  }
}

function unknown(id: number): CodeAndName {
  return { code: `#${id}`, name: `#${id}` };
}

/** Compares text by character code, like an ordinal comparison. */
export function ordinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}
