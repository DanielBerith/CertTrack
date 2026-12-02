import type { FastifyInstance } from "fastify";
import type { Services } from "../../application/services.js";
import { actorOf, created, idParam } from "../http.js";

export function departmentRoutes(app: FastifyInstance, { departments }: Services): void {
  const base = "/api/departments";
  app.get(base, async (request) => departments.list(request.query));
  app.get(`${base}/:id`, async (request) => departments.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await departments.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => departments.rename(actorOf(request), idParam(request), request.body));
}

export function certificationRoutes(app: FastifyInstance, { certifications }: Services): void {
  const base = "/api/certifications";
  app.get(base, async (request) => certifications.list(request.query));
  app.get(`${base}/:id`, async (request) => certifications.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await certifications.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => certifications.update(actorOf(request), idParam(request), request.body));
  app.post(`${base}/:id/retire`, async (request) => certifications.retire(actorOf(request), idParam(request)));
  app.post(`${base}/:id/reinstate`, async (request) => certifications.reinstate(actorOf(request), idParam(request)));
}

export function roleRoutes(app: FastifyInstance, { roles }: Services): void {
  const base = "/api/roles";
  app.get(base, async (request) => roles.list(request.query));
  app.get(`${base}/:id`, async (request) => roles.get(idParam(request)));
  app.post(base, async (request, reply) => created(reply, base, await roles.create(actorOf(request), request.body)));
  app.put(`${base}/:id`, async (request) => roles.update(actorOf(request), idParam(request), request.body));
  app.delete(`${base}/:id`, async (request, reply) => {
    await roles.delete(actorOf(request), idParam(request));
    return reply.code(204).send();
  });
  app.post(`${base}/:id/requirements`, async (request) => roles.addRequirement(actorOf(request), idParam(request), request.body));
  app.delete(`${base}/:id/requirements/:certificationId`, async (request) =>
    roles.removeRequirement(actorOf(request), idParam(request), idParam(request, "certificationId")),
  );
}
