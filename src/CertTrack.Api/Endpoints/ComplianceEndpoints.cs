using CertTrack.Application.Compliance;

namespace CertTrack.Api.Endpoints;

public static class ComplianceEndpoints
{
    public static IEndpointRouteBuilder MapComplianceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/compliance").WithTags("Compliance");

        group.MapGet("/report", ([AsParameters] ReportQuery query, ComplianceService service, CancellationToken ct) =>
            service.ReportAsync(query, ct));

        group.MapGet("/gaps", ([AsParameters] GapQuery query, ComplianceService service, CancellationToken ct) =>
            service.GapsAsync(query, ct));

        group.MapPost("/runs", async (ComplianceRunService service, CancellationToken ct) =>
        {
            var run = await service.RunAsync(ct);
            return TypedResults.Created($"/api/compliance/runs/{run.Id}", run);
        });

        group.MapGet("/runs", ([AsParameters] ComplianceRunQuery query, ComplianceRunService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/runs/{id:int}", (int id, ComplianceRunService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        return app;
    }
}
