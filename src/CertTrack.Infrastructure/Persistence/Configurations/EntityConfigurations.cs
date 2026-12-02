using CertTrack.Domain.Auditing;
using CertTrack.Domain.Certifications;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Departments;
using CertTrack.Domain.Employees;
using CertTrack.Domain.Records;
using CertTrack.Domain.Roles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CertTrack.Infrastructure.Persistence.Configurations;

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("Departments");
        builder.Property(d => d.Code).HasMaxLength(Department.CodeMaxLength).IsRequired();
        builder.Property(d => d.Name).HasMaxLength(Department.NameMaxLength).IsRequired();
        builder.HasIndex(d => d.Code).IsUnique();
    }
}

internal sealed class CertificationConfiguration : IEntityTypeConfiguration<Certification>
{
    public void Configure(EntityTypeBuilder<Certification> builder)
    {
        builder.ToTable("Certifications");
        builder.Property(c => c.Code).HasMaxLength(Certification.CodeMaxLength).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(Certification.NameMaxLength).IsRequired();
        builder.Ignore(c => c.Expires);
        builder.HasIndex(c => c.Code).IsUnique();
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("Roles");
        builder.Property(r => r.Code).HasMaxLength(Role.CodeMaxLength).IsRequired();
        builder.Property(r => r.Name).HasMaxLength(Role.NameMaxLength).IsRequired();
        builder.Property(r => r.Description).HasMaxLength(Role.DescriptionMaxLength);
        builder.Ignore(r => r.RequiredCertificationIds);
        builder.HasIndex(r => r.Code).IsUnique();
        builder.OwnsMany(r => r.Requirements, requirement =>
        {
            requirement.ToTable("RoleRequirements");
            requirement.WithOwner().HasForeignKey("RoleId");
            requirement.Property<int>("Id");
            requirement.HasKey("Id");
            requirement.HasOne<Certification>().WithMany().HasForeignKey(q => q.CertificationId).OnDelete(DeleteBehavior.Restrict);
            requirement.HasIndex("RoleId", nameof(RoleRequirement.CertificationId)).IsUnique();
        });
        builder.Navigation(r => r.Requirements).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("Employees");
        builder.Property(e => e.EmployeeNumber).HasMaxLength(Employee.NumberMaxLength).IsRequired();
        builder.Property(e => e.DisplayName).HasMaxLength(Employee.NameMaxLength).IsRequired();
        builder.Property(e => e.Email).HasMaxLength(Employee.EmailMaxLength).IsRequired();
        builder.Property(e => e.ComplianceStatus).HasConversion<string>().HasMaxLength(20);
        builder.Ignore(e => e.RoleIds);
        builder.HasOne<Department>().WithMany().HasForeignKey(e => e.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.EmployeeNumber).IsUnique();
        builder.HasIndex(e => e.Email).IsUnique();
        builder.HasIndex(e => e.ComplianceStatus);
        builder.OwnsMany(e => e.Roles, role =>
        {
            role.ToTable("EmployeeRoles");
            role.WithOwner().HasForeignKey("EmployeeId");
            role.Property<int>("Id");
            role.HasKey("Id");
            role.HasOne<Role>().WithMany().HasForeignKey(r => r.RoleId).OnDelete(DeleteBehavior.Restrict);
            role.HasIndex("EmployeeId", nameof(EmployeeRole.RoleId)).IsUnique();
        });
        builder.Navigation(e => e.Roles).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class CertificationRecordConfiguration : IEntityTypeConfiguration<CertificationRecord>
{
    public void Configure(EntityTypeBuilder<CertificationRecord> builder)
    {
        builder.ToTable("CertificationRecords");
        builder.HasOne<Employee>().WithMany().HasForeignKey(r => r.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Certification>().WithMany().HasForeignKey(r => r.CertificationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.CertificateNumber).HasMaxLength(CertificationRecord.CertificateNumberMaxLength);
        builder.Property(r => r.RecordedBy).HasMaxLength(CertificationRecord.ActorMaxLength).IsRequired();
        builder.Property(r => r.RevokedBy).HasMaxLength(CertificationRecord.ActorMaxLength);
        builder.Property(r => r.RevocationReason).HasMaxLength(CertificationRecord.ReasonMaxLength);
        builder.Ignore(r => r.AllowedTransitions);
        builder.Ignore(r => r.Snapshot);
        builder.HasIndex(r => new { r.EmployeeId, r.CertificationId });
        builder.HasIndex(r => new { r.Status, r.ValidUntil });
        builder.HasIndex(r => new { r.CertificationId, r.CertificateNumber })
            .IsUnique()
            .HasFilter("CertificateNumber IS NOT NULL");
    }
}

internal sealed class ComplianceRunConfiguration : IEntityTypeConfiguration<ComplianceRun>
{
    public void Configure(EntityTypeBuilder<ComplianceRun> builder)
    {
        builder.ToTable("ComplianceRuns");
        builder.Property(r => r.Trigger).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.RunBy).HasMaxLength(ComplianceRun.RunByMaxLength).IsRequired();
        builder.HasIndex(r => r.RunDate);
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.Property(a => a.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength).IsRequired();
        builder.Property(a => a.EntityId).HasMaxLength(50).IsRequired();
        builder.Property(a => a.Action).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Summary).HasMaxLength(AuditEntry.SummaryMaxLength).IsRequired();
        builder.Property(a => a.Changes).IsRequired();
        builder.Property(a => a.Actor).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.HasIndex(a => new { a.EntityType, a.EntityId });
        builder.HasIndex(a => a.OccurredAt);
    }
}
