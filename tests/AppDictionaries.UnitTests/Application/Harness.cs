using AppDictionaries.Application;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Imports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AppDictionaries.UnitTests.Application;

/// <summary>Kontener DI z prawdziwą rejestracją Application (dispatcher + dekoratory) i fałszywymi portami.</summary>
internal sealed class Harness : IAsyncDisposable
{
    private readonly ServiceProvider _root;
    private readonly AsyncServiceScope _scope;

    public Harness()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddApplication();
        services.AddSingleton<TimeProvider>(new FakeClock());
        services.AddSingleton<ICurrentUser>(User);
        services.AddSingleton<IUnitOfWork>(UnitOfWork);
        services.AddSingleton<IDictionaryRepository>(Dictionaries);
        services.AddSingleton<IImportSourceRepository>(Sources);
        services.AddSingleton<IApiTokenRepository>(Tokens);
        services.AddSingleton<IImportScheduler>(Scheduler);
        services.AddSingleton<IPermissionServiceClient>(Permissions);
        services.AddSingleton<IDictionaryImportProvider>(Provider);
        services.AddSingleton<IImportSourcePreview>(Preview);
        _root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        _scope = _root.CreateAsyncScope();
    }

    public FakeUser User { get; } = new();
    public FakeUnitOfWork UnitOfWork { get; } = new();
    public InMemoryDictionaryRepository Dictionaries { get; } = new();
    public InMemoryImportSourceRepository Sources { get; } = new();
    public InMemoryApiTokenRepository Tokens { get; } = new();
    public FakeImportScheduler Scheduler { get; } = new();
    public FakePermissionService Permissions { get; } = new();
    public FakeImportProvider Provider { get; } = new();
    public FakeImportSourcePreview Preview { get; } = new();

    public IServiceProvider Services => _scope.ServiceProvider;
    public IDispatcher Dispatcher => Services.GetRequiredService<IDispatcher>();

    public Task<Result<T>> Send<T>(ICommand<T> command) => Dispatcher.SendAsync(command);

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _root.DisposeAsync();
    }
}
