CREATE TABLE `audit_entries` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`entity_type` text NOT NULL,
	`entity_id` text NOT NULL,
	`action` text NOT NULL,
	`summary` text NOT NULL,
	`changes` text NOT NULL,
	`actor` text NOT NULL,
	`occurred_at` text NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_audit_entries_entity` ON `audit_entries` (`entity_type`,`entity_id`);--> statement-breakpoint
CREATE INDEX `ix_audit_entries_occurred_at` ON `audit_entries` (`occurred_at`);--> statement-breakpoint
CREATE TABLE `certification_records` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`employee_id` integer NOT NULL,
	`certification_id` integer NOT NULL,
	`issue_date` text NOT NULL,
	`valid_until` text,
	`certificate_number` text,
	`status` text NOT NULL,
	`recorded_by` text NOT NULL,
	`recorded_at` text NOT NULL,
	`expiry_warning_raised` integer NOT NULL,
	`superseded_on` text,
	`revoked_by` text,
	`revoked_at` text,
	`revocation_reason` text,
	FOREIGN KEY (`employee_id`) REFERENCES `employees`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`certification_id`) REFERENCES `certifications`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_certification_records_employee` ON `certification_records` (`employee_id`);--> statement-breakpoint
CREATE INDEX `ix_certification_records_status_valid_until` ON `certification_records` (`status`,`valid_until`);--> statement-breakpoint
CREATE UNIQUE INDEX `ux_certification_records_certificate_number` ON `certification_records` (`certification_id`,`certificate_number`);--> statement-breakpoint
CREATE TABLE `certifications` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`validity_months` integer,
	`renewal_window_days` integer NOT NULL,
	`is_active` integer NOT NULL,
	`created_at` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_certifications_code` ON `certifications` (`code`);--> statement-breakpoint
CREATE TABLE `compliance_runs` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`run_date` text NOT NULL,
	`trigger` text NOT NULL,
	`run_by` text NOT NULL,
	`ran_at` text NOT NULL,
	`records_expired` integer NOT NULL,
	`expiry_warnings` integer NOT NULL,
	`employees_assessed` integer NOT NULL,
	`employees_compliant` integer NOT NULL,
	`employees_expiring_soon` integer NOT NULL,
	`employees_non_compliant` integer NOT NULL,
	`newly_non_compliant` integer NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_compliance_runs_run_date` ON `compliance_runs` (`run_date`,`trigger`);--> statement-breakpoint
CREATE TABLE `departments` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`created_at` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_departments_code` ON `departments` (`code`);--> statement-breakpoint
CREATE TABLE `employee_roles` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`employee_id` integer NOT NULL,
	`role_id` integer NOT NULL,
	`assigned_on` text NOT NULL,
	FOREIGN KEY (`employee_id`) REFERENCES `employees`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`role_id`) REFERENCES `roles`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_employee_roles_employee_role` ON `employee_roles` (`employee_id`,`role_id`);--> statement-breakpoint
CREATE INDEX `ix_employee_roles_role` ON `employee_roles` (`role_id`);--> statement-breakpoint
CREATE TABLE `employees` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`employee_number` text NOT NULL,
	`display_name` text NOT NULL,
	`email` text NOT NULL,
	`department_id` integer NOT NULL,
	`is_active` integer NOT NULL,
	`compliance_status` text,
	`compliance_changed_on` text,
	`created_at` text NOT NULL,
	FOREIGN KEY (`department_id`) REFERENCES `departments`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_employees_number` ON `employees` (`employee_number`);--> statement-breakpoint
CREATE UNIQUE INDEX `ux_employees_email` ON `employees` (`email`);--> statement-breakpoint
CREATE INDEX `ix_employees_department` ON `employees` (`department_id`);--> statement-breakpoint
CREATE TABLE `role_requirements` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`role_id` integer NOT NULL,
	`certification_id` integer NOT NULL,
	`required_since` text NOT NULL,
	FOREIGN KEY (`role_id`) REFERENCES `roles`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`certification_id`) REFERENCES `certifications`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_role_requirements_role_certification` ON `role_requirements` (`role_id`,`certification_id`);--> statement-breakpoint
CREATE INDEX `ix_role_requirements_certification` ON `role_requirements` (`certification_id`);--> statement-breakpoint
CREATE TABLE `roles` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`description` text,
	`created_at` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_roles_code` ON `roles` (`code`);