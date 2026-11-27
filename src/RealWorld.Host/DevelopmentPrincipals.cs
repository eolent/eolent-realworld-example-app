using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Tenants;
using Eolent.Tenants.Application;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RealWorld.Conduit.Api;
using RealWorld.Conduit.Application;

namespace RealWorld.Host;

/// <summary>
/// A development helper for the Eolent conformance suite (<c>dev/conformance.sh</c>): <c>--dev-principals=&lt;tenant B id&gt;</c> prepares the callers the suite's fixtures name and prints their tokens as
/// <c>NAME=token</c> lines, signed with the host's own key. It refuses to run outside the Development environment and with any signing key but the development one, so a token it prints is accepted only by a
/// host that runs with the development key, which a Production host refuses to start with (<see cref="StartupChecks"/>).
/// </summary>
/// <remarks>
/// The callers: tenant A is the one tenant of RealWorld and its caller the first moderator (<c>Conduit:Bootstrap:Moderator</c>); tenant B is a second tenant that only this helper creates (RealWorld itself has
/// one), with a moderator of its own; the limited caller is an id of tenant A that names no account (it holds no permission); the host caller has no tenant (it holds nothing, and RealWorld has no host
/// operators, so no caller holds the tenant-switching permission).
/// </remarks>
public static class DevelopmentPrincipals
{
    /// <summary>The command-line argument.</summary>
    public const string Argument = "--dev-principals=";

    /// <summary>The username of tenant B's moderator.</summary>
    public const string TenantBModerator = "conformance-b";

    /// <summary>Whether the command line asks for the helper.</summary>
    public static bool IsRequested(string[] args) => args.Any(static a => a.StartsWith(Argument, StringComparison.Ordinal));

    /// <summary>Prepares the callers and prints their tokens; 0 when done, 2 when refused or the argument is wrong.</summary>
    public static async Task<int> RunAsync(WebApplication app, string[] args, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(args);
        var refusal = Refusal(app.Environment, app.Configuration);
        if (refusal is not null)
        {
            await Console.Error.WriteLineAsync(refusal).ConfigureAwait(false);
            return 2;
        }

        var value = args.First(static a => a.StartsWith(Argument, StringComparison.Ordinal))[Argument.Length..];
        if (!Guid.TryParse(value, out var tenantB) || tenantB == Guid.Empty)
        {
            await Console.Error.WriteLineAsync($"{Argument}<id>: the id of tenant B must be a UUID.").ConfigureAwait(false);
            return 2;
        }

        var tenantA = app.Services.GetRequiredService<TenancyOptions>().FixedTenantId ?? throw new InvalidOperationException("The host has no fixed tenant (Tenants:Bootstrap:Id).");
        if (tenantB == tenantA)
        {
            await Console.Error.WriteLineAsync("Tenant B must not be the one tenant of RealWorld.").ConfigureAwait(false);
            return 2;
        }

        var issuer = (JwtAccessTokenIssuer)app.Services.GetRequiredService<IAccessTokenIssuer>();
        var moderatorA = app.Configuration[$"{ModeratorBootstrapOptions.Section}:Username"] ?? throw new InvalidOperationException($"{ModeratorBootstrapOptions.Section}:Username is not set.");

        // Tenant B: created once, without an administrator (RealWorld has no identity module to invite one), with a moderator of its own.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            if (await scope.ServiceProvider.GetRequiredService<ITenantStore>().GetAsync(tenantB, cancellationToken).ConfigureAwait(false) is null)
            {
                await scope.ServiceProvider.GetRequiredService<TenantService>().CreateAsync(new CreateTenant("conformance-b", "Conformance B", null), tenantB, cancellationToken).ConfigureAwait(false);
            }
        }

        await using (var scope = app.Services.CreateAsyncScope())
        using (AmbientTenantContext.Use(tenantB))
        {
            var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
            await scope.ServiceProvider.GetRequiredService<AccountService>().EnsureModeratorAsync(TenantBModerator, "conformance-b@conduit.invalid", password, cancellationToken).ConfigureAwait(false);
        }

        var a = await FindModeratorAsync(app, tenantA, moderatorA, cancellationToken).ConfigureAwait(false);
        var b = await FindModeratorAsync(app, tenantB, TenantBModerator, cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"EOLENT_TOKEN_TENANT_A={issuer.Issue(a, tenantA)}");
        Console.WriteLine($"EOLENT_TOKEN_TENANT_B={issuer.Issue(b, tenantB)}");
        Console.WriteLine($"EOLENT_TOKEN_TENANT_A_LIMITED={issuer.Issue(Guid.CreateVersion7(), tenantA)}");
        Console.WriteLine($"EOLENT_TOKEN_HOST={issuer.Issue(Guid.CreateVersion7(), null)}");
        return 0;
    }

    /// <summary>Why the helper refuses to run here, or null: it runs only in Development, with the development signing key.</summary>
    public static string? Refusal(IHostEnvironment environment, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(configuration);
        if (!environment.IsDevelopment())
        {
            return $"{Argument} is a development helper: it runs only in the Development environment.";
        }

        return string.Equals(configuration[StartupChecks.SigningKeyKey], StartupChecks.DevelopmentSigningKey, StringComparison.Ordinal)
            ? null
            : $"{Argument} is a development helper: it signs only with the development key, and {StartupChecks.SigningKeyKey} is another one.";
    }

    private static async Task<Guid> FindModeratorAsync(WebApplication app, Guid tenant, string username, CancellationToken cancellationToken)
    {
        await using var scope = app.Services.CreateAsyncScope();
        using (AmbientTenantContext.Use(tenant))
        {
            var account = await scope.ServiceProvider.GetRequiredService<IAccountStore>().FindByUsernameAsync(username, cancellationToken).ConfigureAwait(false);
            return account is { IsModerator: true } ? account.Id : throw new InvalidOperationException($"No moderator {username} in tenant {tenant}: start the host once (dev/up.sh) so the bootstrap creates it.");
        }
    }
}
