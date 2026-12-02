import type { DateOnly } from "../common/dates.js";
import { AggregateRoot, Entity } from "../common/entity.js";
import { BusinessRuleError } from "../common/errors.js";
import { Guard } from "../common/guard.js";
import type { ComplianceStatus, EmployeeCompliance } from "../compliance/compliance-calculator.js";
import type { EmployeeNonCompliant } from "../compliance/compliance-events.js";

export class EmployeeRole extends Entity {
  readonly roleId: number;
  readonly assignedOn: DateOnly;

  constructor(id: number, roleId: number, assignedOn: DateOnly) {
    super(id);
    this.roleId = roleId;
    this.assignedOn = assignedOn;
  }
}

export interface EmployeeDetails {
  displayName: string;
  email: string;
  departmentId: number;
}

export interface EmployeeState extends EmployeeDetails {
  id: number;
  version: number;
  employeeNumber: string;
  isActive: boolean;
  createdAt: Date;
  complianceStatus: ComplianceStatus | null;
  complianceChangedOn: DateOnly | null;
}

export class Employee extends AggregateRoot {
  static readonly NumberMaxLength = 20;
  static readonly NameMaxLength = 100;
  static readonly EmailMaxLength = 254;
  static readonly MaxRoles = 10;

  readonly employeeNumber: string;
  readonly createdAt: Date;
  #state: EmployeeState;
  readonly #roles: EmployeeRole[];

  private constructor(state: EmployeeState, roles: EmployeeRole[]) {
    super(state.id, state.version);
    this.employeeNumber = state.employeeNumber;
    this.createdAt = state.createdAt;
    this.#state = { ...state };
    this.#roles = [...roles];
  }

  static create(employeeNumber: string, details: EmployeeDetails, now: Date): Employee {
    const employee = new Employee(
      {
        id: 0,
        version: 0,
        employeeNumber: Guard.code(employeeNumber, "Employee number", Employee.NumberMaxLength),
        displayName: "",
        email: "",
        departmentId: 0,
        isActive: true,
        createdAt: now,
        complianceStatus: null,
        complianceChangedOn: null,
      },
      [],
    );
    employee.updateDetails(details);
    return employee;
  }

  static restore(state: EmployeeState, roles: EmployeeRole[]): Employee {
    return new Employee(state, roles);
  }

  static normalizeEmail(email: string): string {
    return email.trim().toLowerCase();
  }

  get displayName(): string {
    return this.#state.displayName;
  }

  get email(): string {
    return this.#state.email;
  }

  get departmentId(): number {
    return this.#state.departmentId;
  }

  get isActive(): boolean {
    return this.#state.isActive;
  }

  /** The outcome of the latest assessment; null until assessed, and while inactive. */
  get complianceStatus(): ComplianceStatus | null {
    return this.#state.complianceStatus;
  }

  get complianceChangedOn(): DateOnly | null {
    return this.#state.complianceChangedOn;
  }

  get roles(): readonly EmployeeRole[] {
    return this.#roles;
  }

  get roleIds(): number[] {
    return this.#roles.map((r) => r.roleId);
  }

  updateDetails(details: EmployeeDetails): void {
    const displayName = Guard.text(details.displayName, "Display name", Employee.NameMaxLength);
    const email = Employee.normalizeEmail(Guard.text(details.email, "Email", Employee.EmailMaxLength));
    this.#state.displayName = displayName;
    this.#state.email = email;
    this.#state.departmentId = details.departmentId;
  }

  assignRole(roleId: number, today: DateOnly): void {
    this.ensureActive();
    if (this.#roles.some((r) => r.roleId === roleId)) {
      throw new BusinessRuleError("role_already_assigned", `Employee ${this.employeeNumber} already has role ${roleId}.`);
    }
    if (this.#roles.length >= Employee.MaxRoles) {
      throw new BusinessRuleError("too_many_roles", `An employee can have at most ${Employee.MaxRoles} roles.`);
    }
    this.#roles.push(new EmployeeRole(0, roleId, today));
  }

  removeRole(roleId: number): void {
    const index = this.#roles.findIndex((r) => r.roleId === roleId);
    if (index < 0) {
      throw new BusinessRuleError("role_not_assigned", `Employee ${this.employeeNumber} does not have role ${roleId}.`);
    }
    this.#roles.splice(index, 1);
  }

  deactivate(): void {
    if (!this.#state.isActive) {
      throw new BusinessRuleError("employee_already_inactive", `Employee ${this.employeeNumber} is already inactive.`);
    }
    this.#state.isActive = false;
    this.#state.complianceStatus = null;
    this.#state.complianceChangedOn = null;
  }

  activate(): void {
    if (this.#state.isActive) {
      throw new BusinessRuleError("employee_already_active", `Employee ${this.employeeNumber} is already active.`);
    }
    this.#state.isActive = true;
  }

  ensureActive(): void {
    if (!this.#state.isActive) {
      throw new BusinessRuleError("employee_inactive", `Employee ${this.employeeNumber} is inactive.`);
    }
  }

  /** Stores the assessment when the status changed. Returns true, and raises EmployeeNonCompliant, when the employee just became non-compliant. */
  recordCompliance(compliance: EmployeeCompliance, now: Date): boolean {
    this.ensureActive();
    if (this.#state.complianceStatus === compliance.status) {
      return false;
    }
    this.#state.complianceStatus = compliance.status;
    this.#state.complianceChangedOn = compliance.asOf;
    if (compliance.status !== "NonCompliant") {
      return false;
    }
    const departmentId = this.departmentId;
    const missing = compliance.missing;
    const expired = compliance.expired;
    this.raise(
      (): EmployeeNonCompliant => ({
        type: "EmployeeNonCompliant",
        employeeId: this.id,
        departmentId,
        missingCertificationIds: missing,
        expiredCertificationIds: expired,
        occurredAt: now,
      }),
    );
    return true;
  }
}
