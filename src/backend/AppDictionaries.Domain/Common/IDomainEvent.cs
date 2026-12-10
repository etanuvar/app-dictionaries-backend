namespace AppDictionaries.Domain.Common;

/// <summary>Zdarzenie domenowe. Zapisywane do tabeli audytowej w tej samej transakcji co zmiana stanu.</summary>
public interface IDomainEvent
{
    Guid AggregateId { get; }
    DateTimeOffset OccurredAt { get; }
}

public abstract record DomainEvent(Guid AggregateId, DateTimeOffset OccurredAt) : IDomainEvent;
