import { CertificationValidity, type Certification } from "../certifications/certification.js";
import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import { StatusTransitions } from "../common/status-transitions.js";
import type { RecordSnapshot } from "../compliance/compliance-calculator.js";
import type { CertificationExpired, CertificationExpiring } from "../compliance/compliance-events.js";

export const RecordStatuses = ["Active", "Expired", "Superseded", "Revoked"] as const;
export type RecordStatus = (typeof RecordStatuses)[number];

const transitions = new StatusTransitions<RecordStatus>("CertificationRecord", RecordStatuses)
  .allow("Active", "Expired", "Superseded", "Revoked")
  .allow("Expired", "Revoked")
  .allow("Superseded", "Active", "Revoked");

export interface RecordState {
  id: number;
  version: number;
  employeeId: number;
  certificationId: number;
  issueDate: DateOnly;
  validUntil: DateOnly | null;
  certificateNumber: string | null;
  status: RecordStatus;
  recordedBy: string;
  recordedAt: Date;
  expiryWarningRaised: boolean;
  supersededOn: DateOnly | null;
  revokedBy: string | null;
  revokedAt: Date | null;
  revocationReason: string | null;
}

export class CertificationRecord extends AggregateRoot {
  static readonly Transitions = transitions;
  static readonly CertificateNumberMaxLength = 50;
  static readonly ActorMaxLength = 100;
  static readonly ReasonMaxLength = 500;

  readonly employeeId: number;
  readonly certificationId: number;
  readonly issueDate: DateOnly;
  readonly validUntil: DateOnly | null;
  readonly certificateNumber: string | null;
  readonly recordedBy: string;
  readonly recordedAt: Date;
  #state: RecordState;

  private constructor(state: RecordState) {
    super(state.id, state.version);
    this.employeeId = state.employeeId;
    this.certificationId = state.certificationId;
    this.issueDate = state.issueDate;
    this.validUntil = state.validUntil;
    this.certificateNumber = state.certificateNumber;
    this.recordedBy = state.recordedBy;
    this.recordedAt = state.recordedAt;
    this.#state = { ...state };
  }

  /** A certificate whose validity already ended, entered for the history, starts as expired and raises no event. */
  static create(
    employeeId: number,
    certification: Certification,
    issueDate: DateOnly,
    certificateNumber: string | null,
    recordedBy: string,
    today: DateOnly,
    now: Date,
  ): CertificationRecord {
    certification.ensureActive();
    if (issueDate > today) {
      throw new BusinessRuleError("issue_date_in_future", `The issue date ${issueDate} is after today.`);
    }
    const validUntil = certification.validUntil(issueDate);
    return new CertificationRecord({
      id: 0,
      version: 0,
      employeeId,
      certificationId: certification.id,
      issueDate,
      validUntil,
      certificateNumber: Guard.optionalText(certificateNumber, "Certificate number", CertificationRecord.CertificateNumberMaxLength),
      status: validUntil !== null && validUntil < today ? "Expired" : "Active",
      recordedBy: Guard.text(recordedBy, "Recorded by", CertificationRecord.ActorMaxLength),
      recordedAt: now,
      expiryWarningRaised: false,
      supersededOn: null,
      revokedBy: null,
      revokedAt: null,
      revocationReason: null,
    });
  }

  static restore(state: RecordState): CertificationRecord {
    return new CertificationRecord(state);
  }

  get status(): RecordStatus {
    return this.#state.status;
  }

  get expiryWarningRaised(): boolean {
    return this.#state.expiryWarningRaised;
  }

  get supersededOn(): DateOnly | null {
    return this.#state.supersededOn;
  }

  get revokedBy(): string | null {
    return this.#state.revokedBy;
  }

  get revokedAt(): Date | null {
    return this.#state.revokedAt;
  }

  get revocationReason(): string | null {
    return this.#state.revocationReason;
  }

  get allowedTransitions(): RecordStatus[] {
    return transitions.allowedFrom(this.#state.status);
  }

  get snapshot(): RecordSnapshot {
    return {
      recordId: this.id,
      certificationId: this.certificationId,
      issueDate: this.issueDate,
      validUntil: this.validUntil,
      isRevoked: this.#state.status === "Revoked",
    };
  }

  isPastValidity(today: DateOnly): boolean {
    return this.validUntil !== null && this.validUntil < today;
  }

  daysRemaining(asOf: DateOnly): number | null {
    return this.validUntil === null ? null : CertificationValidity.daysRemaining(this.validUntil, asOf);
  }

  expire(today: DateOnly, now: Date): void {
    transitions.ensureCanTransition(this.#state.status, "Expired");
    const lastDay = this.validUntil;
    if (lastDay === null || lastDay >= today) {
      throw new BusinessRuleError("record_not_expired", `Certification record ${this.id} is still valid.`);
    }
    this.#state.status = "Expired";
    const { employeeId, certificationId } = this;
    this.raise(
      (): CertificationExpired => ({ type: "CertificationExpired", recordId: this.id, employeeId, certificationId, validUntil: lastDay, occurredAt: now }),
    );
  }

  /** Raises CertificationExpiring the first time an active certificate is inside its renewal window. */
  warnIfExpiring(today: DateOnly, renewalWindowDays: number, now: Date): boolean {
    const lastDay = this.validUntil;
    if (
      this.#state.status !== "Active" ||
      this.#state.expiryWarningRaised ||
      lastDay === null ||
      CertificationValidity.stateOn(lastDay, renewalWindowDays, today) !== "ExpiringSoon"
    ) {
      return false;
    }
    this.#state.expiryWarningRaised = true;
    const { employeeId, certificationId } = this;
    const daysRemaining = CertificationValidity.daysRemaining(lastDay, today);
    this.raise(
      (): CertificationExpiring => ({
        type: "CertificationExpiring",
        recordId: this.id,
        employeeId,
        certificationId,
        validUntil: lastDay,
        daysRemaining,
        occurredAt: now,
      }),
    );
    return true;
  }

  /** Retires an active certificate that a longer-lasting one replaces; it stays in the history. */
  supersede(today: DateOnly): void {
    transitions.ensureCanTransition(this.#state.status, "Superseded");
    this.#state.status = "Superseded";
    this.#state.supersededOn = today;
  }

  restore(): void {
    transitions.ensureCanTransition(this.#state.status, "Active");
    this.#state.status = "Active";
    this.#state.supersededOn = null;
  }

  revoke(by: string, reason: string, now: Date): void {
    transitions.ensureCanTransition(this.#state.status, "Revoked");
    const revocationReason = Guard.text(reason, "Reason", CertificationRecord.ReasonMaxLength);
    const revokedBy = Guard.text(by, "Revoked by", CertificationRecord.ActorMaxLength);
    this.#state.revocationReason = revocationReason;
    this.#state.revokedBy = revokedBy;
    this.#state.revokedAt = now;
    this.#state.status = "Revoked";
  }
}
