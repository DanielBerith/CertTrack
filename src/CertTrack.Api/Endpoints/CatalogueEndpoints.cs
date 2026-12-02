using CertTrack.Application.Certifications;
using CertTrack.Application.Departments;
using CertTrack.Application.Roles;

namespace CertTrack.Api.Endpoints;

public static class CatalogueEndpoints
{
    public static IEndpointRouteBuilder MapCatalogueEndpoints(this IEndpointRouteBuilder app)
    {
        var departments = app.MapGroup("/api/departments").WithTags("Departments");

        departments.MapGet("/", ([AsParameters] DepartmentQuery query, DepartmentService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        departments.MapGet("/{id:int}", (int id, DepartmentService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        departments.MapPost("/", async (CreateDepartmentRequest request, DepartmentService service, CancellationToken ct) =>
        {
            var department = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/departments/{department.Id}", department);
        });

        departments.MapPut("/{id:int}", (int id, RenameDepartmentRequest request, DepartmentService service, CancellationToken ct) =>
            service.RenameAsync(id, request, ct));

        var certifications = app.MapGroup("/api/certifications").WithTags("Certifications");

        certifications.MapGet("/", ([AsParameters] CertificationQuery query, CertificationService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        certifications.MapGet("/{id:int}", (int id, CertificationService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        certifications.MapPost("/", async (CreateCertificationRequest request, CertificationService service, CancellationToken ct) =>
        {
            var certification = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/certifications/{certification.Id}", certification);
        });

        certifications.MapPut("/{id:int}", (int id, UpdateCertificationRequest request, CertificationService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        certifications.MapPost("/{id:int}/retire", (int id, CertificationService service, CancellationToken ct) =>
            service.RetireAsync(id, ct));

        certifications.MapPost("/{id:int}/reinstate", (int id, CertificationService service, CancellationToken ct) =>
            service.ReinstateAsync(id, ct));

        var roles = app.MapGroup("/api/roles").WithTags("Roles");

        roles.MapGet("/", ([AsParameters] RoleQuery query, RoleService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        roles.MapGet("/{id:int}", (int id, RoleService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        roles.MapPost("/", async (CreateRoleRequest request, RoleService service, CancellationToken ct) =>
        {
            var role = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/roles/{role.Id}", role);
        });

        roles.MapPut("/{id:int}", (int id, UpdateRoleRequest request, RoleService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        roles.MapDelete("/{id:int}", async (int id, RoleService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return TypedResults.NoContent();
        });

        roles.MapPost("/{id:int}/requirements", (int id, AddRequirementRequest request, RoleService service, CancellationToken ct) =>
            service.AddRequirementAsync(id, request, ct));

        roles.MapDelete("/{id:int}/requirements/{certificationId:int}", (int id, int certificationId, RoleService service, CancellationToken ct) =>
            service.RemoveRequirementAsync(id, certificationId, ct));

        return app;
    }
}
