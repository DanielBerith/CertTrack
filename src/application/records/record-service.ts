import { z } from "zod";
import { CertificationValidity, type ValidityState } from "../../domain/certifications/certification.js";
import { dateOf, type DateOnly } from "../../domain/common/dates.js";
import { CertificationRecord, RecordStatuses, type RecordStatus } from "../../domain/records/certification-record.js";
import { RecordHistory } from "../../domain/records/record-history.js";
import { CertificationEntity } from "../catalogue/certification-service.js";
import { ConflictError } from "../common/errors.js";
import type { Paged } from "../common/paging.js";
import type { Transaction } from "../common/ports.js";
import { checkDateRange, date, id, object, optionalText, pagingShape, parse, query, text } from "../common/validation.js";
import { refresh } from "../compliance/assessor.js";
import { EmployeeEntity } from "../employees/employee-service.js";
import { found, type AppUnitOfWork, type Repositories } from "../repositories.js";

export const RecordEntity = "Certification record";

export const createRecordRequest = object({
  employeeId: id(),
  certificationId: id(),
  issueDate: date(),
  certificateNumber: optionalText(CertificationRecord.CertificateNumberMaxLength),
});
export const revokeRecordRequest = object({ reason: text(CertificationRecord.ReasonMaxLength) });
export const recordQuery = z
  .object({
    employeeId: query.id(),
    certificationId: query.id(),
    status: query.oneOf(RecordStatuses),
    validUntilFrom: query.date(),
    validUntilTo: query.date(),
    ...pagingShape,
  })
  .superRefine((value, ctx) => checkDateRange(value.validUntilFrom, value.validUntilTo, ctx, "validUntilTo", "validUntilFrom"));

export interface RecordDto {
  id: number;
  employeeId: number;
  employeeNumber: string;
  employeeName: string;
  certificationId: number;
  certificationCode: string;
  certificationName: string;
  issueDate: DateOnly;
  validUntil: DateOnly | null;
  daysRemaining: number | null;
  /** Only for active and expired certificates. */
  validity: ValidityState | null;
  certificateNumber: string | null;
  status: RecordStatus;
  allowedTransitions: RecordStatus[];
  recordedBy: string;
  recordedAt: Date;
  expiryWarningRaised: boolean;
  supersededOn: DateOnly | null;
  revokedBy: string | null;
  revokedAt: Date | null;
  revocationReason: string | null;
}

function toDtos(tx: Transaction<Repositories>, records: readonly CertificationRecord[]): RecordDto[] {
  const employees = tx.employees.byIds(records.map((r) => r.employeeId));
  const certifications = new Map(tx.certifications.all().map((c) => [c.id, c]));
  const today = dateOf(tx.now);
  return records.map((r) => {
    const employee = employees.get(r.employeeId);
    const certification = certifications.get(r.certificationId);
    const counts = r.status === "Active" || r.status === "Expired";
    return {
      id: r.id,
      employeeId: r.employeeId,
      employeeNumber: employee?.employeeNumber ?? "",
      employeeName: employee?.displayName ?? "",
      certificationId: r.certificationId,
      certificationCode: certification?.code ?? "",
      certificationName: certification?.name ?? "",
      issueDate: r.issueDate,
      validUntil: r.validUntil,
      daysRemaining: r.daysRemaining(today),
      validity: counts ? CertificationValidity.stateOn(r.validUntil, certification?.renewalWindowDays ?? 0, today) : null,
      certificateNumber: r.certificateNumber,
      status: r.status,
      allowedTransitions: r.allowedTransitions,
      recordedBy: r.recordedBy,
      recordedAt: r.recordedAt,
      expiryWarningRaised: r.expiryWarningRaised,
      supersededOn: r.supersededOn,
      revokedBy: r.revokedBy,
      revokedAt: r.revokedAt,
      revocationReason: r.revocationReason,
    };
  });
}

function toDto(tx: Transaction<Repositories>, record: CertificationRecord): RecordDto {
  return toDtos(tx, [record])[0] as RecordDto;
}

export class RecordService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<RecordDto> {
    const filter = parse(recordQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.records.list(filter);
      return { ...page, items: toDtos(tx, page.items) };
    });
  }

  get(id: number): RecordDto {
    return this.#uow.read((tx) => toDto(tx, found(tx.records.get(id), RecordEntity, id)));
  }

  /** A renewal supersedes the certificate it replaces; a certificate that ended before today is kept as expired history. */
  create(actor: string, input: unknown): Promise<RecordDto> {
    const request = parse(createRecordRequest, input);
    return this.#uow.write(actor, (tx) => {
      const today = dateOf(tx.now);
      const employee = found(tx.employees.get(request.employeeId), EmployeeEntity, request.employeeId);
      employee.ensureActive();
      const certification = found(tx.certifications.get(request.certificationId), CertificationEntity, request.certificationId);
      const record = CertificationRecord.create(employee.id, certification, request.issueDate, request.certificateNumber, tx.actor, today, tx.now);

      const history = tx.records.ofEmployee(employee.id);
      if (history.some((r) => r.certificationId === certification.id && r.issueDate === record.issueDate && r.status !== "Revoked")) {
        throw new ConflictError(`Employee ${employee.employeeNumber} already has a ${certification.code} certificate issued on ${record.issueDate}.`);
      }
      if (record.certificateNumber !== null && tx.records.numberTaken(certification.id, record.certificateNumber)) {
        throw new ConflictError(`Certificate number ${record.certificateNumber} is already recorded for ${certification.code}.`);
      }

      tx.records.add(record);
      history.push(record);
      RecordHistory.settle(
        history.filter((r) => r.certificationId === certification.id),
        today,
        tx.now,
      );
      tx.save();
      refresh(
        tx,
        employee,
        history.map((r) => r.snapshot),
      );
      return toDto(tx, record);
    });
  }

  revoke(actor: string, id: number, input: unknown): Promise<RecordDto> {
    const request = parse(revokeRecordRequest, input);
    return this.#uow.write(actor, (tx) => {
      const record = found(tx.records.get(id), RecordEntity, id);
      record.revoke(tx.actor, request.reason, tx.now);
      const employee = found(tx.employees.get(record.employeeId), EmployeeEntity, record.employeeId);
      const history = tx.records.ofEmployee(record.employeeId);
      RecordHistory.settle(
        history.filter((r) => r.certificationId === record.certificationId),
        dateOf(tx.now),
        tx.now,
      );
      refresh(
        tx,
        employee,
        history.map((r) => r.snapshot),
      );
      return toDto(tx, record);
    });
  }
}
