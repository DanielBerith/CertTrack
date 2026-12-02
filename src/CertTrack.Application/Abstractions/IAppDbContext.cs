using CertTrack.Domain.Auditing;
using CertTrack.Domain.Certifications;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Departments;
using CertTrack.Domain.Employees;
using CertTrack.Domain.Records;
using CertTrack.Domain.Roles;
using Microsoft.EntityFrameworkCore;

namespace CertTrack.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Department> Departments { get; }

    DbSet<Certification> Certifications { get; }

    DbSet<Role> Roles { get; }

    DbSet<Employee> Employees { get; }

    DbSet<CertificationRecord> Records { get; }

    DbSet<ComplianceRun> ComplianceRuns { get; }

    DbSet<AuditEntry> AuditEntries { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
