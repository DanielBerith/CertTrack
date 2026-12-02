import { addDays, addMonths, dayOf, daysBetween, type DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";

export const ValidityStates = ["Valid", "ExpiringSoon", "Expired"] as const;
export type ValidityState = (typeof ValidityStates)[number];

/**
 * A certificate issued on 16 March 2026 for 12 months is valid until 15 March 2027 inclusive. When the anniversary
 * day does not exist in its month, it is valid to the end of that month.
 */
export const CertificationValidity = {
  validUntil(issueDate: DateOnly, validityMonths: number | null): DateOnly | null {
    if (validityMonths === null) {
      return null;
    }
    const anniversary = addMonths(issueDate, validityMonths);
    return dayOf(anniversary) === dayOf(issueDate) ? addDays(anniversary, -1) : anniversary;
  },

  /** 0 on the last valid day, negative once expired. */
  daysRemaining(validUntil: DateOnly, asOf: DateOnly): number {
    return daysBetween(asOf, validUntil);
  },

  stateOn(validUntil: DateOnly | null, renewalWindowDays: number, asOf: DateOnly): ValidityState {
    if (validUntil === null) {
      return "Valid";
    }
    const remaining = CertificationValidity.daysRemaining(validUntil, asOf);
    if (remaining < 0) {
      return "Expired";
    }
    return remaining <= renewalWindowDays ? "ExpiringSoon" : "Valid";
  },
};

export interface CertificationState {
  id: number;
  version: number;
  code: string;
  name: string;
  validityMonths: number | null;
  renewalWindowDays: number;
  isActive: boolean;
  createdAt: Date;
}

export class Certification extends AggregateRoot {
  static readonly CodeMaxLength = 30;
  static readonly NameMaxLength = 150;
  static readonly MaxValidityMonths = 120;
  static readonly MaxRenewalWindowDays = 365;
  static readonly DefaultRenewalWindowDays = 30;

  readonly code: string;
  readonly createdAt: Date;
  #name: string;
  #validityMonths: number | null;
  #renewalWindowDays: number;
  #isActive: boolean;

  private constructor(state: CertificationState) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#name = state.name;
    this.#validityMonths = state.validityMonths;
    this.#renewalWindowDays = state.renewalWindowDays;
    this.#isActive = state.isActive;
  }

  static create(code: string, name: string, validityMonths: number | null, renewalWindowDays: number, now: Date): Certification {
    const certification = new Certification({
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", Certification.CodeMaxLength),
      name: "",
      validityMonths: null,
      renewalWindowDays: 0,
      isActive: true,
      createdAt: now,
    });
    certification.update(name, validityMonths, renewalWindowDays);
    return certification;
  }

  static restore(state: CertificationState): Certification {
    return new Certification(state);
  }

  /** 30 days, or less for a short validity; 0 when the certification never expires. */
  static defaultRenewalWindowFor(validityMonths: number | null): number {
    return validityMonths === null ? 0 : Math.min(Certification.DefaultRenewalWindowDays, Certification.maxRenewalWindowFor(validityMonths));
  }

  /** A month lasts at least 28 days, so 28 days a month less two keeps a new certificate out of its window on day one. */
  static maxRenewalWindowFor(validityMonths: number): number {
    return Math.min(Certification.MaxRenewalWindowDays, validityMonths * 28 - 2);
  }

  get name(): string {
    return this.#name;
  }

  get validityMonths(): number | null {
    return this.#validityMonths;
  }

  get renewalWindowDays(): number {
    return this.#renewalWindowDays;
  }

  get isActive(): boolean {
    return this.#isActive;
  }

  get expires(): boolean {
    return this.#validityMonths !== null;
  }

  /** A new validity applies to certificates recorded from now on. */
  update(name: string, validityMonths: number | null, renewalWindowDays: number): void {
    const checkedName = Guard.text(name, "Name", Certification.NameMaxLength);
    Guard.range(renewalWindowDays, "Renewal window", 0, Certification.MaxRenewalWindowDays);
    if (validityMonths === null) {
      this.#name = checkedName;
      this.#validityMonths = null;
      this.#renewalWindowDays = 0;
      return;
    }
    Guard.range(validityMonths, "Validity", 1, Certification.MaxValidityMonths);
    const longest = Certification.maxRenewalWindowFor(validityMonths);
    if (renewalWindowDays > longest) {
      throw new BusinessRuleError(
        "renewal_window_too_long",
        `A renewal window of ${renewalWindowDays} days is too long for a validity of ${validityMonths} month(s); the most is ${longest} days.`,
      );
    }
    this.#name = checkedName;
    this.#validityMonths = validityMonths;
    this.#renewalWindowDays = renewalWindowDays;
  }

  validUntil(issueDate: DateOnly): DateOnly | null {
    return CertificationValidity.validUntil(issueDate, this.#validityMonths);
  }

  retire(requiringRoles: number): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("certification_already_retired", `Certification ${this.code} is already retired.`);
    }
    if (requiringRoles > 0) {
      const noun = requiringRoles === 1 ? "role" : "roles";
      throw new BusinessRuleError(
        "certification_still_required",
        `Certification ${this.code} is required by ${requiringRoles} ${noun} and cannot be retired.`,
      );
    }
    this.#isActive = false;
  }

  reinstate(): void {
    if (this.#isActive) {
      throw new BusinessRuleError("certification_not_retired", `Certification ${this.code} is not retired.`);
    }
    this.#isActive = true;
  }

  ensureActive(): void {
    if (!this.#isActive) {
      throw new BusinessRuleError("certification_retired", `Certification ${this.code} is retired.`);
    }
  }
}
