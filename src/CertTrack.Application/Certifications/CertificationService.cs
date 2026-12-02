using CertTrack.Application.Abstractions;
using CertTrack.Application.Common;
using CertTrack.Application.Compliance;
using CertTrack.Domain.Certifications;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Application.Certifications;

public sealed record CertificationDto(
    int Id,
    string Code,
    string Name,
    int? ValidityMonths,
    int RenewalWindowDays,
    bool IsActive,
    int RequiredByRoles,
    DateTimeOffset CreatedAt);

public sealed record CreateCertificationRequest(string? Code, string? Name, int? ValidityMonths, int? RenewalWindowDays);

public sealed record UpdateCertificationRequest(string? Name, int? ValidityMonths, int? RenewalWindowDays);

public sealed record CertificationQuery(string? Search = null, bool? IsActive = null, bool? Expires = null, int? Page = null, int? PageSize = null) : IPagedQuery;

public sealed class CertificationService(IAppDbContext db, ComplianceAssessor assessor, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateCertificationRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", Certification.CodeMaxLength)
        .Details(request.Name, request.ValidityMonths, request.RenewalWindowDays)
        .Build();

    public static ValidationResult Validate(UpdateCertificationRequest request) => new ValidationBuilder()
        .Details(request.Name, request.ValidityMonths, request.RenewalWindowDays)
        .Build();

    public static ValidationResult Validate(CertificationQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Paging(query)
        .Build();

    public async Task<PagedResult<CertificationDto>> ListAsync(CertificationQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var certifications = db.Certifications.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            certifications = certifications.Where(c =>
                EF.Functions.Like(c.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(c.Name, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.IsActive is { } isActive)
        {
            certifications = certifications.Where(c => c.IsActive == isActive);
        }

        if (query.Expires is { } expires)
        {
            certifications = certifications.Where(c => (c.ValidityMonths != null) == expires);
        }

        var rows = certifications
            .OrderBy(c => c.Code)
            .Select(c => new { Certification = c, Roles = db.Roles.Count(r => r.Requirements.Any(q => q.CertificationId == c.Id)) });
        return await rows.ToPagedResultAsync(query, r => ToDto(r.Certification, r.Roles), cancellationToken);
    }

    public async Task<CertificationDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var certification = await db.Certifications.AsNoTracking().FindRequiredAsync(id, Certification.EntityName, cancellationToken);
        return ToDto(certification, await RequiringRolesAsync(id, cancellationToken));
    }

    public async Task<CertificationDto> CreateAsync(CreateCertificationRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var certification = new Certification(
            request.Code!,
            request.Name!,
            request.ValidityMonths,
            request.RenewalWindowDays ?? Certification.DefaultRenewalWindowFor(request.ValidityMonths),
            timeProvider.GetUtcNow());
        if (await db.Certifications.AnyAsync(c => c.Code == certification.Code, cancellationToken))
        {
            throw new ConflictException($"Certification code {certification.Code} is already in use.");
        }

        db.Certifications.Add(certification);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(certification, 0);
    }

    /// <summary>
    /// Changes the details. A new validity applies to certificates recorded from now on; a new renewal
    /// window changes who counts as expiring soon, so the employees who need the certification are reassessed.
    /// </summary>
    public async Task<CertificationDto> UpdateAsync(int id, UpdateCertificationRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var certification = await db.Certifications.FindRequiredAsync(id, Certification.EntityName, cancellationToken);
        certification.Update(request.Name!, request.ValidityMonths, request.RenewalWindowDays ?? certification.RenewalWindowDays);
        await db.SaveChangesAsync(cancellationToken);
        await assessor.ReassessHoldersOfAsync(id, cancellationToken);
        return ToDto(certification, await RequiringRolesAsync(id, cancellationToken));
    }

    public async Task<CertificationDto> RetireAsync(int id, CancellationToken cancellationToken)
    {
        var certification = await db.Certifications.FindRequiredAsync(id, Certification.EntityName, cancellationToken);
        certification.Retire(await RequiringRolesAsync(id, cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(certification, 0);
    }

    public async Task<CertificationDto> ReinstateAsync(int id, CancellationToken cancellationToken)
    {
        var certification = await db.Certifications.FindRequiredAsync(id, Certification.EntityName, cancellationToken);
        certification.Reinstate();
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(certification, 0);
    }

    private Task<int> RequiringRolesAsync(int certificationId, CancellationToken cancellationToken) =>
        db.Roles.CountAsync(r => r.Requirements.Any(q => q.CertificationId == certificationId), cancellationToken);

    private static CertificationDto ToDto(Certification certification, int requiringRoles) => new(
        certification.Id,
        certification.Code,
        certification.Name,
        certification.ValidityMonths,
        certification.RenewalWindowDays,
        certification.IsActive,
        requiringRoles,
        certification.CreatedAt);
}

internal static class CertificationRules
{
    public static ValidationBuilder Details(this ValidationBuilder builder, string? name, int? validityMonths, int? renewalWindowDays) => builder
        .Required(name, "name", Certification.NameMaxLength)
        .Range(validityMonths, "validityMonths", 1, Certification.MaxValidityMonths)
        .Range(renewalWindowDays, "renewalWindowDays", 0, Certification.MaxRenewalWindowDays);
}
