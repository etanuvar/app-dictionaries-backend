using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace AppDictionaries.Application.Abstractions;

// Marker interfaces – CQRS bez MediatR.
public interface ICommand<TResult>;

public interface IQuery<TResult>;

public interface ICommandHandler<in TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken);
}

public interface IQueryHandler<in TQuery, TResult>
    where TQuery : IQuery<TResult>
{
    Task<TResult> HandleAsync(TQuery query, CancellationToken cancellationToken);
}

/// <summary>Prosty dispatcher: rozwiązuje (udekorowany) handler z kontenera DI.</summary>
public interface IDispatcher
{
    Task<Result<TResult>> SendAsync<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default);

    Task<TResult> QueryAsync<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default);
}

public sealed class Dispatcher(IServiceProvider serviceProvider) : IDispatcher
{
    private static readonly ConcurrentDictionary<Type, object> CommandInvokers = new();
    private static readonly ConcurrentDictionary<Type, object> QueryInvokers = new();

    public Task<Result<TResult>> SendAsync<TResult>(ICommand<TResult> command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var invoker = (CommandInvoker<TResult>)CommandInvokers.GetOrAdd(
            command.GetType(),
            static t => Activator.CreateInstance(typeof(CommandInvoker<,>).MakeGenericType(t, typeof(TResult)))!);
        return invoker.InvokeAsync(command, serviceProvider, cancellationToken);
    }

    public Task<TResult> QueryAsync<TResult>(IQuery<TResult> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var invoker = (QueryInvoker<TResult>)QueryInvokers.GetOrAdd(
            query.GetType(),
            static t => Activator.CreateInstance(typeof(QueryInvoker<,>).MakeGenericType(t, typeof(TResult)))!);
        return invoker.InvokeAsync(query, serviceProvider, cancellationToken);
    }

    private abstract class CommandInvoker<TResult>
    {
        public abstract Task<Result<TResult>> InvokeAsync(ICommand<TResult> command, IServiceProvider sp, CancellationToken ct);
    }

    private sealed class CommandInvoker<TCommand, TResult> : CommandInvoker<TResult>
        where TCommand : ICommand<TResult>
    {
        public override Task<Result<TResult>> InvokeAsync(ICommand<TResult> command, IServiceProvider sp, CancellationToken ct) =>
            sp.GetRequiredService<ICommandHandler<TCommand, TResult>>().HandleAsync((TCommand)command, ct);
    }

    private abstract class QueryInvoker<TResult>
    {
        public abstract Task<TResult> InvokeAsync(IQuery<TResult> query, IServiceProvider sp, CancellationToken ct);
    }

    private sealed class QueryInvoker<TQuery, TResult> : QueryInvoker<TResult>
        where TQuery : IQuery<TResult>
    {
        public override Task<TResult> InvokeAsync(IQuery<TResult> query, IServiceProvider sp, CancellationToken ct) =>
            sp.GetRequiredService<IQueryHandler<TQuery, TResult>>().HandleAsync((TQuery)query, ct);
    }
}
