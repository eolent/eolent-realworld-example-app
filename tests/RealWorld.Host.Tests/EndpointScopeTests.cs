using System.Linq;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace RealWorld.Host.Tests;

/// <summary>Decision 1: the kernel's check that every endpoint is declared applies to /api/v1/ only; the RealWorld surface under /api/ relies on that scope.</summary>
public sealed class EndpointScopeTests
{
    [Fact]
    public void The_host_with_its_RealWorld_surface_has_no_problem()
    {
        using var app = TestHost.Build(TestHost.Settings("Host=unused"));
        var problems = OpenApiChecks.Check(((IEndpointRouteBuilder)app).DataSources, app.Services.GetRequiredService<IModuleCatalog>());
        Assert.Empty(problems);
        Assert.Contains(((IEndpointRouteBuilder)app).DataSources.SelectMany(static s => s.Endpoints).OfType<RouteEndpoint>(), static e => e.RoutePattern.RawText == "/api/users/login");
    }

    [Fact]
    public void An_undeclared_endpoint_under_api_is_not_reported_and_one_under_api_v1_is()
    {
        using var app = TestHost.Build(TestHost.Settings("Host=unused"));
        app.MapGet("/api/undeclared-surface", static () => Results.Ok());
        Assert.Empty(OpenApiChecks.Check(((IEndpointRouteBuilder)app).DataSources, app.Services.GetRequiredService<IModuleCatalog>()));

        app.MapGet("/api/v1/undeclared-native", static () => Results.Ok());
        var problems = OpenApiChecks.Check(((IEndpointRouteBuilder)app).DataSources, app.Services.GetRequiredService<IModuleCatalog>());
        Assert.Contains(problems, static p => p.Contains("/api/v1/undeclared-native", System.StringComparison.Ordinal));
        Assert.DoesNotContain(problems, static p => p.Contains("undeclared-surface", System.StringComparison.Ordinal));
    }
}
