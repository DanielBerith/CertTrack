import { index, integer, sqliteTable, text, uniqueIndex } from "drizzle-orm/sqlite-core";

export const auditEntries = sqliteTable(
  "audit_entries",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    entityType: text("entity_type").notNull(),
    entityId: text("entity_id").notNull(),
    action: text("action").notNull(),
    summary: text("summary").notNull(),
    changes: text("changes").notNull(),
    actor: text("actor").notNull(),
    occurredAt: text("occurred_at").notNull(),
  },
  (t) => [index("ix_audit_entries_entity").on(t.entityType, t.entityId), index("ix_audit_entries_occurred_at").on(t.occurredAt)],
);

export const departments = sqliteTable(
  "departments",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull(),
    name: text("name").notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [uniqueIndex("ux_departments_code").on(t.code)],
);

export const certifications = sqliteTable(
  "certifications",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull(),
    name: text("name").notNull(),
    validityMonths: integer("validity_months"),
    renewalWindowDays: integer("renewal_window_days").notNull(),
    isActive: integer("is_active", { mode: "boolean" }).notNull(),
    createdAt: text("created_at").notNull(),
  },
  (t) => [uniqueIndex("ux_certifications_code").on(t.code)],
);

export const roles = sqliteTable(
  "roles",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    code: text("code").notNull(),
    name: text("name").notNull(),
    description: text("description"),
    createdAt: text("created_at").notNull(),
  },
  (t) => [uniqueIndex("ux_roles_code").on(t.code)],
);

export const roleRequirements = sqliteTable(
  "role_requirements",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    roleId: integer("role_id")
      .notNull()
      .references(() => roles.id),
    certificationId: integer("certification_id")
      .notNull()
      .references(() => certifications.id),
    requiredSince: text("required_since").notNull(),
  },
  (t) => [uniqueIndex("ux_role_requirements_role_certification").on(t.roleId, t.certificationId), index("ix_role_requirements_certification").on(t.certificationId)],
);

export const employees = sqliteTable(
  "employees",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    employeeNumber: text("employee_number").notNull(),
    displayName: text("display_name").notNull(),
    email: text("email").notNull(),
    departmentId: integer("department_id")
      .notNull()
      .references(() => departments.id),
    isActive: integer("is_active", { mode: "boolean" }).notNull(),
    complianceStatus: text("compliance_status"),
    complianceChangedOn: text("compliance_changed_on"),
    createdAt: text("created_at").notNull(),
  },
  (t) => [
    uniqueIndex("ux_employees_number").on(t.employeeNumber),
    uniqueIndex("ux_employees_email").on(t.email),
    index("ix_employees_department").on(t.departmentId),
  ],
);

export const employeeRoles = sqliteTable(
  "employee_roles",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    employeeId: integer("employee_id")
      .notNull()
      .references(() => employees.id),
    roleId: integer("role_id")
      .notNull()
      .references(() => roles.id),
    assignedOn: text("assigned_on").notNull(),
  },
  (t) => [uniqueIndex("ux_employee_roles_employee_role").on(t.employeeId, t.roleId), index("ix_employee_roles_role").on(t.roleId)],
);

export const certificationRecords = sqliteTable(
  "certification_records",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    employeeId: integer("employee_id")
      .notNull()
      .references(() => employees.id),
    certificationId: integer("certification_id")
      .notNull()
      .references(() => certifications.id),
    issueDate: text("issue_date").notNull(),
    validUntil: text("valid_until"),
    certificateNumber: text("certificate_number"),
    status: text("status").notNull(),
    recordedBy: text("recorded_by").notNull(),
    recordedAt: text("recorded_at").notNull(),
    expiryWarningRaised: integer("expiry_warning_raised", { mode: "boolean" }).notNull(),
    supersededOn: text("superseded_on"),
    revokedBy: text("revoked_by"),
    revokedAt: text("revoked_at"),
    revocationReason: text("revocation_reason"),
  },
  (t) => [
    index("ix_certification_records_employee").on(t.employeeId),
    index("ix_certification_records_status_valid_until").on(t.status, t.validUntil),
    uniqueIndex("ux_certification_records_certificate_number").on(t.certificationId, t.certificateNumber),
  ],
);

export const complianceRuns = sqliteTable(
  "compliance_runs",
  {
    id: integer("id").primaryKey({ autoIncrement: true }),
    version: integer("version").notNull(),
    runDate: text("run_date").notNull(),
    trigger: text("trigger").notNull(),
    runBy: text("run_by").notNull(),
    ranAt: text("ran_at").notNull(),
    recordsExpired: integer("records_expired").notNull(),
    expiryWarnings: integer("expiry_warnings").notNull(),
    employeesAssessed: integer("employees_assessed").notNull(),
    employeesCompliant: integer("employees_compliant").notNull(),
    employeesExpiringSoon: integer("employees_expiring_soon").notNull(),
    employeesNonCompliant: integer("employees_non_compliant").notNull(),
    newlyNonCompliant: integer("newly_non_compliant").notNull(),
  },
  (t) => [index("ix_compliance_runs_run_date").on(t.runDate, t.trigger)],
);
