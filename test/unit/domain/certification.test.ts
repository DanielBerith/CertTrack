import { describe, expect, it } from "vitest";
import { Certification, CertificationValidity, type ValidityState } from "../../../src/domain/certifications/certification.js";
import { certification, Now, ruleError, Today } from "../support/test-data.js";

describe("certificate validity", () => {
  it.each([
    ["2026-03-16", 12, "2027-03-15"],
    ["2026-03-16", 1, "2026-04-15"],
    ["2026-03-01", 1, "2026-03-31"],
    ["2026-01-01", 36, "2028-12-31"],
    ["2026-12-31", 1, "2027-01-30"],
  ])("issued on %s for %i months lasts until the day before the anniversary, %s", (issued, months, lastDay) => {
    expect(CertificationValidity.validUntil(issued, months)).toBe(lastDay);
  });

  it.each([
    ["2026-01-31", 1, "2026-02-28"],
    ["2026-01-29", 1, "2026-02-28"],
    ["2028-02-29", 12, "2029-02-28"],
    ["2026-03-31", 1, "2026-04-30"],
    ["2026-08-31", 6, "2027-02-28"],
  ])("issued on %s for %i months lasts to the end of the month without that day, %s", (issued, months, lastDay) => {
    expect(CertificationValidity.validUntil(issued, months)).toBe(lastDay);
  });

  it("never ends without a validity", () => {
    expect(CertificationValidity.validUntil(Today, null)).toBeNull();
  });

  it.each([
    ["2026-03-20", 4],
    ["2026-03-16", 0],
    ["2026-03-15", -1],
    ["2025-03-16", -365],
  ])("counts the days left to %s as %i", (validUntil, expected) => {
    expect(CertificationValidity.daysRemaining(validUntil, Today)).toBe(expected);
  });

  it.each<[string, number, ValidityState]>([
    ["2026-06-30", 30, "Valid"],
    ["2026-04-16", 30, "Valid"],
    ["2026-04-15", 30, "ExpiringSoon"],
    ["2026-04-16", 31, "ExpiringSoon"],
    ["2026-03-16", 0, "ExpiringSoon"],
    ["2026-03-17", 0, "Valid"],
    ["2026-03-15", 30, "Expired"],
  ])("valid until %s with a %i day window is %s", (validUntil, window, expected) => {
    expect(CertificationValidity.stateOn(validUntil, window, Today)).toBe(expected);
  });

  it("is always valid for a certificate that never expires", () => {
    expect(CertificationValidity.stateOn(null, 365, Today)).toBe("Valid");
  });
});

describe("a certification", () => {
  it("starts active with an upper-case code", () => {
    const created = Certification.create(" first-aid ", " First aid ", 36, 60, Now);
    expect([created.code, created.name, created.validityMonths, created.renewalWindowDays]).toEqual(["FIRST-AID", "First aid", 36, 60]);
    expect(created.isActive).toBe(true);
    expect(created.expires).toBe(true);
    expect(created.createdAt).toEqual(Now);
  });

  it.each(["FIRST AID", "FIRST_AID", "ÉCOLE"])("only takes letters, digits and dashes in a code: %s", (code) => {
    expect(ruleError(() => Certification.create(code, "Name", 12, 30, Now)).code).toBe("invalid_code");
  });

  it("never expires and has no renewal window without a validity", () => {
    const induction = Certification.create("INDUCTION", "Site induction", null, 30, Now);
    expect(induction.expires).toBe(false);
    expect(induction.renewalWindowDays).toBe(0);
    expect(induction.validUntil(Today)).toBeNull();
  });

  it.each([0, 121])("needs a validity between 1 and 120 months, not %i", (months) => {
    const error = ruleError(() => Certification.create("CERT", "Name", months, 0, Now));
    expect(error.code).toBe("out_of_range");
    expect(error.message).toBe("Validity must be between 1 and 120.");
  });

  it.each([-1, 366])("needs a renewal window between 0 and 365 days, not %i", (days) => {
    expect(ruleError(() => Certification.create("CERT", "Name", 60, days, Now)).code).toBe("out_of_range");
  });

  it.each([
    [1, 26],
    [2, 54],
    [12, 334],
    [14, 365],
    [120, 365],
  ])("allows a longer renewal window for a longer validity: %i months, %i days", (months, expected) => {
    expect(Certification.maxRenewalWindowFor(months)).toBe(expected);
  });

  it("refuses a renewal window as long as the validity", () => {
    const error = ruleError(() => Certification.create("CERT", "Name", 1, 27, Now));
    expect(error.code).toBe("renewal_window_too_long");
    expect(error.message).toBe("A renewal window of 27 days is too long for a validity of 1 month(s); the most is 26 days.");
  });

  it("keeps a new certificate valid on its first day with the longest window", () => {
    const monthly = Certification.create("CERT", "Name", 1, Certification.maxRenewalWindowFor(1), Now);
    const shortest = monthly.validUntil("2026-02-01");
    expect(CertificationValidity.stateOn(shortest, monthly.renewalWindowDays, "2026-02-01")).toBe("Valid");
  });

  it.each<[number | null, number]>([
    [null, 0],
    [1, 26],
    [2, 30],
    [36, 30],
  ])("defaults the renewal window to 30 days or less: %s months gives %i", (months, expected) => {
    expect(Certification.defaultRenewalWindowFor(months)).toBe(expected);
  });

  it("can change its name, validity and window", () => {
    const c = certification(1);
    c.update("Renamed", 24, 45);
    expect([c.name, c.validityMonths, c.renewalWindowDays]).toEqual(["Renamed", 24, 45]);
    expect(c.validUntil(Today)).toBe("2028-03-15");
  });

  it("keeps its details when a change is refused", () => {
    const c = certification(1, 12, 30);
    ruleError(() => c.update("Renamed", 1, 30));
    expect([c.name, c.validityMonths, c.renewalWindowDays]).toEqual(["Certification 1", 12, 30]);
  });

  it("can be retired and reinstated when no role requires it", () => {
    const c = certification(1);
    c.retire(0);
    expect(c.isActive).toBe(false);
    c.reinstate();
    expect(c.isActive).toBe(true);
  });

  it.each([
    [1, "Certification CERT1 is required by 1 role and cannot be retired."],
    [3, "Certification CERT1 is required by 3 roles and cannot be retired."],
  ])("cannot be retired while %i role(s) require it", (roles, message) => {
    const c = certification(1);
    const error = ruleError(() => c.retire(roles));
    expect([error.code, error.message]).toEqual(["certification_still_required", message]);
    expect(c.isActive).toBe(true);
  });

  it("refuses retiring twice and reinstating an active certification", () => {
    const c = certification(1);
    expect(ruleError(() => c.reinstate()).code).toBe("certification_not_retired");
    c.retire(0);
    expect(ruleError(() => c.retire(0)).code).toBe("certification_already_retired");
  });

  it("fails the active check once retired", () => {
    const c = certification(1);
    expect(() => c.ensureActive()).not.toThrow();
    c.retire(0);
    const error = ruleError(() => c.ensureActive());
    expect([error.code, error.message]).toEqual(["certification_retired", "Certification CERT1 is retired."]);
  });
});
