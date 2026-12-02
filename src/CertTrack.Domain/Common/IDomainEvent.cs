namespace CertTrack.Domain.Common;

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
