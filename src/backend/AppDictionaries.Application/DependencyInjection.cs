using System.Reflection;
using AppDictionaries.Application.Abstractions;
using AppDictionaries.Application.Imports;
using Microsoft.Extensions.DependencyInjection;

namespace AppDictionaries.Application;

public static class DependencyInjection
{
    /// <summary>Dekoratory komend – od najbardziej wewnętrznego do zewnętrznego.</summary>
    private static readonly Type[] CommandDecorators =
    [
        typeof(UnitOfWorkCommandDecorator<,>),
        typeof(ValidationCommandDecorator<,>),
        typeof(LoggingCommandDecorator<,>),
    ];

    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IDispatcher, Dispatcher>();
        services.AddScoped<ImportSyncService>();
        services.AddCommandHandlers(typeof(DependencyInjection).Assembly);
        services.AddQueryHandlers(typeof(DependencyInjection).Assembly);
        services.AddClosedImplementations(typeof(DependencyInjection).Assembly, typeof(IValidator<>));
        return services;
    }

    /// <summary>Rejestruje query handlery z podanego assembly (Infrastructure trzyma stronę odczytu).</summary>
    public static IServiceCollection AddQueryHandlers(this IServiceCollection services, Assembly assembly) =>
        services.AddClosedImplementations(assembly, typeof(IQueryHandler<,>));

    public static IServiceCollection AddCommandHandlers(this IServiceCollection services, Assembly assembly)
    {
        foreach (var (implementation, service) in FindClosedImplementations(assembly, typeof(ICommandHandler<,>)))
        {
            services.AddScoped(implementation);
            var genericArgs = service.GetGenericArguments();
            services.AddScoped(service, sp =>
            {
                var handler = sp.GetRequiredService(implementation);
                foreach (var decorator in CommandDecorators)
                {
                    handler = ActivatorUtilities.CreateInstance(sp, decorator.MakeGenericType(genericArgs), handler);
                }

                return handler;
            });
        }

        return services;
    }

    private static IServiceCollection AddClosedImplementations(this IServiceCollection services, Assembly assembly, Type openInterface)
    {
        foreach (var (implementation, service) in FindClosedImplementations(assembly, openInterface))
        {
            services.AddScoped(service, implementation);
        }

        return services;
    }

    private static IEnumerable<(Type Implementation, Type Service)> FindClosedImplementations(Assembly assembly, Type openInterface) =>
        assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false })
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == openInterface)
                .Select(i => (t, i)));
}
