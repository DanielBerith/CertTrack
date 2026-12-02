import { round } from "../common/numbers.js";
import type { ComplianceStatus, EmployeeCompliance, RequirementState } from "./compliance-calculator.js";

export class ComplianceTally {
  readonly employees: number;
  readonly compliant: number;
  readonly expiringSoon: number;
  readonly nonCompliant: number;

  constructor(employees: number, compliant: number, expiringSoon: number, nonCompliant: number) {
    this.employees = employees;
    this.compliant = compliant;
    this.expiringSoon = expiringSoon;
    this.nonCompliant = nonCompliant;
  }

  static of(statuses: Iterable<ComplianceStatus>): ComplianceTally {
    let tally = new ComplianceTally(0, 0, 0, 0);
    for (const status of statuses) {
      tally = tally.add(status);
    }
    return tally;
  }

  /** Employees holding everything they need today (compliant or expiring soon), in percent; null without employees. */
  get compliancePercent(): number | null {
    return this.employees === 0 ? null : round(((this.compliant + this.expiringSoon) * 100) / this.employees, 1);
  }

  add(status: ComplianceStatus): ComplianceTally {
    return new ComplianceTally(
      this.employees + 1,
      this.compliant + (status === "Compliant" ? 1 : 0),
      this.expiringSoon + (status === "ExpiringSoon" ? 1 : 0),
      this.nonCompliant + (status === "NonCompliant" ? 1 : 0),
    );
  }
}

export interface RequirementTally {
  certificationId: number;
  valid: number;
  expiringSoon: number;
  expired: number;
  missing: number;
}

export interface RoleCompliance {
  roleId: number;
  tally: ComplianceTally;
  requirements: RequirementTally[];
}

export interface DepartmentCompliance {
  departmentId: number;
  tally: ComplianceTally;
}

export interface ComplianceReport {
  overall: ComplianceTally;
  departments: DepartmentCompliance[];
  roles: RoleCompliance[];
}

export interface AssessedEmployee {
  employeeId: number;
  departmentId: number;
  roleIds: readonly number[];
  compliance: EmployeeCompliance;
}

/**
 * Adds up assessed employees per department and per role. An employee counts once in each of their roles, with
 * the status of all their requirements; a role's requirement tallies only look at that role's certifications.
 */
export const ComplianceReportBuilder = {
  build(employees: readonly AssessedEmployee[], roleRequirements: ReadonlyMap<number, readonly number[]>): ComplianceReport {
    const departmentIds = [...new Set(employees.map((e) => e.departmentId))].sort((a, b) => a - b);
    const departments = departmentIds.map((departmentId) => ({
      departmentId,
      tally: ComplianceTally.of(employees.filter((e) => e.departmentId === departmentId).map((e) => e.compliance.status)),
    }));

    const roles = [...roleRequirements.keys()]
      .sort((a, b) => a - b)
      .map((roleId) => {
        const members = employees.filter((e) => e.roleIds.includes(roleId));
        const required = [...(roleRequirements.get(roleId) ?? [])].sort((a, b) => a - b);
        return {
          roleId,
          tally: ComplianceTally.of(members.map((m) => m.compliance.status)),
          requirements: required.map((certificationId) => tallyOf(certificationId, members)),
        };
      });

    return { overall: ComplianceTally.of(employees.map((e) => e.compliance.status)), departments, roles };
  },
};

function tallyOf(certificationId: number, members: readonly AssessedEmployee[]): RequirementTally {
  const states: RequirementState[] = members.map(
    (m) => m.compliance.requirements.find((r) => r.certificationId === certificationId)?.state ?? "Missing",
  );
  const count = (state: RequirementState) => states.filter((s) => s === state).length;
  return { certificationId, valid: count("Valid"), expiringSoon: count("ExpiringSoon"), expired: count("Expired"), missing: count("Missing") };
}
