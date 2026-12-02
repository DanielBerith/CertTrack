import { expect } from "vitest";
import { buildApp, type App } from "../../../src/api/app.js";
import { addDays, addMonths, type DateOnly } from "../../../src/domain/common/dates.js";
import { applyMigrations, openDatabase, type AppDatabase } from "../../../src/infrastructure/persistence/database.js";
import { seedSampleData } from "../../../src/infrastructure/seeding/sample-data.js";
import { ManualClock } from "../../../src/infrastructure/time/clocks.js";
import { created, EventRecorder, ok, TestClient, uniqueCode, type ApiResponse } from "./client.js";

/** Monday 16 March 2026, 09:00 UTC. */
export const StartTime = new Date("2026-03-16T09:00:00Z");
export const Today: DateOnly = "2026-03-16";
export const EventTypes = ["CertificationExpiring", "CertificationExpired", "EmployeeNonCompliant"] as const;

export interface TestApp {
  app: App;
  database: AppDatabase;
  clock: ManualClock;
  client: TestClient;
  api: CertApi;
  events: EventRecorder;
  close(): Promise<void>;
}

export async function startApp(options: { seed?: boolean; actor?: string } = {}): Promise<TestApp> {
  const database = openDatabase(":memory:");
  applyMigrations(database);
  const clock = new ManualClock(StartTime);
  const app = buildApp({ database, clock });
  const events = new EventRecorder();
  for (const type of EventTypes) {
    app.events.register(type, events.handle);
  }
  if (options.seed) {
    await seedSampleData(app.servicesAt, clock);
  }
  await app.server.ready();
  const client = new TestClient(app.server, options.actor ?? "hr1");
  return { app, database, clock, client, api: new CertApi(client), events, close: () => app.server.close() };
}

export class CertApi {
  readonly client: TestClient;

  constructor(client: TestClient) {
    this.client = client;
  }

  as(actor: string): CertApi {
    return new CertApi(this.client.as(actor));
  }

  async department(): Promise<any> {
    return created(await this.client.post("/api/departments", { code: uniqueCode("D"), name: "Department" }));
  }

  postCertification(validityMonths: number | null = 12, renewalWindowDays: number | null = 30, code?: string): Promise<ApiResponse> {
    return this.client.post("/api/certifications", { code: code ?? uniqueCode("C"), name: "Certification", validityMonths, renewalWindowDays });
  }

  async certification(validityMonths: number | null = 12, renewalWindowDays: number | null = 30): Promise<any> {
    return created(await this.postCertification(validityMonths, renewalWindowDays));
  }

  postRole(...certificationIds: number[]): Promise<ApiResponse> {
    return this.client.post("/api/roles", { code: uniqueCode("R"), name: "Role", certificationIds });
  }

  async role(...certificationIds: number[]): Promise<any> {
    return created(await this.postRole(...certificationIds));
  }

  postEmployee(departmentId: number, ...roleIds: number[]): Promise<ApiResponse> {
    const number = uniqueCode("E");
    return this.client.post("/api/employees", {
      employeeNumber: number,
      displayName: `Employee ${number}`,
      email: `${number.toLowerCase()}@example.com`,
      departmentId,
      roleIds,
    });
  }

  async employee(departmentId: number, ...roleIds: number[]): Promise<any> {
    return created(await this.postEmployee(departmentId, ...roleIds));
  }

  /** An employee in a new department holding the roles. */
  async newEmployee(...roleIds: number[]): Promise<any> {
    return this.employee((await this.department()).id, ...roleIds);
  }

  getEmployee(id: number): Promise<any> {
    return this.client.getOk(`/api/employees/${id}`);
  }

  postRecord(employeeId: number, certificationId: number, issueDate: DateOnly, certificateNumber: string | null = null): Promise<ApiResponse> {
    return this.client.post("/api/records", { employeeId, certificationId, issueDate, certificateNumber });
  }

  async record(employeeId: number, certificationId: number, issueDate: DateOnly, certificateNumber: string | null = null): Promise<any> {
    return created(await this.postRecord(employeeId, certificationId, issueDate, certificateNumber));
  }

  /** Records a certificate of a 12-month certification whose last valid day is <validUntil>. */
  async recordValidUntil(employeeId: number, certificationId: number, validUntil: DateOnly): Promise<any> {
    const recorded = await this.record(employeeId, certificationId, addMonths(addDays(validUntil, 1), -12));
    expect(recorded.validUntil).toBe(validUntil);
    return recorded;
  }

  getRecord(id: number): Promise<any> {
    return this.client.getOk(`/api/records/${id}`);
  }

  revoke(recordId: number, reason: string | null = "Recorded in error"): Promise<ApiResponse> {
    return this.client.post(`/api/records/${recordId}/revoke`, { reason });
  }

  compliance(employeeId: number, asOf?: DateOnly): Promise<any> {
    return this.client.getOk(`/api/employees/${employeeId}/compliance${asOf ? `?asOf=${asOf}` : ""}`);
  }

  async run(): Promise<any> {
    return created(await this.client.post("/api/compliance/runs"));
  }

  async list(url: string): Promise<any> {
    return ok(await this.client.get(url));
  }
}
