import { describe, expect, it } from "vitest";
import { addDays, addMonths } from "../../../src/domain/common/dates.js";
import { InvalidStatusTransitionError } from "../../../src/domain/common/errors.js";
import type { CertificationExpired, CertificationExpiring } from "../../../src/domain/compliance/compliance-events.js";
import { CertificationRecord } from "../../../src/domain/records/certification-record.js";
import { RecordHistory, type HistoryChanges } from "../../../src/domain/records/record-history.js";
import { certification, Now, record, recordValidUntil, ruleError, singleEvent, Today } from "../support/test-data.js";

const yearly = certification(1, 12, 30);
const permanent = certification(2, null);

function changed(changes: HistoryChanges): number {
  return changes.superseded.length + changes.restored.length + changes.expired.length;
}

describe("a certification record", () => {
  it("takes its expiry from the certification", () => {
    const created = CertificationRecord.create(4, yearly, "2026-01-10", " FA-0001 ", "hr1", Today, Now);
    expect([created.employeeId, created.certificationId, created.validUntil, created.certificateNumber]).toEqual([4, 1, "2027-01-09", "FA-0001"]);
    expect([created.status, created.recordedBy, created.recordedAt]).toEqual(["Active", "hr1", Now]);
    expect(created.daysRemaining(Today)).toBe(299);
  });

  it("has no last day when the certificate never expires", () => {
    const created = record(1, permanent, "2010-05-01");
    expect(created.validUntil).toBeNull();
    expect(created.daysRemaining(Today)).toBeNull();
    expect(created.isPastValidity(addMonths(Today, 600))).toBe(false);
  });

  it("refuses an issue date after today", () => {
    const error = ruleError(() => record(1, yearly, addDays(Today, 1)));
    expect([error.code, error.message]).toEqual(["issue_date_in_future", "The issue date 2026-03-17 is after today."]);
  });

  it("refuses a retired certification", () => {
    const retired = certification(3);
    retired.retire(0);
    expect(ruleError(() => record(1, retired, Today)).code).toBe("certification_retired");
  });

  it("keeps a certificate that ended before today as expired history, without an event", () => {
    const history = record(1, yearly, "2024-01-01");
    expect(history.status).toBe("Expired");
    expect(history.hasEvents).toBe(false);
  });

  it("is still active on its last day", () => {
    const lastDay = record(1, yearly, "2025-03-17");
    expect(lastDay.validUntil).toBe(Today);
    expect(lastDay.status).toBe("Active");
  });

  it("raises an event when it is expired after its last day", () => {
    const due = recordValidUntil(7, yearly, addDays(Today, -1), 4);
    due.expire(Today, Now);
    expect(due.status).toBe("Expired");
    expect(singleEvent<CertificationExpired>(due)).toEqual({
      type: "CertificationExpired",
      recordId: 7,
      employeeId: 4,
      certificationId: 1,
      validUntil: "2026-03-15",
      occurredAt: Now,
    });
  });

  it("cannot be expired while still valid or when it never expires", () => {
    expect(ruleError(() => recordValidUntil(7, yearly, Today).expire(Today, Now)).code).toBe("record_not_expired");
    expect(() => record(1, permanent, "2010-05-01").expire(Today, Now)).toThrow();
  });

  it("warns once when it enters the renewal window", () => {
    const due = recordValidUntil(7, yearly, addDays(Today, 30), 4);
    expect(due.warnIfExpiring(Today, 30, Now)).toBe(true);
    expect(due.warnIfExpiring(addDays(Today, 1), 30, Now)).toBe(false);
    expect(due.expiryWarningRaised).toBe(true);
    expect(singleEvent<CertificationExpiring>(due)).toEqual({
      type: "CertificationExpiring",
      recordId: 7,
      employeeId: 4,
      certificationId: 1,
      validUntil: "2026-04-15",
      daysRemaining: 30,
      occurredAt: Now,
    });
  });

  it("does not warn outside the window or after the last day", () => {
    const later = recordValidUntil(7, yearly, addDays(Today, 31));
    expect(later.warnIfExpiring(Today, 30, Now)).toBe(false);
    expect(later.warnIfExpiring(addDays(Today, 32), 30, Now)).toBe(false);
    expect(later.expiryWarningRaised).toBe(false);
  });

  it("does not warn about a certificate that never expires or is no longer active", () => {
    const revoked = recordValidUntil(2, yearly, addDays(Today, 5));
    revoked.revoke("hr1", "Recorded in error", Now);
    expect(record(1, permanent, "2010-05-01").warnIfExpiring(Today, 365, Now)).toBe(false);
    expect(revoked.warnIfExpiring(Today, 30, Now)).toBe(false);
  });

  it("records who revoked it, why and when", () => {
    const revoked = record(1, yearly, Today);
    revoked.revoke("hr2", " Wrong employee ", Now);
    expect([revoked.status, revoked.revokedBy, revoked.revocationReason, revoked.revokedAt]).toEqual(["Revoked", "hr2", "Wrong employee", Now]);
    expect(revoked.snapshot.isRevoked).toBe(true);
    expect(revoked.allowedTransitions).toEqual([]);
  });

  it("needs a reason to be revoked", () => {
    const active = record(1, yearly, Today);
    expect(ruleError(() => active.revoke("hr1", " ", Now)).code).toBe("required");
    expect(active.status).toBe("Active");
  });

  it("cannot be revoked twice", () => {
    const revoked = record(1, yearly, Today);
    revoked.revoke("hr1", "Error", Now);
    expect(() => revoked.revoke("hr1", "Again", Now)).toThrow(InvalidStatusTransitionError);
    expect(() => revoked.revoke("hr1", "Again", Now)).toThrow("CertificationRecord cannot move from Revoked to Revoked.");
  });

  it("moves between active and superseded", () => {
    const active = record(1, yearly, Today);
    active.supersede(Today);
    expect([active.status, active.supersededOn]).toEqual(["Superseded", Today]);
    expect(active.allowedTransitions).toEqual(["Active", "Revoked"]);
    active.restore();
    expect([active.status, active.supersededOn]).toEqual(["Active", null]);
  });

  it("can only be revoked once expired", () => {
    const history = record(1, yearly, "2024-01-01");
    expect(history.allowedTransitions).toEqual(["Revoked"]);
    expect(() => history.supersede(Today)).toThrow(InvalidStatusTransitionError);
    expect(() => history.restore()).toThrow(InvalidStatusTransitionError);
  });

  it("gives compliance what it needs", () => {
    expect(record(9, yearly, "2026-01-10").snapshot).toEqual({
      recordId: 9,
      certificationId: 1,
      issueDate: "2026-01-10",
      validUntil: "2027-01-09",
      isRevoked: false,
    });
  });
});

describe("the record history", () => {
  it("supersedes the old certificate when a renewal is recorded", () => {
    const old = record(1, yearly, "2025-06-01");
    const renewal = record(2, yearly, "2026-03-01");
    const changes = RecordHistory.settle([old, renewal], Today, Now);
    expect(changes.superseded).toEqual([old]);
    expect(changes.restored).toEqual([]);
    expect([old.status, old.supersededOn, renewal.status]).toEqual(["Superseded", Today, "Active"]);
  });

  it("supersedes an older certificate recorded later instead of the current one", () => {
    const current = record(1, yearly, "2026-03-01");
    const older = record(2, yearly, "2025-06-01");
    expect(RecordHistory.settle([current, older], Today, Now).superseded).toEqual([older]);
    expect(current.status).toBe("Active");
  });

  it("keeps a certificate that never expires over any dated one", () => {
    const dated = record(1, yearly, "2026-03-01");
    const lasting = record(2, certification(1, null), "2020-01-01");
    RecordHistory.settle([dated, lasting], Today, Now);
    expect([dated.status, lasting.status]).toEqual(["Superseded", "Active"]);
  });

  it("keeps the later issue when two end on the same day", () => {
    const first = record(1, yearly, "2026-01-01");
    const later = record(2, certification(1, 10), "2026-03-01");
    expect(later.validUntil).toBe(first.validUntil);
    RecordHistory.settle([first, later], Today, Now);
    expect([first.status, later.status]).toEqual(["Superseded", "Active"]);
  });

  it("keeps the one already active, then the latest recorded, when all else is equal", () => {
    const first = record(1, yearly, "2026-01-01", { recordedAt: new Date("2026-01-01T09:00:00Z") });
    const second = record(2, yearly, "2026-01-01", { recordedAt: new Date("2026-02-01T09:00:00Z") });
    expect(RecordHistory.keeper([first, second])).toBe(second);
    second.supersede(Today);
    expect(RecordHistory.keeper([first, second])).toBe(first);
  });

  it("leaves a settled history alone", () => {
    const old = record(1, yearly, "2025-06-01");
    const renewal = record(2, yearly, "2026-03-01");
    RecordHistory.settle([old, renewal], Today, Now);
    expect(changed(RecordHistory.settle([old, renewal], Today, Now))).toBe(0);
  });

  it("brings the old certificate back when the renewal is revoked", () => {
    const old = record(1, yearly, "2025-06-01");
    const renewal = record(2, yearly, "2026-03-01");
    RecordHistory.settle([old, renewal], Today, Now);
    renewal.revoke("hr1", "Wrong certificate", Now);
    const changes = RecordHistory.settle([old, renewal], Today, Now);
    expect(changes.restored).toEqual([old]);
    expect(changes.expired).toEqual([]);
    expect([old.status, old.supersededOn, old.hasEvents]).toEqual(["Active", null, false]);
  });

  it("brings back only the longest-lasting superseded certificate", () => {
    const oldest = record(1, yearly, "2025-04-01");
    const middle = record(2, yearly, "2025-09-01");
    const newest = record(3, yearly, "2026-03-01");
    RecordHistory.settle([oldest, middle], Today, Now);
    RecordHistory.settle([oldest, middle, newest], Today, Now);
    newest.revoke("hr1", "Wrong certificate", Now);
    RecordHistory.settle([oldest, middle, newest], Today, Now);
    expect([oldest.status, middle.status]).toEqual(["Superseded", "Active"]);
  });

  it("expires a certificate brought back after its last day, with an event", () => {
    const old = record(1, yearly, "2025-03-01", { today: "2025-12-01" });
    const renewal = record(2, yearly, "2026-02-01");
    RecordHistory.settle([old, renewal], "2026-02-01", Now);
    renewal.revoke("hr1", "Wrong certificate", Now);
    const changes = RecordHistory.settle([old, renewal], Today, Now);
    expect(changes.restored).toEqual([old]);
    expect(changes.expired).toEqual([old]);
    expect(old.status).toBe("Expired");
    expect(singleEvent<CertificationExpired>(old).type).toBe("CertificationExpired");
  });

  it("leaves expired and revoked certificates alone", () => {
    const history = record(1, yearly, "2023-01-01");
    const revoked = record(2, yearly, "2026-03-10");
    revoked.revoke("hr1", "Error", Now);
    expect(changed(RecordHistory.settle([history, revoked], Today, Now))).toBe(0);
    expect([history.status, revoked.status]).toEqual(["Expired", "Revoked"]);
  });

  it("refuses records of different employees", () => {
    const first = record(1, yearly, Today, { employeeId: 1 });
    const second = record(2, yearly, Today, { employeeId: 2 });
    expect(() => RecordHistory.settle([first, second], Today, Now)).toThrow(RangeError);
  });

  it("changes nothing without records", () => {
    expect(RecordHistory.settle([], Today, Now)).toEqual({ superseded: [], restored: [], expired: [] });
  });
});
