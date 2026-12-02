import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import type { ComplianceStatus, RecordSnapshot } from "../../domain/compliance/compliance-calculator.js";
import { RequirementCatalogue } from "../../domain/compliance/requirement-catalogue.js";
import type { Employee } from "../../domain/employees/employee.js";
import type { Transaction } from "../common/ports.js";
import type { Repositories } from "../repositories.js";

type Tx = Transaction<Repositories>;

export interface AssessmentOutcome {
  statuses: ComplianceStatus[];
  newlyNonCompliant: number;
}

export function catalogueOf(tx: Tx): RequirementCatalogue {
  return RequirementCatalogue.from(tx.roles.all(), tx.certifications.all());
}

/** Brings the stored status of active employees up to date as of today. */
export function reassess(
  employees: readonly Employee[],
  catalogue: RequirementCatalogue,
  records: ReadonlyMap<number, readonly RecordSnapshot[]>,
  today: DateOnly,
  now: Date,
): AssessmentOutcome {
  const statuses: ComplianceStatus[] = [];
  let newlyNonCompliant = 0;
  for (const employee of employees.filter((e) => e.isActive)) {
    const compliance = catalogue.assess(employee.roleIds, records.get(employee.id) ?? [], today);
    statuses.push(compliance.status);
    if (employee.recordCompliance(compliance, now)) {
      newlyNonCompliant++;
    }
  }
  return { statuses, newlyNonCompliant };
}

/** Reassesses one employee from <records>, which may include changes not saved yet; by default the saved ones. */
export function refresh(tx: Tx, employee: Employee, records?: readonly RecordSnapshot[]): void {
  const snapshots = records ?? tx.records.snapshotsOf([employee.id]).get(employee.id) ?? [];
  reassess([employee], catalogueOf(tx), new Map([[employee.id, snapshots]]), dateOf(tx.now), tx.now);
}

export function reassessRoles(tx: Tx, roleIds: readonly number[]): AssessmentOutcome {
  if (roleIds.length === 0) {
    return { statuses: [], newlyNonCompliant: 0 };
  }
  const employees = tx.employees.active({ roleIds });
  const records = tx.records.snapshotsOf(employees.map((e) => e.id));
  return reassess(employees, catalogueOf(tx), records, dateOf(tx.now), tx.now);
}
