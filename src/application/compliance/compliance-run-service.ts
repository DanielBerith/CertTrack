import { z } from "zod";
import { Certification } from "../../domain/certifications/certification.js";
import { addDays, dateOf, type DateOnly } from "../../domain/common/dates.js";
import { ComplianceTally } from "../../domain/compliance/compliance-report.js";
import { ComplianceRun, RunTriggers, summarise, type RunTrigger } from "../../domain/compliance/compliance-run.js";
import { mapPage, type Paged } from "../common/paging.js";
import { SystemActor, type Transaction } from "../common/ports.js";
import { checkDateRange, pagingShape, parse, query } from "../common/validation.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";
import { catalogueOf, reassess } from "./assessor.js";

export const ComplianceRunEntity = "Compliance run";

export const complianceRunQuery = z
  .object({ from: query.date(), to: query.date(), trigger: query.oneOf(RunTriggers), ...pagingShape })
  .superRefine((value, ctx) => checkDateRange(value.from, value.to, ctx, "to", "from"));

export interface ComplianceRunDto {
  id: number;
  runDate: DateOnly;
  trigger: RunTrigger;
  runBy: string;
  ranAt: Date;
  recordsExpired: number;
  expiryWarnings: number;
  employeesAssessed: number;
  employeesCompliant: number;
  employeesExpiringSoon: number;
  employeesNonCompliant: number;
  newlyNonCompliant: number;
}

export function toRunDto(run: ComplianceRun): ComplianceRunDto {
  return { id: run.id, runDate: run.runDate, trigger: run.trigger, runBy: run.runBy, ranAt: run.ranAt, ...run.summary };
}

/**
 * The daily run over active employees: it marks certificates past their last valid day as expired, warns once about
 * certificates entering their renewal window, and reassesses everyone. Each event is raised once, however often it runs.
 */
export class ComplianceRunService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  run(actor: string): Promise<ComplianceRunDto> {
    return this.#uow.write(actor, (tx) => perform(tx, "Manual", tx.actor));
  }

  /** Runs unless a scheduled run already happened today. Used by the daily job. */
  runDue(): Promise<ComplianceRunDto | null> {
    return this.#uow.write(SystemActor, (tx) =>
      tx.complianceRuns.hasRun(dateOf(tx.now), "Scheduled") ? null : perform(tx, "Scheduled", SystemActor),
    );
  }

  list(input: unknown): Paged<ComplianceRunDto> {
    const filter = parse(complianceRunQuery, input);
    return this.#uow.read((tx) => mapPage(tx.complianceRuns.list(filter), toRunDto));
  }

  get(id: number): ComplianceRunDto {
    return this.#uow.read((tx) => toRunDto(found(tx.complianceRuns.get(id), ComplianceRunEntity, id)));
  }
}

function perform(tx: Transaction<Repositories>, trigger: RunTrigger, runBy: string): ComplianceRunDto {
  const today = dateOf(tx.now);
  const windows = new Map(tx.certifications.all().map((c) => [c.id, c.renewalWindowDays]));
  let expired = 0;
  let warned = 0;
  for (const record of tx.records.dueBy(addDays(today, Certification.MaxRenewalWindowDays))) {
    if (record.isPastValidity(today)) {
      record.expire(today, tx.now);
      expired++;
    } else if (record.warnIfExpiring(today, windows.get(record.certificationId) ?? 0, tx.now)) {
      warned++;
    }
  }

  const employees = tx.employees.active();
  const outcome = reassess(employees, catalogueOf(tx), tx.records.snapshotsOf(employees.map((e) => e.id)), today, tx.now);
  const summary = summarise(expired, warned, ComplianceTally.of(outcome.statuses), outcome.newlyNonCompliant);
  const run = tx.complianceRuns.add(ComplianceRun.record(today, trigger, runBy, summary, tx.now));
  tx.save();
  return toRunDto(run);
}
