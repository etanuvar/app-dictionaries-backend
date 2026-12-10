using System.Diagnostics;
using AppDictionaries.Domain.Common;
using Microsoft.Extensions.Logging;

namespace AppDictionaries.Application.Abstractions;

/// <summary>Logowanie czasu wykonania i wyniku komendy.</summary>
public sealed class LoggingCommandDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner,
    ILogger<LoggingCommandDecorator<TCommand, TResult>> logger)
    : ICommandHandler<TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    public async Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var result = await inner.HandleAsync(command, cancellationToken);
        if (result.IsSuccess)
        {
            logger.LogInformation("Command {Command} succeeded in {Elapsed} ms", typeof(TCommand).Name, sw.ElapsedMilliseconds);
        }
        else
        {
            logger.LogWarning("Command {Command} failed with {ErrorCode} in {Elapsed} ms", typeof(TCommand).Name, result.Error!.Code, sw.ElapsedMilliseconds);
        }

        return result;
    }
}

/// <summary>Uruchamia wszystkie <see cref="IValidator{T}"/> dla komendy przed handlerem.</summary>
public sealed class ValidationCommandDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner,
    IEnumerable<IValidator<TCommand>> validators)
    : ICommandHandler<TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    public Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken)
    {
        var error = validators.SelectMany(v => v.Validate(command)).FirstOrDefault();
        return error is null
            ? inner.HandleAsync(command, cancellationToken)
            : Task.FromResult(Result<TResult>.Failure(error));
    }
}

/// <summary>
/// Unit of Work: po sukcesie handlera zapisuje zmiany (stan + zdarzenia audytowe w jednej transakcji).
/// Zamienia wyjątki domenowe i konflikty współbieżności na błędy <see cref="Result{T}"/>.
/// </summary>
public sealed class UnitOfWorkCommandDecorator<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner,
    IUnitOfWork unitOfWork)
    : ICommandHandler<TCommand, TResult>
    where TCommand : ICommand<TResult>
{
    public async Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var result = await inner.HandleAsync(command, cancellationToken);
            if (result.IsSuccess)
            {
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
        catch (DomainException ex)
        {
            var type = ex.Kind switch
            {
                DomainErrorKind.Conflict => ErrorType.Conflict,
                DomainErrorKind.Forbidden => ErrorType.Forbidden,
                _ => ErrorType.Validation,
            };
            return Result<TResult>.Failure(new Error(ex.Code, ex.Message, type));
        }
        catch (ConcurrencyConflictException ex)
        {
            return Result<TResult>.Failure(Error.Conflict("concurrency", ex.Message));
        }
    }
}
