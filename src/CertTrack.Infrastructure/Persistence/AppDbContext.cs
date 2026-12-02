using CertTrack.Application.Abstractions;
using CertTrack.Application.Common;
using CertTrack.Domain.Auditing;
using CertTrack.Domain.Certifications;
using CertTrack.Domain.Common;
using CertTrack.Domain.Compliance;
using CertTrack.Domain.Departments;
using CertTrack.Domain.Employees;
using CertTrack.Domain.Records;
using CertTrack.Domain.Roles;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CertTrack.Infrastructure.Persistence;

public sealed class AppDbContext : DbContext, IAppDbContext
{
    private const int SqliteUniqueConstraintFailed = 2067;

    private readonly TimeProvider _timeProvider;
    private readonly ICurrentUser _currentUser;
    private readonly IDomainEventDispatcher _dispatcher;

    public AppDbContext(
        DbContextOptions<AppDbContext> options,
        TimeProvider timeProvider,
        ICurrentUser currentUser,
        IDomainEventDispatcher dispatcher)
        : base(options)
    {
        _timeProvider = timeProvider;
        _currentUser = currentUser;
        _dispatcher = dispatcher;
    }

    public DbSet<Department> Departments => Set<Department>();

    public DbSet<Certification> Certifications => Set<Certification>();

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<Employee> Employees => Set<Employee>();

    public DbSet<CertificationRecord> Records => Set<CertificationRecord>();

    public DbSet<ComplianceRun> ComplianceRuns => Set<ComplianceRun>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    /// <summary>
    /// Saves the changes, writes an audit entry for every inserted, updated or deleted entity in the
    /// same transaction, and then dispatches the domain events raised by the saved aggregates.
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();
        IncrementVersions();
        var pendingAudit = AuditTrail.Capture(ChangeTracker, _currentUser.Name, _timeProvider.GetUtcNow());
        var raisingEvents = ChangeTracker.Entries<AggregateRoot>()
            .Select(e => e.Entity)
            .Where(a => a.HasDomainEvents)
            .ToList();

        int written;
        var succeeded = false;
        var transaction = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            written = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (pendingAudit.Count > 0)
            {
                AuditEntries.AddRange(pendingAudit.Select(p => p.ToAuditEntry()));
                await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            }

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            succeeded = true;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqliteException { SqliteExtendedErrorCode: SqliteUniqueConstraintFailed })
        {
            throw new ConflictException("A record with the same unique value already exists.", exception);
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            if (!succeeded)
            {
                raisingEvents.ForEach(a => a.ClearDomainEvents());
            }
        }

        // Events are built after the commit, so new aggregates carry the ids the database gave them.
        var domainEvents = raisingEvents.SelectMany(a => a.DequeueDomainEvents()).ToList();
        await _dispatcher.DispatchAsync(domainEvents, cancellationToken);
        return written;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        throw new NotSupportedException("Use SaveChangesAsync so that audit entries and domain events are handled.");

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite cannot compare or order DateTimeOffset values; storing them as ticks keeps both working.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        configurationBuilder.Properties<decimal>().HavePrecision(18, 4);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        var aggregateTypes = modelBuilder.Model.GetEntityTypes()
            .Where(t => typeof(AggregateRoot).IsAssignableFrom(t.ClrType))
            .Select(t => t.ClrType)
            .ToList();
        foreach (var type in aggregateTypes)
        {
            modelBuilder.Entity(type).Property(nameof(AggregateRoot.Version)).IsConcurrencyToken();
        }
    }

    /// <summary>
    /// Bumps the version of every changed aggregate, including one whose only change is to its owned items,
    /// so that two requests changing the same aggregate at once cannot both succeed.
    /// </summary>
    private void IncrementVersions()
    {
        var changed = ChangeTracker.Entries<AggregateRoot>()
            .Where(e => e.State == EntityState.Modified)
            .Concat(OwnersOfChangedItems().Where(e => e.State == EntityState.Unchanged))
            .Distinct();
        foreach (var entry in changed)
        {
            var version = entry.Property(a => a.Version);
            version.CurrentValue = version.OriginalValue + 1;
        }
    }

    private IEnumerable<EntityEntry<AggregateRoot>> OwnersOfChangedItems()
    {
        var items = ChangeTracker.Entries()
            .Where(e => e.Metadata.IsOwned() && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();
        foreach (var item in items)
        {
            var ownership = item.Metadata.FindOwnership()!;
            var foreignKey = item.Property(ownership.Properties[0].Name);
            var ownerId = item.State == EntityState.Deleted ? foreignKey.OriginalValue : foreignKey.CurrentValue;
            var owner = ChangeTracker.Entries<AggregateRoot>()
                .FirstOrDefault(e => e.Metadata == ownership.PrincipalEntityType && Equals(e.Entity.Id, ownerId));
            if (owner is not null)
            {
                yield return owner;
            }
        }
    }
}
