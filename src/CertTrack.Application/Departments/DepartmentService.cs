using CertTrack.Application.Abstractions;
using CertTrack.Application.Common;
using CertTrack.Domain.Departments;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Application.Departments;

public sealed record DepartmentDto(int Id, string Code, string Name, DateTimeOffset CreatedAt)
{
    public static DepartmentDto From(Department department) => new(department.Id, department.Code, department.Name, department.CreatedAt);
}

public sealed record CreateDepartmentRequest(string? Code, string? Name);

public sealed record RenameDepartmentRequest(string? Name);

public sealed record DepartmentQuery(string? Search = null, int? Page = null, int? PageSize = null) : IPagedQuery;

public sealed class DepartmentService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateDepartmentRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", Department.CodeMaxLength)
        .Required(request.Name, "name", Department.NameMaxLength)
        .Build();

    public static ValidationResult Validate(RenameDepartmentRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", Department.NameMaxLength)
        .Build();

    public static ValidationResult Validate(DepartmentQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Paging(query)
        .Build();

    public async Task<PagedResult<DepartmentDto>> ListAsync(DepartmentQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var departments = db.Departments.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            departments = departments.Where(d =>
                EF.Functions.Like(d.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(d.Name, pattern, SearchPattern.EscapeCharacter));
        }

        return await departments.OrderBy(d => d.Code).ToPagedResultAsync(query, DepartmentDto.From, cancellationToken);
    }

    public async Task<DepartmentDto> GetAsync(int id, CancellationToken cancellationToken) =>
        DepartmentDto.From(await db.Departments.AsNoTracking().FindRequiredAsync(id, Department.EntityName, cancellationToken));

    public async Task<DepartmentDto> CreateAsync(CreateDepartmentRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var department = new Department(request.Code!, request.Name!, timeProvider.GetUtcNow());
        if (await db.Departments.AnyAsync(d => d.Code == department.Code, cancellationToken))
        {
            throw new ConflictException($"Department code {department.Code} is already in use.");
        }

        db.Departments.Add(department);
        await db.SaveChangesAsync(cancellationToken);
        return DepartmentDto.From(department);
    }

    public async Task<DepartmentDto> RenameAsync(int id, RenameDepartmentRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var department = await db.Departments.FindRequiredAsync(id, Department.EntityName, cancellationToken);
        department.Rename(request.Name!);
        await db.SaveChangesAsync(cancellationToken);
        return DepartmentDto.From(department);
    }
}
