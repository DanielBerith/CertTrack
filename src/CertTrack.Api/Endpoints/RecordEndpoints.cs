using CertTrack.Application.Records;

namespace CertTrack.Api.Endpoints;

public static class RecordEndpoints
{
    public static IEndpointRouteBuilder MapRecordEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/records").WithTags("Certification records");

        group.MapGet("/", ([AsParameters] RecordQuery query, RecordService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        group.MapGet("/{id:int}", (int id, RecordService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        group.MapPost("/", async (CreateRecordRequest request, RecordService service, CancellationToken ct) =>
        {
            var record = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/records/{record.Id}", record);
        });

        group.MapPost("/{id:int}/revoke", (int id, RevokeRecordRequest request, RecordService service, CancellationToken ct) =>
            service.RevokeAsync(id, request, ct));

        return app;
    }
}
