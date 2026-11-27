using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Eolent.Audit.Api;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Data;
using Eolent.Kernel.Data.PostgreSql;
using Eolent.Kernel.Modules;
using Eolent.Kernel.Settings;
using Eolent.Localization.Api;
using Eolent.Tenants.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using RealWorld.Conduit.Api;
using RealWorld.Conduit.Application;

namespace RealWorld.Host;

/// <summary>
/// The host of RealWorld: tenants (one tenant, <c>Tenants:Bootstrap</c>, resolved with <c>TenancyOptions.FixedTenantId</c>), tenancy, permissions (the grants of <see cref="ConduitGrantStore"/>), audit with its read
/// API, localization, the Conduit module with its native API under <c>/api/v1</c> and the RealWorld API under <c>/api</c>, and its own HS256 tokens. The identity module is not installed: accounts are an entity of
/// the Conduit module. <see cref="Build"/> composes it (tests call it with their own configuration), <see cref="RunAsync"/> runs it or one of the command-line modes.
/// </summary>
public static class RealWorldHost
{
    /// <summary>The modes that only describe or migrate and serve nothing: they need no secret.</summary>
    public static bool IsToolMode(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        // EF.IsDesignTime: `dotnet ef` (eolent migrations add) builds the host to read the model, and serves nothing.
        return EF.IsDesignTime || args.Any(static a => a.StartsWith("--manifests=", StringComparison.Ordinal) || a.StartsWith("--openapi=", StringComparison.Ordinal) || a == "--migrate");
    }

    /// <summary>Composes the application. <paramref name="configure"/> runs before anything reads the configuration (tests add theirs there).</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        // The application refuses weak secrets outside Development before anything else runs.
        if (!IsToolMode(args))
        {
            StartupChecks.Enforce(builder.Configuration, builder.Environment);
        }

        var connection = builder.Configuration["APP_CONNECTION"] ?? "Host=localhost;Port=5432;Username=postgres;Password=postgres;Database=app_dev";

        // Logs: a line written while a request runs carries its trace id (the one the problem details quote). In Production the console writes JSON (appsettings.Production.json).
        builder.Logging.Configure(options => options.ActivityTrackingOptions = ActivityTrackingOptions.SpanId | ActivityTrackingOptions.TraceId | ActivityTrackingOptions.ParentId);

        // Telemetry is off until an OTLP endpoint is configured (OTEL_EXPORTER_OTLP_ENDPOINT, and OTEL_SERVICE_NAME to rename the service).
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService(string.IsNullOrWhiteSpace(builder.Configuration["OTEL_SERVICE_NAME"]) ? "RealWorld" : builder.Configuration["OTEL_SERVICE_NAME"]!))
                .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddNpgsql())
                .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddNpgsqlInstrumentation())
                .UseOtlpExporter();
        }

        builder.Services.AddEolent(modules =>
        {
            modules.AddModule(new TenantsModule());
            modules.AddModule(new AuditModule());
            modules.AddModule(new LocalizationModule());
            modules.AddModule(new ConduitModule());
        });

        // Single tenant: RealWorld clients send no tenant header and anonymous reads carry no tenant claim, so every request without one is in the tenant that Tenants:Bootstrap creates with this id.
        var tenantId = builder.Configuration.GetValue<Guid?>("Tenants:Bootstrap:Id")
            ?? throw new InvalidOperationException("Set Tenants:Bootstrap:Id: the one tenant of RealWorld has a fixed id, which tenant resolution uses for every request (TenancyOptions.FixedTenantId).");
        builder.Services.AddEolentTenancy(options => options.FixedTenantId = tenantId);
        builder.Services.AddEolentAuthorization();
        builder.Services.AddEolentPermissionTenantSwitch();

        // The grants: every account holds the member set, a moderator also the moderator set and the read of the audit log (no identity module, no roles).
        builder.Services.AddScoped<RealWorldGrantStore>();
        builder.Services.AddScoped<IGrantStore>(static provider => provider.GetRequiredService<RealWorldGrantStore>());
        builder.Services.AddSingleton<IFeatureOverrideStore, InMemoryFeatureOverrideStore>();
        builder.Services.AddSingleton<ISettingStore, InMemorySettingStore>();
        builder.Services.AddEolentSettings();
        builder.Services.AddEolentListQueries();
        builder.Services.AddEolentData<HostContext>((_, options) => options.UseEolentPostgreSql(connection));
        builder.Services.AddEolentAudit();
        // The outbox keeps what it delivered for Outbox:RetainDelivered (7 days by default; zero keeps it for ever) and then deletes it.
        builder.Services.AddEolentOutbox(options => builder.Configuration.GetSection("Outbox").Bind(options));

        // The host's own tokens (HS256): it issues them at registration and sign-in and validates them, read from "Authorization: Token <jwt>" or "Bearer <jwt>".
        var tokens = AccessTokenOptions.From(builder.Configuration);
        var key = tokens.Key();
        builder.Services.AddSingleton(tokens);
        builder.Services.AddSingleton<IAccessTokenIssuer>(provider => new JwtAccessTokenIssuer(tokens, key, provider.GetRequiredService<TimeProvider>()));
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options => JwtAccessTokenIssuer.Configure(options, tokens, key));

        // The public site (site/) on its own origin may call the API in Development only (Site:Origins).
        var cors = SiteCors.Add(builder);

        var app = builder.Build();

        app.UseEolentProblemDetails();
        app.UseRouting();
        if (cors)
        {
            // Before authentication and the error branch: a preflight is answered here, and every answer (a 401 too) carries the headers the browser needs to read it.
            app.UseCors();
        }

        app.UseAuthentication();
        // The error format of the RealWorld API (/api but not /api/v1): before the authentication check, so it sees its 401, and inside the problem details, so it answers first.
        app.UseConduitRealWorldErrors();
        app.UseEolentAuthenticationCheck();
        app.UseEolentTenancy();
        app.UseEolentAuthorization();
        // /health/live and /health/ready: for the proxy, the container runtime and the operator (no token, no tenant, a fixed body).
        app.MapEolentHealth();
        app.MapEolentTenants();
        app.MapEolentLocalization();
        app.MapEolentAudit();
        app.MapEolentConduit();
        app.MapConduitRealWorld();
        app.MapEolentOpenApi(Describe);
        return app;
    }

    /// <summary>What the description says about the API.</summary>
    public static void Describe(OpenApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Title = "RealWorld";
    }

    /// <summary>Runs the host, or one of the modes <c>--manifests=check</c>, <c>--openapi=&lt;file&gt;</c> and <c>--migrate</c>; returns the exit code.</summary>
    public static async Task<int> RunAsync(WebApplication app, string[] args)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(args);

        // `dotnet run -- --manifests=check` fails when a module's manifest does not list exactly the operations its endpoints declare (it does not need a database).
        if (args.FirstOrDefault(static a => a.StartsWith("--manifests=", StringComparison.Ordinal)) is "--manifests=check")
        {
            var problems = ManifestOperations.Check(OpenApiDocument.Operations(((IEndpointRouteBuilder)app).DataSources), app.Services.GetRequiredService<IModuleCatalog>());
            foreach (var problem in problems)
            {
                await Console.Error.WriteLineAsync(problem).ConfigureAwait(false);
            }

            Console.WriteLine(problems.Count == 0 ? "The manifest operations match the code." : $"{problems.Count} problem(s).");
            return problems.Count == 0 ? 0 : 1;
        }

        // `dotnet run -- --openapi=<file>` writes the API description to the file and exits (no database, no secret).
        if (args.FirstOrDefault(static a => a.StartsWith("--openapi=", StringComparison.Ordinal)) is { } openApiArgument)
        {
            var description = new OpenApiOptions();
            Describe(description);
            var path = Path.GetFullPath(openApiArgument["--openapi=".Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, OpenApiDocument.Build(((IEndpointRouteBuilder)app).DataSources, description).ToJsonString(new JsonSerializerOptions { WriteIndented = true })).ConfigureAwait(false);
            Console.WriteLine($"The API description is in {path}.");
            return 0;
        }

        // `--dev-principals=<tenant B id>` prints the tokens of the conformance suite's callers (Development and the development key only; see DevelopmentPrincipals).
        if (DevelopmentPrincipals.IsRequested(args))
        {
            return await DevelopmentPrincipals.RunAsync(app, args).ConfigureAwait(false);
        }

        // `dotnet run -- --migrate` applies the application's migrations and exits: 0 when the schema is current, 1 with the reason when it cannot be.
        if (args.Contains("--migrate", StringComparer.Ordinal))
        {
            return await MigrateAsync(app).ConfigureAwait(false);
        }

        await PrepareDevelopmentDatabaseAsync(app).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// In development the host builds its schema the way a deployment does as soon as the application has a migration, and from the model while it has none. Elsewhere the schema comes from <c>--migrate</c>.
    /// </summary>
    public static async Task PrepareDevelopmentDatabaseAsync(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Environment.IsDevelopment())
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<HostContext>();
        if (context.Database.GetMigrations().Any())
        {
            await EolentDatabase.MigrateAsync<HostContext>(app.Services).ConfigureAwait(false);
        }
        else
        {
            await context.Database.EnsureCreatedAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Applies the migrations; 0 when the schema is current, 1 with the reason otherwise.</summary>
    public static async Task<int> MigrateAsync(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            // No migration yet would "succeed" without creating a table: that is a failed deployment, not a current schema.
            if (!scope.ServiceProvider.GetRequiredService<HostContext>().Database.GetMigrations().Any())
            {
                await Console.Error.WriteLineAsync("The migrations were not applied: the application has no migration yet (run `eolent migrations add Initial`).").ConfigureAwait(false);
                return 1;
            }
        }

        try
        {
            await EolentDatabase.MigrateAsync<HostContext>(app.Services).ConfigureAwait(false);
            Console.WriteLine("The database is up to date.");
            return 0;
        }
#pragma warning disable CA1031 // The reason goes to the operator whatever it is.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            await Console.Error.WriteLineAsync("The migrations were not applied: " + exception.Message).ConfigureAwait(false);
            return 1;
        }
    }
}
