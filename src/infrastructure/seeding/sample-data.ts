import { SystemActor, type Clock } from "../../application/common/ports.js";
import type { Services } from "../../application/services.js";
import { addDays, addMonths, dateOf, type DateOnly } from "../../domain/common/dates.js";
import { ShiftedClock } from "../time/clocks.js";

export const HistoryDays = 30;

/** The issue date of a certificate valid for <months> that ends on <lastDay>. */
function issuedFor(lastDay: DateOnly, months: number): DateOnly {
  return addMonths(addDays(lastDay, 1), -months);
}

/** Adds one example of every case, entered as of 30 days ago; today's run follows. Returns false if data exists. */
export async function seedSampleData(servicesAt: (clock: Clock) => Services, clock: Clock): Promise<boolean> {
  const current = servicesAt(clock);
  if (current.departments.list({}).totalCount > 0) {
    return false;
  }
  const past = servicesAt(new ShiftedClock(clock, -HistoryDays * 86_400_000));
  const today = dateOf(clock.now());
  const actor = SystemActor;

  const departments = new Map<string, number>();
  for (const [code, name] of [
    ["WH", "Warehouse"],
    ["LAB", "Laboratory"],
    ["ADM", "Administration"],
    ["OPS", "Operations"],
  ] as const) {
    departments.set(code, (await past.departments.create(actor, { code, name })).id);
  }

  const certifications = new Map<string, number>();
  for (const [code, name, validityMonths, renewalWindowDays] of [
    ["INDUCTION", "Site safety induction", null, null],
    ["FIRST-AID", "First aid level 1", 36, 60],
    ["FORKLIFT", "Forklift operator licence", 24, 30],
    ["FIRE-WARDEN", "Fire warden", 12, 30],
    ["HAZMAT", "Hazardous materials handling", 24, 45],
    ["LEGACY-SAFETY", "Legacy safety course", 12, 30],
  ] as const) {
    certifications.set(code, (await past.certifications.create(actor, { code, name, validityMonths, renewalWindowDays })).id);
  }
  const certification = (code: string) => certifications.get(code) ?? 0;

  const roles = new Map<string, number>();
  for (const [code, name, description, required] of [
    ["WH-OPERATOR", "Warehouse operator", "Moves and stores goods with lifting equipment.", ["INDUCTION", "FIRST-AID", "FORKLIFT"]],
    ["LAB-TECH", "Laboratory technician", "Handles samples and chemicals.", ["INDUCTION", "HAZMAT"]],
    ["WARDEN", "Fire warden", "Leads evacuation of a floor.", ["FIRE-WARDEN", "FIRST-AID"]],
    ["OFFICE", "Office staff", null, ["INDUCTION"]],
  ] as const) {
    const role = await past.roles.create(actor, { code, name, description, certificationIds: required.map(certification) });
    roles.set(code, role.id);
  }

  const employees = new Map<string, number>();
  for (const [number, department] of [
    ["E001", "WH"],
    ["E002", "WH"],
    ["E003", "WH"],
    ["E004", "LAB"],
    ["E005", "LAB"],
    ["E006", "ADM"],
    ["E007", "ADM"],
    ["E008", "OPS"],
    ["E009", "OPS"],
    ["E010", "OPS"],
  ] as const) {
    const label = number.slice(1);
    const employee = await past.employees.create(actor, {
      employeeNumber: number,
      displayName: `Employee ${label}`,
      email: `employee${label}@example.com`,
      departmentId: departments.get(department),
    });
    employees.set(number, employee.id);
  }
  const employee = (number: string) => employees.get(number) ?? 0;

  const record = async (number: string, code: string, issueDate: DateOnly, certificateNumber: string | null = null) =>
    (await past.records.create("hr1", { employeeId: employee(number), certificationId: certification(code), issueDate, certificateNumber })).id;

  await record("E001", "INDUCTION", addDays(today, -400));
  await record("E001", "FIRST-AID", addDays(today, -200), "FA-1001");
  await record("E001", "FORKLIFT", addDays(today, -100), "FL-2001");

  await record("E002", "INDUCTION", addDays(today, -750));
  await record("E002", "FIRST-AID", addDays(today, -300), "FA-1002");
  await record("E002", "FORKLIFT", issuedFor(addDays(today, 20), 24), "FL-2002");

  await record("E003", "INDUCTION", addDays(today, -500));
  await record("E003", "FORKLIFT", addDays(today, -60), "FL-2003");
  await record("E003", "FIRE-WARDEN", addDays(today, -90));
  await record("E003", "FIRST-AID", issuedFor(addDays(today, -10), 36), "FA-1003");

  await record("E004", "INDUCTION", addDays(today, -45));

  await record("E005", "INDUCTION", addDays(today, -800));
  await record("E005", "HAZMAT", issuedFor(today, 24), "HZ-3001");
  await record("E005", "HAZMAT", addDays(today, -35), "HZ-3002");

  await record("E006", "INDUCTION", addDays(today, -1000));

  await record("E007", "INDUCTION", addDays(today, -600));
  await record("E007", "FIRST-AID", addDays(today, -150), "FA-1007");
  await record("E007", "FIRE-WARDEN", issuedFor(addDays(today, 35), 12));
  const mistaken = await record("E007", "FIRE-WARDEN", addDays(today, -32));
  await past.records.revoke("hr2", mistaken, { reason: "Entered for the wrong employee" });

  await record("E008", "INDUCTION", addDays(today, -1500));
  await record("E008", "LEGACY-SAFETY", addDays(today, -900));

  await record("E009", "INDUCTION", addDays(today, -300));
  await record("E009", "FORKLIFT", addDays(today, -1000), "FL-1999");
  await record("E009", "FORKLIFT", addDays(today, -200), "FL-2009");
  await record("E009", "FIRST-AID", issuedFor(addDays(today, 45), 36), "FA-1009");

  for (const [number, role] of [
    ["E001", "WH-OPERATOR"],
    ["E002", "WH-OPERATOR"],
    ["E003", "WH-OPERATOR"],
    ["E003", "WARDEN"],
    ["E004", "LAB-TECH"],
    ["E005", "LAB-TECH"],
    ["E006", "OFFICE"],
    ["E007", "OFFICE"],
    ["E007", "WARDEN"],
    ["E008", "OFFICE"],
    ["E009", "WH-OPERATOR"],
  ] as const) {
    await past.employees.assignRole(actor, employee(number), { roleId: roles.get(role) });
  }

  await past.employees.deactivate(actor, employee("E008"));
  await past.certifications.retire(actor, certification("LEGACY-SAFETY"));

  await current.runs.runDue();
  return true;
}
