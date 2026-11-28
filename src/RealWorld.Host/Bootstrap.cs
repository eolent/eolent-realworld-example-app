using System;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Tenants;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RealWorld.Conduit.Application;

namespace RealWorld.Host;

/// <summary>
/// Creates the first moderator from <c>Conduit:Bootstrap:Moderator</c> (Username, Email, Password) while the tenant has no moderator. With several instances starting at once the insert that
/// commits first wins; the others succeed only when the moderator that now exists is the configured one.
/// </summary>
internal static partial class ModeratorBootstrap
{
    public static async Task RunAsync(IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var section = configuration.GetSection("Conduit:Bootstrap:Moderator");
        var username = section["Username"];
        var email = section["Email"];
        var password = section["Password"];
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("RealWorld.Bootstrap");
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            LogSkipped(logger);
            return;
        }

        using var tenant = AmbientTenantContext.Use(tenantId);
        try
        {
            await using var scope = services.CreateAsyncScope();
            var created = await scope.ServiceProvider.GetRequiredService<AccountService>().BootstrapModeratorAsync(username, email, password, cancellationToken).ConfigureAwait(false);
            if (created)
            {
                LogCreated(logger, username);
            }

            return;
        }
#pragma warning disable CA1031 // Any failure is checked against what now exists: another instance may have won the race.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            await using var scope = services.CreateAsyncScope();
            var (any, configured) = await scope.ServiceProvider.GetRequiredService<AccountService>().IsConfiguredModeratorAsync(username, email, cancellationToken).ConfigureAwait(false);
            if (!configured)
            {
                throw new InvalidOperationException(any
                    ? "The first moderator could not be created and the moderator that exists is not the one Conduit:Bootstrap:Moderator names."
                    : "The first moderator could not be created from Conduit:Bootstrap:Moderator (is the username or the e-mail address taken by an account that is not a moderator?).", exception);
            }

            LogLostRace(logger, username);
        }
    }

    [LoggerMessage(EventId = 100, Level = LogLevel.Information, Message = "Conduit:Bootstrap:Moderator is not set: no first moderator is created.")]
    private static partial void LogSkipped(ILogger logger);

    [LoggerMessage(EventId = 101, Level = LogLevel.Information, Message = "The first moderator {Username} was created.")]
    private static partial void LogCreated(ILogger logger, string username);

    [LoggerMessage(EventId = 102, Level = LogLevel.Information, Message = "Another instance created the first moderator {Username} first.")]
    private static partial void LogLostRace(ILogger logger, string username);
}
