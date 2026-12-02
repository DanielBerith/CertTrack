using System.Collections.Concurrent;
using CertTrack.Application.Abstractions;
using CertTrack.Domain.Common;
using CertTrack.Domain.Compliance;

namespace CertTrack.IntegrationTests.Infrastructure;

/// <summary>Stands in for the future event subscribers and remembers what was dispatched.</summary>
public sealed class RecordingEventHandler :
    IDomainEventHandler<CertificationExpiring>,
    IDomainEventHandler<CertificationExpired>,
    IDomainEventHandler<EmployeeNonCompliant>
{
    private readonly ConcurrentQueue<IDomainEvent> _events = new();

    public IReadOnlyList<T> Received<T>()
        where T : IDomainEvent =>
        _events.OfType<T>().ToList();

    public Task HandleAsync(CertificationExpiring domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(CertificationExpired domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    public Task HandleAsync(EmployeeNonCompliant domainEvent, CancellationToken cancellationToken) => Record(domainEvent);

    private Task Record(IDomainEvent domainEvent)
    {
        _events.Enqueue(domainEvent);
        return Task.CompletedTask;
    }
}
