import { AuditService } from "./audit/audit-service.js";
import { CertificationService } from "./catalogue/certification-service.js";
import { DepartmentService } from "./catalogue/department-service.js";
import { RoleService } from "./catalogue/role-service.js";
import { ComplianceRunService } from "./compliance/compliance-run-service.js";
import { ComplianceService } from "./compliance/compliance-service.js";
import { EmployeeService } from "./employees/employee-service.js";
import { RecordService } from "./records/record-service.js";
import type { AppUnitOfWork, Repositories } from "./repositories.js";

export interface Services {
  departments: DepartmentService;
  certifications: CertificationService;
  roles: RoleService;
  employees: EmployeeService;
  records: RecordService;
  compliance: ComplianceService;
  runs: ComplianceRunService;
  audit: AuditService<Repositories>;
}

export function createServices(uow: AppUnitOfWork): Services {
  return {
    departments: new DepartmentService(uow),
    certifications: new CertificationService(uow),
    roles: new RoleService(uow),
    employees: new EmployeeService(uow),
    records: new RecordService(uow),
    compliance: new ComplianceService(uow),
    runs: new ComplianceRunService(uow),
    audit: new AuditService(uow),
  };
}
