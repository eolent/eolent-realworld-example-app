using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Data;
using Eolent.Kernel.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RealWorld.Conduit.Application;

namespace RealWorld.Conduit.Infrastructure;

/// <summary>The kernel's <c>ConflictRetry</c> behind the application's interface: a <see cref="ConcurrencyConflictException"/> runs the use case again in a new scope; an exhausted retry is 503.</summary>
public sealed class KernelConflictRetry : IConflictRetry
{
    private static readonly ConflictRetryOptions Options = new();
    private readonly IServiceScopeFactory _scopes;
    private readonly IDataErrors _errors;

    /// <summary>Creates the helper.</summary>
    public KernelConflictRetry(IServiceScopeFactory scopes, IDataErrors errors)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(errors);
        _scopes = scopes;
        _errors = errors;
    }

    /// <inheritdoc />
    public Task<T> RunAsync<T>(Func<IServiceProvider, CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        return ConflictRetry.RunAsync(
            _scopes,
            async (services, token) =>
            {
                try
                {
                    return await work(services, token).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not ConcurrencyConflictException && _errors.IsConflict(exception))
                {
                    // The kernel retries its own conflict only: a row of a join table deleted by a concurrent change (EF's DbUpdateConcurrencyException) or a serialization failure is the same race.
                    throw new ConcurrencyConflictException("The change lost a race against a concurrent change.", exception);
                }
            },
            Options,
            cancellationToken);
    }
}

/// <summary>Reads the failures of EF Core and PostgreSQL (SQLSTATE) for the use cases.</summary>
public sealed class DataErrors : IDataErrors
{
    /// <inheritdoc />
    public bool IsConflict(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case ConcurrencyConflictException:
                case DbUpdateConcurrencyException:
                    return true;
                case DbException { SqlState: "40001" or "40P01" }:
                    return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public bool IsDuplicate(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is DbException { SqlState: "23505" })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A serialization failure or a deadlock.</summary>
    public static bool IsSerializationFailure(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            if (e is DbException { SqlState: "40001" or "40P01" })
            {
                return true;
            }
        }

        return false;
    }
}
