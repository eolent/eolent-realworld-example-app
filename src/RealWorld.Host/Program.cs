using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using RealWorld.Conduit.Api;
using RealWorld.Host;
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
using RealWorld.Conduit.Application;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// The RealWorld host: tenants, one fixed tenant, permissions, audit with its read API, localization, the OpenAPI description, and the Conduit module with its two surfaces (the native API under
// /api/v1 and the RealWorld surface under /api). The identity module is not installed: the host issues its own tokens (HS256, claims sub and tenant_id) to the accounts of the Conduit module and reads
// them as "Authorization: Token <jwt>" or "Bearer <jwt>"; the grants come from the Conduit module's IGrantStore.
var builder = WebApplication.CreateBuilder(args);

// A host outside Development refuses to start with a missing, short or development signing key, or a missing or short bootstrap password (the kernel has no such check: this is the application's).
var startupProblems = HostSecrets.Problems(builder.Configuration, builder.Environment);
if (startupProblems.Count > 0 && !args.Any(static a => a.StartsWith("--manifests=", StringComparison.Ordinal) || a.StartsWith("--openapi=", StringComparison.Ordinal) || a == "--migrate"))
{
    foreach (var problem in startupProblems)
    {
        Console.Error.WriteLine(problem);
    }

    throw new InvalidOperationException("The host does not start: " + string.Join(" ", startupProblems));
}

// The one tenant (decision 2): Tenants:Bootstrap creates it with this id, and every request without a tenant signal (all of the RealWorld surface) works in it.
var tenantId = Guid.TryParse(builder.Configuration["Tenants:Bootstrap:Id"], out var fixedTenant) ? fixedTenant : throw new InvalidOperationException("Set Tenants:Bootstrap:Id to the id of the application's one tenant.");

// `--mint-token sub=<uuid> [tenant=<uuid>|none]` (Development only) prints a token signed with the host's own key and exits: dev/conformance.sh mints the principals of the conformance fixtures with it.
// There is no endpoint for it, and outside Development it refuses, so it cannot be used against a deployment.
if (args.FirstOrDefault(static a => a == "--mint-token") is not null)
{
    if (!builder.Environment.IsDevelopment())
    {
        Console.Error.WriteLine("--mint-token works in the Development environment only.");
        return 2;
    }

    string Arg(string name) => args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? string.Empty;
    var sub = Guid.Parse(Arg("sub"));
    Guid? tenant = Arg("tenant") switch { "" => tenantId, "none" => null, var t => Guid.Parse(t) };
    Console.WriteLine(HostSecrets.Mint(builder.Configuration, sub, tenant, TimeSpan.FromHours(2)));
    return 0;
}
var connection = builder.Configuration["APP_CONNECTION"] ?? "Host=localhost;Port=5432;Username=postgres;Password=postgres;Database=app_dev";

// Logs: a line written while a request runs carries its trace id (the one the problem details quote). In Production the console writes JSON (appsettings.Production.json).
builder.Logging.Configure(options => options.ActivityTrackingOptions = ActivityTrackingOptions.SpanId | ActivityTrackingOptions.TraceId | ActivityTrackingOptions.ParentId);

// Telemetry is off until an OTLP endpoint is configured (OTEL_EXPORTER_OTLP_ENDPOINT, and OTEL_SERVICE_NAME to rename the service): then traces and metrics of the requests, the outgoing HTTP calls and the database are exported.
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
    // Your modules go here, one line each: modules.AddModule(new BillingModule());
});
builder.Services.AddEolentTenancy(options => options.FixedTenantId = tenantId);
// A promotion or demotion reaches the caller's grants within this time (the kernel caches effective permissions; the specification allows up to 60 seconds).
builder.Services.AddEolentAuthorization(options => options.CacheDuration = TimeSpan.FromSeconds(2));
builder.Services.AddSingleton<IAccessTokens, JwtAccessTokens>();
builder.Services.AddEolentPermissionTenantSwitch();
builder.Services.AddSingleton<IFeatureOverrideStore, InMemoryFeatureOverrideStore>();
builder.Services.AddSingleton<ISettingStore, InMemorySettingStore>();
builder.Services.AddEolentSettings();
builder.Services.AddEolentListQueries();
builder.Services.AddEolentData<HostContext>((_, options) => options.UseEolentPostgreSql(connection));
builder.Services.AddEolentAudit();
// The outbox keeps what it delivered for Outbox:RetainDelivered (7 days by default; zero keeps it for ever) and then deletes it, so the table does not grow without limit; Outbox:PruneInterval and Outbox:PruneBatchSize tune it.
builder.Services.AddEolentOutbox(options => builder.Configuration.GetSection("Outbox").Bind(options));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    // The claims keep the names of the token (sub, tenant_id): the kernel reads them as they are.
    options.MapInboundClaims = false;
    options.TokenValidationParameters = HostSecrets.Validation(builder.Configuration);
    options.Events = new JwtBearerEvents
    {
        // The RealWorld clients send "Authorization: Token <jwt>"; "Bearer <jwt>" is read by the handler itself.
        OnMessageReceived = context =>
        {
            var header = context.Request.Headers.Authorization.ToString();
            if (header.StartsWith("Token ", StringComparison.OrdinalIgnoreCase))
            {
                context.Token = header["Token ".Length..].Trim();
            }

            return System.Threading.Tasks.Task.CompletedTask;
        },
    };
});

// The public site runs on another origin in development (vite on port 3000); a deployment serves the site and /api from one origin and needs no CORS.
if (builder.Environment.IsDevelopment())
{
    var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:3000"];
    builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("ETag", "Location", "Retry-After")));
}

var app = builder.Build();

app.UseEolentProblemDetails();
if (app.Environment.IsDevelopment())
{
    app.UseCors();
}

// The error branch of the RealWorld surface (/api but not /api/v1): before routing and the authentication check, so that it sees their 401, 404 and 405 and answers {"errors": {...}}.
app.UseRealWorldErrors();
app.UseRouting();
app.UseAuthentication();
app.UseEolentAuthenticationCheck();
app.UseEolentTenancy();
app.UseEolentAuthorization();
// /health/live and /health/ready: for the proxy, the container runtime and the operator (no token, no tenant, a fixed body).
app.MapEolentHealth();
app.MapEolentTenants();
app.MapEolentLocalization();
app.MapEolentAudit();

app.MapEolentConduit();
app.MapEolentAccess("conduit");
app.MapRealWorld();
// Your modules' operations go here, one line each: app.MapEolentBilling();
void Describe(OpenApiOptions options) => options.Title = "RealWorld";
app.MapEolentOpenApi(Describe);

// `dotnet run -- --manifests=check` fails when a module's manifest does not list exactly the operations its endpoints declare (it does not need a database).
if (args.FirstOrDefault(static a => a.StartsWith("--manifests=", StringComparison.Ordinal)) is "--manifests=check")
{
    var problems = ManifestOperations.Check(OpenApiDocument.Operations(((IEndpointRouteBuilder)app).DataSources), app.Services.GetRequiredService<IModuleCatalog>());
    foreach (var problem in problems)
    {
        Console.Error.WriteLine(problem);
    }

    Console.WriteLine(problems.Count == 0 ? "The manifest operations match the code." : $"{problems.Count} problem(s).");
    return problems.Count == 0 ? 0 : 1;
}

// `dotnet run -- --openapi=<file>` writes the API description to the file and exits (it needs no database and no identity provider): `eolent web sync` uses it to type the web project's client.
if (args.FirstOrDefault(static a => a.StartsWith("--openapi=", StringComparison.Ordinal)) is { } openApiArgument)
{
    var description = new OpenApiOptions();
    Describe(description);
    var path = Path.GetFullPath(openApiArgument["--openapi=".Length..]);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    await File.WriteAllTextAsync(path, OpenApiDocument.Build(((IEndpointRouteBuilder)app).DataSources, description).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"The API description is in {path}.");
    return 0;
}

// `dotnet run -- --migrate` (the deployment runs the image with it before the host starts) applies the application's migrations to the database and exits: 0 when the schema is current, 1 with the reason when it cannot be (no migration yet,
// a database that was made from the model, a database that does not answer). It needs the database and nothing else: no identity provider settings, and none of the hosted services start.
if (args.Contains("--migrate", StringComparer.Ordinal))
{
    await using (var scope = app.Services.CreateAsyncScope())
    {
        // No migration yet would "succeed" without creating a table: that is a failed deployment, not a current schema.
        if (!scope.ServiceProvider.GetRequiredService<HostContext>().Database.GetMigrations().Any())
        {
            Console.Error.WriteLine("The migrations were not applied: the application has no migration yet (run `eolent migrations add Initial`).");
            return 1;
        }
    }

    try
    {
        await EolentDatabase.MigrateAsync<HostContext>(app.Services);
        Console.WriteLine("The database is up to date.");
        return 0;
    }
#pragma warning disable CA1031 // The reason goes to the operator whatever it is.
    catch (Exception exception)
#pragma warning restore CA1031
    {
        Console.Error.WriteLine("The migrations were not applied: " + exception.Message);
        return 1;
    }
}

// In development the host builds its schema the way a deployment does as soon as the application has a migration (`eolent migrations add Initial`), and from the model (EnsureCreated) while it has none. A database that EnsureCreated made
// cannot be migrated: drop it once after adding the first migration. Elsewhere the schema comes from `--migrate` (docs/data-layer.md and docs/plans/deployment-kit.md of eolent-dotnet).
if (app.Environment.IsDevelopment())
{
    await using var scope = app.Services.CreateAsyncScope();
    var context = scope.ServiceProvider.GetRequiredService<HostContext>();
    if (context.Database.GetMigrations().Any())
    {
        await EolentDatabase.MigrateAsync<HostContext>(app.Services);
    }
    else
    {
        await context.Database.EnsureCreatedAsync();
    }
}

// The first moderator (Conduit:Bootstrap:Moderator), while the tenant has none.
await ModeratorBootstrap.RunAsync(app.Services, tenantId, app.Lifetime.ApplicationStopping);

await app.RunAsync();
return 0;
