using System;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Tenants;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RealWorld.Conduit.Application;

namespace RealWorld.Conduit.Api;

/// <summary>The first moderator of the installation (configuration section <c>Conduit:Bootstrap:Moderator</c>: <c>Username</c>, <c>Email</c>, <c>Password</c>).</summary>
public sealed class ModeratorBootstrapOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "Conduit:Bootstrap:Moderator";

    /// <summary>The username.</summary>
    public string? Username { get; set; }

    /// <summary>The e-mail address.</summary>
    public string? Email { get; set; }

    /// <summary>The password: from the environment or a secret store, never a committed file (a development value only in <c>appsettings.Development.json</c>).</summary>
    public string? Password { get; set; }

    /// <summary>Whether the section names a moderator at all.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Username) || !string.IsNullOrWhiteSpace(Email) || !string.IsNullOrEmpty(Password);
}

/// <summary>
/// Creates the first moderator at startup, in the one tenant (<c>TenancyOptions.FixedTenantId</c>), while the tenant has none. It runs after the tenants bootstrap (it is registered after it) and after the
/// migrations; a failure stops the host. With several instances starting at once the insert that commits first wins and the others succeed when the moderator that now exists is the configured one.
/// </summary>
public sealed partial class ConduitBootstrap : IHostedService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ConduitBootstrap> _logger;

    /// <summary>Creates the bootstrap.</summary>
    public ConduitBootstrap(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<ConduitBootstrap> logger)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(logger);
        _scopes = scopes;
        _configuration = configuration;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var options = _configuration.GetSection(ModeratorBootstrapOptions.Section).Get<ModeratorBootstrapOptions>() ?? new ModeratorBootstrapOptions();
        if (!options.IsConfigured)
        {
            LogNotConfigured(_logger, ModeratorBootstrapOptions.Section);
            return;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var tenant = scope.ServiceProvider.GetRequiredService<TenancyOptions>().FixedTenantId
            ?? throw new InvalidOperationException("The moderator bootstrap needs the one tenant of the installation: set TenancyOptions.FixedTenantId (Tenants:Bootstrap:Id).");
        using (AmbientTenantContext.Use(tenant))
        {
            var service = scope.ServiceProvider.GetRequiredService<AccountService>();
            var outcome = await service.EnsureModeratorAsync(options.Username ?? string.Empty, options.Email ?? string.Empty, options.Password ?? string.Empty, cancellationToken).ConfigureAwait(false);
            LogOutcome(_logger, outcome);
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "No first moderator is configured ({Section}); nobody can read or moderate accounts until one is.")]
    private static partial void LogNotConfigured(ILogger logger, string section);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "Moderator bootstrap: {Outcome}.")]
    private static partial void LogOutcome(ILogger logger, BootstrapOutcome outcome);
}
