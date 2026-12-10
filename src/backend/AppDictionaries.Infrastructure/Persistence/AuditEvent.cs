namespace AppDictionaries.Infrastructure.Persistence;

/// <summary>Wiersz tabeli audytowej (append-only). Źródło historii zmian słownika.</summary>
public sealed class AuditEvent
{
    public long Id { get; set; }
    public Guid EventId { get; set; }
    public string AggregateType { get; set; } = default!;
    public Guid AggregateId { get; set; }
    public string EventType { get; set; } = default!;
    public int EventSchemaVersion { get; set; } = 1;
    public string? DictionaryVersion { get; set; }
    public string Payload { get; set; } = default!;
    public DateTimeOffset OccurredAt { get; set; }
    public string UserId { get; set; } = default!;
    public string? UserName { get; set; }
    public string? CorrelationId { get; set; }
}
