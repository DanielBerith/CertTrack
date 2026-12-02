import type { DateOnly } from "../common/dates.js";
import type { DomainEvent } from "../common/entity.js";

/** Raised once when an active certificate enters its renewal window. */
export interface CertificationExpiring extends DomainEvent {
  readonly type: "CertificationExpiring";
  readonly recordId: number;
  readonly employeeId: number;
  readonly certificationId: number;
  readonly validUntil: DateOnly;
  readonly daysRemaining: number;
}

/** Raised when the daily run marks a certificate as expired. */
export interface CertificationExpired extends DomainEvent {
  readonly type: "CertificationExpired";
  readonly recordId: number;
  readonly employeeId: number;
  readonly certificationId: number;
  readonly validUntil: DateOnly;
}

/** Raised when an employee becomes non-compliant, with what is missing or expired. */
export interface EmployeeNonCompliant extends DomainEvent {
  readonly type: "EmployeeNonCompliant";
  readonly employeeId: number;
  readonly departmentId: number;
  readonly missingCertificationIds: readonly number[];
  readonly expiredCertificationIds: readonly number[];
}
