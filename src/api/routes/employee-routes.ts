import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function employeeRoutes(app: FastifyInstance, { employees, compliance }: Services): void {
  const base = "/api/employees";
  app.get(base, async (request) => employees.list(request.query));
  app.get(`${base}/:id`, async (request) => employees.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await employees.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => employees.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/roles`, async (request) => employees.assignRole(actorOf(request), idParam(request), request.body));
  app.delete(`${base}/:id/roles/:roleId`, async (request) => employees.removeRole(actorOf(request), idParam(request), idParam(request, "roleId")));
  app.post(`${base}/:id/deactivate`, async (request) => employees.deactivate(actorOf(request), idParam(request)));
  app.post(`${base}/:id/activate`, async (request) => employees.activate(actorOf(request), idParam(request)));
  app.get(`${base}/:id/compliance`, async (request) => compliance.employee(idParam(request), request.query));
}

export function recordRoutes(app: FastifyInstance, { records }: Services): void {
  const base = "/api/records";
  app.get(base, async (request) => records.list(request.query));
  app.get(`${base}/:id`, async (request) => records.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await records.create(actorOf(request), request.body)));
  app.post(`${base}/:id/revoke`, async (request) => records.revoke(actorOf(request), idParam(request), request.body));
}

export function complianceRoutes(app: FastifyInstance, { compliance, runs }: Services): void {
  const base = "/api/compliance";
  app.get(`${base}/report`, async (request) => compliance.report(request.query));
  app.get(`${base}/gaps`, async (request) => compliance.gaps(request.query));
  app.post(`${base}/runs`, async (request, reply) => created(reply, `${base}/runs`, await runs.run(actorOf(request))));
  app.get(`${base}/runs`, async (request) => runs.list(request.query));
  app.get(`${base}/runs/:id`, async (request) => runs.get(idParam(request)));
}
