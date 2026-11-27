using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace RealWorld.Host;

/// <summary>
/// Cross-origin calls from the public site (site/, served on another origin than the host) in Development only: the origins listed in <c>Site:Origins</c> (appsettings.Development.json names
/// <c>http://localhost:3000</c>, where dev/site-up.sh serves it) may call the API with a token. In any other environment nothing is registered and no response carries a CORS header: a deployment puts the
/// site and the API behind one origin (the proxy of deploy/).
/// </summary>
public static class SiteCors
{
    /// <summary>The setting that lists the origins.</summary>
    public const string OriginsKey = "Site:Origins";

    /// <summary>Registers the policy when the environment is Development and origins are configured; returns whether it did.</summary>
    public static bool Add(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var origins = Origins(builder.Configuration, builder.Environment);
        if (origins.Length == 0)
        {
            return false;
        }

        builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
            .WithOrigins(origins)
            .WithMethods("GET", "POST", "PUT", "DELETE")
            .WithHeaders("Authorization", "Content-Type", "Accept", "Accept-Language")
            .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));
        return true;
    }

    /// <summary>The allowed origins: none outside Development.</summary>
    public static string[] Origins(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        return environment.IsDevelopment() ? configuration.GetSection(OriginsKey).Get<string[]>() ?? [] : [];
    }
}
