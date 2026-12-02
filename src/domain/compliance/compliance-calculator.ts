import { CertificationValidity } from "../certifications/certification.js";
import type { DateOnly } from "../common/dates.js";

export const ComplianceStatuses = ["Compliant", "ExpiringSoon", "NonCompliant"] as const;
export type ComplianceStatus = (typeof ComplianceStatuses)[number];

/** Ordered from best to worst. */
export const RequirementStates = ["Valid", "ExpiringSoon", "Expired", "Missing"] as const;
export type RequirementState = (typeof RequirementStates)[number];

export interface RequiredCertification {
  certificationId: number;
  renewalWindowDays: number;
}

export interface RecordSnapshot {
  recordId: number;
  certificationId: number;
  issueDate: DateOnly;
  validUntil: DateOnly | null;
  isRevoked: boolean;
}

export interface RequirementResult {
  certificationId: number;
  state: RequirementState;
  recordId: number | null;
  validUntil: DateOnly | null;
  daysRemaining: number | null;
}

export class EmployeeCompliance {
  readonly asOf: DateOnly;
  readonly status: ComplianceStatus;
  readonly requirements: readonly RequirementResult[];

  constructor(asOf: DateOnly, status: ComplianceStatus, requirements: readonly RequirementResult[]) {
    this.asOf = asOf;
    this.status = status;
    this.requirements = requirements;
  }

  get missing(): number[] {
    return this.#ids("Missing");
  }

  get expired(): number[] {
    return this.#ids("Expired");
  }

  get expiringSoon(): number[] {
    return this.#ids("ExpiringSoon");
  }

  #ids(state: RequirementState): number[] {
    return this.requirements.filter((r) => r.state === state).map((r) => r.certificationId);
  }
}

/** Sorts the record that covers a requirement best to the front: no expiry, then the latest last day, then the latest issue. */
export function compareCoverage(
  a: { validUntil: DateOnly | null; issueDate: DateOnly },
  b: { validUntil: DateOnly | null; issueDate: DateOnly },
): number {
  if ((a.validUntil === null) !== (b.validUntil === null)) {
    return a.validUntil === null ? -1 : 1;
  }
  if (a.validUntil !== b.validUntil) {
    return (a.validUntil ?? "") > (b.validUntil ?? "") ? -1 : 1;
  }
  return a.issueDate === b.issueDate ? 0 : a.issueDate > b.issueDate ? -1 : 1;
}

/**
 * Decides whether an employee holds every certification their roles require. For each requirement the best record
 * counts. Revoked records and certificates issued after the day of the assessment are ignored.
 */
export const ComplianceCalculator = {
  assess(requirements: readonly RequiredCertification[], records: readonly RecordSnapshot[], asOf: DateOnly): EmployeeCompliance {
    const usable = records.filter((r) => !r.isRevoked && r.issueDate <= asOf);
    const seen = new Set<number>();
    const results: RequirementResult[] = [];
    for (const requirement of [...requirements].sort((a, b) => a.certificationId - b.certificationId)) {
      if (!seen.has(requirement.certificationId)) {
        seen.add(requirement.certificationId);
        results.push(evaluate(requirement, usable.filter((r) => r.certificationId === requirement.certificationId), asOf));
      }
    }
    return new EmployeeCompliance(asOf, ComplianceCalculator.overall(results), results);
  },

  overall(results: readonly RequirementResult[]): ComplianceStatus {
    if (results.some((r) => r.state === "Missing" || r.state === "Expired")) {
      return "NonCompliant";
    }
    return results.some((r) => r.state === "ExpiringSoon") ? "ExpiringSoon" : "Compliant";
  },

  best(records: readonly RecordSnapshot[]): RecordSnapshot | undefined {
    return [...records].sort((a, b) => compareCoverage(a, b) || b.recordId - a.recordId)[0];
  },
};

function evaluate(requirement: RequiredCertification, records: readonly RecordSnapshot[], asOf: DateOnly): RequirementResult {
  const best = ComplianceCalculator.best(records);
  if (!best) {
    return { certificationId: requirement.certificationId, state: "Missing", recordId: null, validUntil: null, daysRemaining: null };
  }
  return {
    certificationId: requirement.certificationId,
    state: CertificationValidity.stateOn(best.validUntil, requirement.renewalWindowDays, asOf),
    recordId: best.recordId,
    validUntil: best.validUntil,
    daysRemaining: best.validUntil === null ? null : CertificationValidity.daysRemaining(best.validUntil, asOf),
  };
}
