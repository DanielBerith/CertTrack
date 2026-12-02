import type { Clock } from "../../application/common/ports.js";
import type { ComplianceRunService } from "../../application/compliance/compliance-run-service.js";
import { RepeatingJob, type JobLogger } from "./repeating-job.js";

export interface ComplianceJobOptions {
  runs: ComplianceRunService;
  clock: Clock;
  intervalMs: number;
  logger?: JobLogger;
}

/** Checks on start-up and then at a fixed interval whether today's run has happened, and runs it once a day. */
export function createComplianceJob(options: ComplianceJobOptions): RepeatingJob {
  const { runs, logger } = options;
  return new RepeatingJob({
    name: "Daily compliance job",
    clock: options.clock,
    firstDelayMs: () => 0,
    nextDelayMs: () => options.intervalMs,
    work: async () => {
      const run = await runs.runDue();
      if (run) {
        logger?.info(
          `Compliance run for ${run.runDate}: ${run.recordsExpired} certificates expired, ${run.expiryWarnings} expiry warnings, ${run.employeesNonCompliant} employees non-compliant.`,
        );
      }
    },
    ...(logger ? { logger } : {}),
  });
}
