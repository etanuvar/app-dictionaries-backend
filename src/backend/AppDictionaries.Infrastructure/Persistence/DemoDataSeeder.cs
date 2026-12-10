using AppDictionaries.Domain.ApiTokens;
using AppDictionaries.Domain.Dictionaries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AppDictionaries.Infrastructure.Persistence;

/// <summary>Przykładowe dane dla trybu bez bazy (InMemory) – żeby od razu było co oglądać w UI.</summary>
public static class DemoDataSeeder
{
    public static readonly Guid DemoApplicationId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid DemoProcessId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    /// <param name="ownerUserId">Właściciel słowników demo (np. <c>sub</c> użytkownika deweloperskiego).</param>
    public static async Task SeedAsync(DictionariesDbContext db, string ownerUserId, TimeProvider clock, ILogger logger, CancellationToken cancellationToken = default)
    {
        if (await db.Dictionaries.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = clock.GetUtcNow();

        var countries = Dictionary.Create("Countries", "Kraje", "Słownik globalny", DictionaryScope.Global, DictionarySourceType.Manual, ownerUserId, now);
        countries.UpsertEntry(null, new EntryData("PL", "Polska", SortOrder: 1), ownerUserId, now);
        countries.UpsertEntry(null, new EntryData("DE", "Niemcy", SortOrder: 2), ownerUserId, now);
        countries.Publish(null, "Dane demo", null, ownerUserId, now);

        var (token, plain) = ApiToken.Generate(DemoApplicationId, "Aplikacja demo", ownerUserId, now);

        var projects = Dictionary.Create("Projects", "Projekty", null, DictionaryScope.Create(DemoApplicationId, null), DictionarySourceType.Manual, ownerUserId, now);
        var p1 = projects.UpsertEntry(null, new EntryData("P-001", "Migracja CRM"), ownerUserId, now);
        var p2 = projects.UpsertEntry(null, new EntryData("P-002", "Nowy portal"), ownerUserId, now);
        projects.Publish(null, "Dane demo", null, ownerUserId, now);
        projects.GrantTokenAccess(token.Id, ApiTokenRights.ReadPublished, ownerUserId, now);

        var tasks = Dictionary.Create("Tasks", "Zadania", null, DictionaryScope.Create(DemoApplicationId, DemoProcessId), DictionarySourceType.Manual, ownerUserId, now);
        tasks.SetParent(projects, ownerUserId, now);
        tasks.UpsertEntry(null, new EntryData("T-1", "Analiza", ParentEntryKey: p1), ownerUserId, now);
        tasks.UpsertEntry(null, new EntryData("T-2", "Wdrożenie", ParentEntryKey: p1), ownerUserId, now);
        tasks.UpsertEntry(null, new EntryData("T-3", "Projekt UX", ParentEntryKey: p2), ownerUserId, now);
        tasks.Publish(null, "Dane demo", new HashSet<Guid> { p1, p2 }, ownerUserId, now);
        tasks.GrantTokenAccess(token.Id, ApiTokenRights.All, ownerUserId, now);
        tasks.UpsertEntry(null, new EntryData("T-4", "Testy", ParentEntryKey: p2), ownerUserId, now); // draft

        db.ApiTokens.Add(token);
        db.Dictionaries.AddRange(countries, projects, tasks);
        await db.SaveChangesAsync(cancellationToken);

        // Wyłącznie tryb deweloperski bez bazy – token demo do wywołań REST (X-Api-Key).
        logger.LogWarning("Demo data seeded. Demo API token for application {ApplicationId}: {Token}", DemoApplicationId, plain);
    }
}
