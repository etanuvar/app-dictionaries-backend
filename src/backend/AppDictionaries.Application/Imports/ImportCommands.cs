using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Dictionaries;
using AppDictionaries.Domain.Dictionaries;
using AppDictionaries.Domain.Imports;

namespace AppDictionaries.Application.Imports;

public sealed record ConfigureImportSourceCommand(
    Guid DictionaryId,
    string ProviderType,
    string ConfigurationJson,
    string MappingJson,
    string CronExpression,
    ImportPublishMode PublishMode,
    bool IsEnabled) : ICommand<Guid>;

public sealed class ConfigureImportSourceHandler(
    IDictionaryRepository dictionaries,
    IImportSourceRepository sources,
    IEnumerable<IDictionaryImportProvider> providers,
    IImportScheduler scheduler,
    IPermissionServiceClient permissionService,
    ICurrentUser user,
    TimeProvider clock) : ICommandHandler<ConfigureImportSourceCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(ConfigureImportSourceCommand command, CancellationToken cancellationToken)
    {
        var loaded = await dictionaries.LoadAuthorizedAsync(command.DictionaryId, user, DictionaryRights.EditMetadata, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        if (loaded.Value.SourceType != DictionarySourceType.Imported)
        {
            return Error.Validation("import.not_imported_dictionary", "Źródło importu można skonfigurować tylko dla słownika importowanego.");
        }

        // Konfiguracja importu wymaga roli administratora modułu (w mikroserwisie uprawnień).
        if (!await permissionService.IsAdministratorAsync(loaded.Value.ParentModuleId, cancellationToken))
        {
            return Error.Forbidden("Konfiguracja importu wymaga uprawnień administratora aplikacji w mikroserwisie uprawnień.");
        }

        if (!providers.Any(p => string.Equals(p.ProviderType, command.ProviderType, StringComparison.OrdinalIgnoreCase)))
        {
            return Error.Validation("import.provider_unknown", $"Nieznany provider importu '{command.ProviderType}'.");
        }

        var now = clock.GetUtcNow();
        var source = await sources.GetByDictionaryAsync(command.DictionaryId, cancellationToken);
        if (source is null)
        {
            source = ImportSource.Create(
                command.DictionaryId, command.ProviderType, command.ConfigurationJson, command.MappingJson,
                command.CronExpression, command.PublishMode, command.IsEnabled, now);
            sources.Add(source);
        }
        else
        {
            source.Configure(
                command.ProviderType, command.ConfigurationJson, command.MappingJson,
                command.CronExpression, command.PublishMode, command.IsEnabled, now);
        }

        try
        {
            if (source.IsEnabled)
            {
                scheduler.Schedule(source.Id, source.CronExpression);
            }
            else
            {
                scheduler.Unschedule(source.Id);
            }
        }
        catch (ArgumentException ex)
        {
            return Error.Validation("import.cron_invalid", $"Niepoprawne wyrażenie CRON: {ex.Message}");
        }

        return source.Id;
    }
}

public sealed record RunImportNowCommand(Guid ImportSourceId) : ICommand<Unit>;

public sealed class RunImportNowHandler(
    IDictionaryRepository dictionaries,
    IImportSourceRepository sources,
    IImportScheduler scheduler,
    ICurrentUser user) : ICommandHandler<RunImportNowCommand, Unit>
{
    public async Task<Result<Unit>> HandleAsync(RunImportNowCommand command, CancellationToken cancellationToken)
    {
        var source = await sources.GetAsync(command.ImportSourceId, cancellationToken);
        if (source is null)
        {
            return Error.NotFound("import.not_found", "Źródło importu nie istnieje.");
        }

        var loaded = await dictionaries.LoadAuthorizedAsync(source.DictionaryId, user, DictionaryRights.EditMetadata, cancellationToken);
        if (!loaded.IsSuccess)
        {
            return loaded.Error!;
        }

        scheduler.TriggerNow(source.Id);
        return Unit.Value;
    }
}
