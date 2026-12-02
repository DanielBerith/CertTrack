import { z } from "zod";
import { Certification } from "../../domain/certifications/certification.js";
import { ConflictError } from "../common/errors.js";
import { mapPage, type Paged } from "../common/paging.js";
import { code, object, optionalNumber, pagingShape, parse, query, text } from "../common/validation.js";
import { reassessRoles } from "../compliance/assessor.js";
import { found, type AppUnitOfWork } from "../repositories.js";

export const CertificationEntity = "Certification";

const details = {
  name: text(Certification.NameMaxLength),
  validityMonths: optionalNumber({ integer: true, between: [1, Certification.MaxValidityMonths] }),
  renewalWindowDays: optionalNumber({ integer: true, between: [0, Certification.MaxRenewalWindowDays] }),
};

export const createCertificationRequest = object({ code: code(Certification.CodeMaxLength), ...details });
export const updateCertificationRequest = object(details);
export const certificationQuery = z.object({ search: query.text(), isActive: query.boolean(), expires: query.boolean(), ...pagingShape });

export interface CertificationDto {
  id: number;
  code: string;
  name: string;
  validityMonths: number | null;
  renewalWindowDays: number;
  isActive: boolean;
  requiredByRoles: number;
  createdAt: Date;
}

function toDto(certification: Certification, requiredByRoles: number): CertificationDto {
  return {
    id: certification.id,
    code: certification.code,
    name: certification.name,
    validityMonths: certification.validityMonths,
    renewalWindowDays: certification.renewalWindowDays,
    isActive: certification.isActive,
    requiredByRoles,
    createdAt: certification.createdAt,
  };
}

export class CertificationService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<CertificationDto> {
    const filter = parse(certificationQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.certifications.list(filter);
      const counts = tx.roles.requiringCounts(page.items.map((c) => c.id));
      return mapPage(page, (c) => toDto(c, counts.get(c.id) ?? 0));
    });
  }

  get(id: number): CertificationDto {
    return this.#uow.read((tx) => toDto(found(tx.certifications.get(id), CertificationEntity, id), tx.roles.requiring(id).length));
  }

  create(actor: string, input: unknown): Promise<CertificationDto> {
    const request = parse(createCertificationRequest, input);
    return this.#uow.write(actor, (tx) => {
      const window = request.renewalWindowDays ?? Certification.defaultRenewalWindowFor(request.validityMonths);
      const certification = Certification.create(request.code, request.name, request.validityMonths, window, tx.now);
      if (tx.certifications.codeTaken(certification.code)) {
        throw new ConflictError(`Certification code ${certification.code} is already in use.`);
      }
      tx.certifications.add(certification);
      tx.save();
      return toDto(certification, 0);
    });
  }

  /** A new renewal window changes who counts as expiring soon, so everyone who needs the certification is reassessed. */
  update(actor: string, id: number, input: unknown): Promise<CertificationDto> {
    const request = parse(updateCertificationRequest, input);
    return this.#uow.write(actor, (tx) => {
      const certification = found(tx.certifications.get(id), CertificationEntity, id);
      certification.update(request.name, request.validityMonths, request.renewalWindowDays ?? certification.renewalWindowDays);
      const roleIds = tx.roles.requiring(id);
      reassessRoles(tx, roleIds);
      return toDto(certification, roleIds.length);
    });
  }

  retire(actor: string, id: number): Promise<CertificationDto> {
    return this.#uow.write(actor, (tx) => {
      const certification = found(tx.certifications.get(id), CertificationEntity, id);
      certification.retire(tx.roles.requiring(id).length);
      return toDto(certification, 0);
    });
  }

  reinstate(actor: string, id: number): Promise<CertificationDto> {
    return this.#uow.write(actor, (tx) => {
      const certification = found(tx.certifications.get(id), CertificationEntity, id);
      certification.reinstate();
      return toDto(certification, tx.roles.requiring(id).length);
    });
  }
}
