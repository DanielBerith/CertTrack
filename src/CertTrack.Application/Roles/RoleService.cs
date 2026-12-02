using CertTrack.Application.Abstractions;
using CertTrack.Application.Common;
using CertTrack.Application.Compliance;
using CertTrack.Domain.Certifications;
using CertTrack.Domain.Common;
using CertTrack.Domain.Roles;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Application.Roles;

public sealed record RoleRequirementDto(int CertificationId, string Code, string Name, int? ValidityMonths, DateOnly RequiredSince);

public sealed record RoleDto(
    int Id,
    string Code,
    string Name,
    string? Description,
    IReadOnlyList<RoleRequirementDto> Requirements,
    int EmployeeCount,
    DateTimeOffset CreatedAt);

public sealed record CreateRoleRequest(string? Code, string? Name, string? Description, IReadOnlyList<int>? CertificationIds);

public sealed record UpdateRoleRequest(string? Name, string? Description);

public sealed record AddRequirementRequest(int? CertificationId);

public sealed record RoleQuery(string? Search = null, int? CertificationId = null, int? Page = null, int? PageSize = null) : IPagedQuery;

public sealed class RoleService(IAppDbContext db, ComplianceAssessor assessor, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateRoleRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", Role.CodeMaxLength)
        .Required(request.Name, "name", Role.NameMaxLength)
        .Optional(request.Description, "description", Role.DescriptionMaxLength)
        .Ids(request.CertificationIds, "certificationIds", Role.MaxRequirements)
        .Build();

    public static ValidationResult Validate(UpdateRoleRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", Role.NameMaxLength)
        .Optional(request.Description, "description", Role.DescriptionMaxLength)
        .Build();

    public static ValidationResult Validate(AddRequirementRequest request) => new ValidationBuilder()
        .Id(request.CertificationId, "certificationId")
        .Build();

    public static ValidationResult Validate(RoleQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Id(query.CertificationId, "certificationId", required: false)
        .Paging(query)
        .Build();

    public async Task<PagedResult<RoleDto>> ListAsync(RoleQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var roles = db.Roles.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            roles = roles.Where(r =>
                EF.Functions.Like(r.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(r.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.CertificationId is { } certificationId)
        {
            roles = roles.Where(r => r.Requirements.Any(q => q.CertificationId == certificationId));
        }

        var page = await roles.OrderBy(r => r.Code).ToPagedResultAsync(query, cancellationToken);
        var dtos = await ToDtosAsync(page.Items, cancellationToken);
        return new PagedResult<RoleDto>(dtos, page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<RoleDto> GetAsync(int id, CancellationToken cancellationToken) =>
        await ToDtoAsync(await db.Roles.AsNoTracking().FindRequiredAsync(id, Role.EntityName, cancellationToken), cancellationToken);

    public async Task<RoleDto> CreateAsync(CreateRoleRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var role = new Role(request.Code!, request.Name!, request.Description, timeProvider.GetUtcNow());
        if (await db.Roles.AnyAsync(r => r.Code == role.Code, cancellationToken))
        {
            throw new ConflictException($"Role code {role.Code} is already in use.");
        }

        foreach (var certificationId in request.CertificationIds ?? [])
        {
            var certification = await db.Certifications.AsNoTracking().FindRequiredAsync(certificationId, Certification.EntityName, cancellationToken);
            role.Require(certification, timeProvider.Today());
        }

        db.Roles.Add(role);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(role, cancellationToken);
    }

    public async Task<RoleDto> UpdateAsync(int id, UpdateRoleRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var role = await db.Roles.FindRequiredAsync(id, Role.EntityName, cancellationToken);
        role.Update(request.Name!, request.Description);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(role, cancellationToken);
    }

    public async Task DeleteAsync(int id, CancellationToken cancellationToken)
    {
        var role = await db.Roles.FindRequiredAsync(id, Role.EntityName, cancellationToken);
        var holders = await HoldersAsync(id, cancellationToken);
        if (holders > 0)
        {
            throw new BusinessRuleException("role_in_use", $"Role {role.Code} is held by {holders} employee(s) and cannot be deleted.");
        }

        db.Roles.Remove(role);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Adds a required certification; everyone in the role is reassessed against it straight away.</summary>
    public async Task<RoleDto> AddRequirementAsync(int id, AddRequirementRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var role = await db.Roles.FindRequiredAsync(id, Role.EntityName, cancellationToken);
        var certification = await db.Certifications.AsNoTracking().FindRequiredAsync(request.CertificationId!.Value, Certification.EntityName, cancellationToken);
        role.Require(certification, timeProvider.Today());
        await db.SaveChangesAsync(cancellationToken);
        await assessor.ReassessRolesAsync([id], cancellationToken);
        return await ToDtoAsync(role, cancellationToken);
    }

    public async Task<RoleDto> RemoveRequirementAsync(int id, int certificationId, CancellationToken cancellationToken)
    {
        var role = await db.Roles.FindRequiredAsync(id, Role.EntityName, cancellationToken);
        role.RemoveRequirement(certificationId);
        await db.SaveChangesAsync(cancellationToken);
        await assessor.ReassessRolesAsync([id], cancellationToken);
        return await ToDtoAsync(role, cancellationToken);
    }

    private Task<int> HoldersAsync(int roleId, CancellationToken cancellationToken) =>
        db.Employees.CountAsync(e => e.Roles.Any(r => r.RoleId == roleId), cancellationToken);

    private async Task<RoleDto> ToDtoAsync(Role role, CancellationToken cancellationToken) =>
        (await ToDtosAsync([role], cancellationToken))[0];

    private async Task<List<RoleDto>> ToDtosAsync(IReadOnlyList<Role> roles, CancellationToken cancellationToken)
    {
        var roleIds = roles.Select(r => r.Id).ToList();
        var certificationIds = roles.SelectMany(r => r.RequiredCertificationIds).Distinct().ToList();
        var certifications = await db.Certifications.AsNoTracking()
            .Where(c => certificationIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var holders = await db.Employees.AsNoTracking()
            .SelectMany(e => e.Roles)
            .Where(r => roleIds.Contains(r.RoleId))
            .GroupBy(r => r.RoleId)
            .Select(g => new { RoleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.RoleId, g => g.Count, cancellationToken);

        return roles.Select(role => new RoleDto(
            role.Id,
            role.Code,
            role.Name,
            role.Description,
            role.Requirements
                .Select(q => certifications[q.CertificationId])
                .OrderBy(c => c.Code, StringComparer.Ordinal)
                .Select(c => new RoleRequirementDto(c.Id, c.Code, c.Name, c.ValidityMonths, role.Requirements.First(q => q.CertificationId == c.Id).RequiredSince))
                .ToList(),
            holders.GetValueOrDefault(role.Id),
            role.CreatedAt)).ToList();
    }
}
