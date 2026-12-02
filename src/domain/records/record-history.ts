import type { DateOnly } from "../common/dates.js";
import { compareCoverage } from "../compliance/compliance-calculator.js";
import type { CertificationRecord } from "./certification-record.js";

export interface HistoryChanges {
  superseded: CertificationRecord[];
  restored: CertificationRecord[];
  expired: CertificationRecord[];
}

/**
 * Keeps an employee's certificates for one certification in order: of those active or superseded, only the one valid
 * the longest stays active. Recording a renewal supersedes the old certificate, and revoking the renewal brings the
 * old one back; one brought back after its last valid day is marked expired straight away.
 */
export const RecordHistory = {
  settle(records: readonly CertificationRecord[], today: DateOnly, now: Date): HistoryChanges {
    const candidates = records.filter((r) => r.status === "Active" || r.status === "Superseded");
    if (new Set(candidates.map((r) => `${r.employeeId}:${r.certificationId}`)).size > 1) {
      throw new RangeError("Records must belong to one employee and one certification.");
    }
    const keeper = RecordHistory.keeper(candidates);
    if (!keeper) {
      return { superseded: [], restored: [], expired: [] };
    }

    const superseded = candidates.filter((r) => r !== keeper && r.status === "Active");
    for (const record of superseded) {
      record.supersede(today);
    }
    if (keeper.status !== "Superseded") {
      return { superseded, restored: [], expired: [] };
    }
    keeper.restore();
    if (!keeper.isPastValidity(today)) {
      return { superseded, restored: [keeper], expired: [] };
    }
    keeper.expire(today, now);
    return { superseded, restored: [keeper], expired: [keeper] };
  },

  /** No expiry first, then the latest last valid day, then the latest issue, then the one already active, then the latest recorded. */
  keeper(candidates: readonly CertificationRecord[]): CertificationRecord | undefined {
    return [...candidates].sort(
      (a, b) =>
        compareCoverage(a, b) ||
        Number(b.status === "Active") - Number(a.status === "Active") ||
        b.recordedAt.getTime() - a.recordedAt.getTime(),
    )[0];
  },
};
