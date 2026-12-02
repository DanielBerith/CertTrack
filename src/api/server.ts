import { createComplianceJob } from "../infrastructure/jobs/compliance-job.js";
import { applyMigrations, openDatabase } from "../infrastructure/persistence/database.js";
import { seedSampleData } from "../infrastructure/seeding/sample-data.js";
import { SystemClock } from "../infrastructure/time/clocks.js";
import { buildApp } from "./app.js";
import { readBoolean, readInteger, readText } from "./settings.js";

const env = process.env;
const port = readInteger(env, "PORT", 5084, 1, 65535);
const host = readText(env, "HOST", "127.0.0.1");
const databasePath = readText(env, "DATABASE_PATH", "certtrack.db");
const seed = readBoolean(env, "SEED_SAMPLE_DATA", true);
const jobEnabled = readBoolean(env, "COMPLIANCE_JOB_ENABLED", true);
const jobIntervalMinutes = readInteger(env, "COMPLIANCE_JOB_INTERVAL_MINUTES", 60, 1, 1440);
const level = readText(env, "LOG_LEVEL", "info");

const database = openDatabase(databasePath);
applyMigrations(database);
const clock = new SystemClock();
const { server, services, servicesAt } = buildApp({ database, clock, logger: { level } });

if (seed) {
  const seeded = await seedSampleData(servicesAt, clock);
  server.log.info(seeded ? "Sample data added." : "Sample data already present.");
}

const job = createComplianceJob({
  runs: services.runs,
  clock,
  intervalMs: jobIntervalMinutes * 60_000,
  logger: {
    info: (message) => server.log.info(message),
    error: (message, error) => server.log.error({ err: error }, message),
  },
});
if (jobEnabled) {
  job.start();
} else {
  server.log.info("Daily compliance job is disabled.");
}
server.addHook("onClose", async () => job.stop());

for (const signal of ["SIGINT", "SIGTERM"] as const) {
  process.once(signal, () => {
    void server.close().then(() => process.exit(0));
  });
}

await server.listen({ port, host });
