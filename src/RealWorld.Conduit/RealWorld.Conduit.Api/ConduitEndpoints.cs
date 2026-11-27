using System;
using Eolent.Kernel.AspNetCore;
using Microsoft.AspNetCore.Routing;

namespace RealWorld.Conduit.Api;

/// <summary>
/// The operations of the module are those of its entities: each entity has its own <c>Map&lt;Entity&gt;Operations</c> in its own file, declared once with <c>EolentOperation</c> (the OpenAPI description and the
/// manifest <c>operations</c> are generated from these declarations; run the module's tests with <c>EOLENT_UPDATE_MANIFESTS=1</c> to rewrite <c>module.json</c>, then build and run them again to check).
/// <c>eolent entity add</c> adds an entity and one line to <see cref="MapEolentConduit"/>.
/// </summary>
public static class ConduitEndpoints
{
    /// <summary>The module's manifest name.</summary>
    public const string Module = "conduit";

    /// <summary>Maps the operations of the module.</summary>
    public static IEndpointRouteBuilder MapEolentConduit(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapAccountOperations();

        // GET /api/v1/me/access: the caller's permissions (from the application's IGrantStore) and features; the identity module, which would take it over, is not installed.
        endpoints.MapEolentAccess(Module);
        endpoints.MapArticleOperations();
        endpoints.MapCommentOperations();
        return endpoints;
    }

    /// <summary>Maps the RealWorld surface under <c>/api/*</c> (not <c>/api/v1</c>): plain endpoints over the same application services, in the security pipeline, outside the manifest.</summary>
    public static IEndpointRouteBuilder MapConduitRealWorld(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapConduitRealWorldUsers();
        endpoints.MapConduitRealWorldProfiles();
        endpoints.MapConduitRealWorldArticles();
        endpoints.MapConduitRealWorldComments();
        return endpoints;
    }
}
