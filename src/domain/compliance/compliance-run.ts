import type { DateOnly } from "../common/dates.js";
import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";
import type { ComplianceTally } from "./compliance-report.js";

export const RunTriggers = ["Manual", "Scheduled"] as const;
export type RunTrigger = (typeof RunTriggers)[number];

export interface ComplianceRunSummary {
  recordsExpired: number;
  expiryWarnings: number;
  employeesAssessed: number;
  employeesCompliant: number;
  employeesExpiringSoon: number;
  employeesNonCompliant: number;
  newlyNonCompliant: number;
}

export function summarise(recordsExpired: number, expiryWarnings: number, employees: ComplianceTally, newlyNonCompliant: number): ComplianceRunSummary {
  return {
    recordsExpired,
    expiryWarnings,
    employeesAssessed: employees.employees,
    employeesCompliant: employees.compliant,
    employeesExpiringSoon: employees.expiringSoon,
    employeesNonCompliant: employees.nonCompliant,
    newlyNonCompliant,
  };
}

export interface ComplianceRunState {
  id: number;
  version: number;
  runDate: DateOnly;
  trigger: RunTrigger;
  runBy: string;
  ranAt: Date;
  summary: ComplianceRunSummary;
}

export class ComplianceRun extends AggregateRoot {
  static readonly RunByMaxLength = 100;

  readonly runDate: DateOnly;
  readonly trigger: RunTrigger;
  readonly runBy: string;
  readonly ranAt: Date;
  readonly summary: Readonly<ComplianceRunSummary>;

  private constructor(state: ComplianceRunState) {
    super(state.id, state.version);
    this.runDate = state.runDate;
    this.trigger = state.trigger;
    this.runBy = state.runBy;
    this.ranAt = state.ranAt;
    this.summary = { ...state.summary };
  }

  static record(runDate: DateOnly, trigger: RunTrigger, runBy: string, summary: ComplianceRunSummary, now: Date): ComplianceRun {
    return new ComplianceRun({
      id: 0,
      version: 0,
      runDate,
      trigger,
      runBy: Guard.text(runBy, "Run by", ComplianceRun.RunByMaxLength),
      ranAt: now,
      summary,
    });
  }

  static restore(state: ComplianceRunState): ComplianceRun {
    return new ComplianceRun(state);
  }
}
