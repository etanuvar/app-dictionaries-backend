using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Common;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;
using Microsoft.EntityFrameworkCore;

namespace AppDictionaries.Infrastructure.Persistence;

public sealed class DictionariesDbContext(
    DbContextOptions<DictionariesDbContext> options,
    ICurrentUser currentUser,
    AppDictionaries.Infrastructure.Imports.ImportConfigurationProtector? importConfigurationProtector = null)
    : DbContext(options), IUnitOfWork
{
    private readonly AppDictionaries.Infrastructure.Imports.ImportConfigurationProtector? _importConfigurationProtector = importConfigurationProtector;

    internal static readonly JsonSerializerOptions AuditJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public DbSet<Dictionary> Dictionaries => Set<Dictionary>();
    public DbSet<DictionaryVersion> DictionaryVersions => Set<DictionaryVersion>();
    public DbSet<DictionaryEntry> DictionaryEntries => Set<DictionaryEntry>();
    public DbSet<DictionaryPermission> DictionaryPermissions => Set<DictionaryPermission>();
    public DbSet<DictionaryTokenGrant> DictionaryTokenGrants => Set<DictionaryTokenGrant>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<ImportSource> ImportSources => Set<ImportSource>();
    public DbSet<ImportRun> ImportRuns => Set<ImportRun>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Skanowanie assembly z wykluczeniem `ImportSourceConfiguration` – ona wymaga wstrzyknięcia ochrony danych.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DictionariesDbContext).Assembly, type => type != typeof(ImportSourceConfiguration));
        modelBuilder.ApplyConfiguration(new ImportSourceConfiguration(_importConfigurationProtector));
    }

    async Task IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("Słownik został w międzyczasie zmieniony przez innego użytkownika. Odśwież dane.", ex);
        }
    }

    /// <summary>Przed zapisem zamienia zdarzenia domenowe agregatów na wiersze <see cref="AuditEvent"/> (ta sama transakcja).</summary>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        AppendAuditEvents();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        AppendAuditEvents();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    private void AppendAuditEvents()
    {
        var aggregates = ChangeTracker.Entries<AggregateRoot>()
            .Select(e => e.Entity)
            .Where(a => a.DomainEvents.Count > 0)
            .ToList();

        var correlationId = Activity.Current?.TraceId.ToString();

        foreach (var aggregate in aggregates)
        {
            foreach (var domainEvent in aggregate.DomainEvents)
            {
                AuditEvents.Add(new AuditEvent
                {
                    EventId = Guid.CreateVersion7(),
                    AggregateType = aggregate.GetType().Name,
                    AggregateId = domainEvent.AggregateId,
                    EventType = domainEvent.GetType().Name,
                    DictionaryVersion = domainEvent is DictionaryVersionPublished p ? p.Version : null,
                    Payload = JsonSerializer.Serialize(domainEvent, domainEvent.GetType(), AuditJson),
                    OccurredAt = domainEvent.OccurredAt,
                    UserId = currentUser.UserId,
                    UserName = currentUser.UserName,
                    CorrelationId = correlationId,
                });
            }

            aggregate.ClearDomainEvents();
        }
    }
}
