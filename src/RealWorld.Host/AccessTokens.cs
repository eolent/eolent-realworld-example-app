using System;
using System.Collections.Generic;
using System.Text;
using Eolent.Kernel.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Host;

/// <summary>The settings of the host's own tokens (configuration section <c>Conduit:Tokens</c>). The signing key is a secret: environment or secret store, never a committed file.</summary>
public sealed class AccessTokenOptions
{
    /// <summary>The issuer (<c>iss</c>) and audience (<c>aud</c>) of the tokens.</summary>
    public string Issuer { get; set; } = "realworld";

    /// <summary>The HS256 key, at least 32 bytes.</summary>
    public string? SigningKey { get; set; }

    /// <summary>How long a token is valid.</summary>
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromDays(1);

    /// <summary>The options of the configuration.</summary>
    public static AccessTokenOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetSection("Conduit:Tokens").Get<AccessTokenOptions>() ?? new AccessTokenOptions();
    }

    /// <summary>The key, or an unusable random one when none is configured (the startup checks refuse that outside Development; <c>--openapi</c> and <c>--manifests</c> need no key).</summary>
    public SymmetricSecurityKey Key() => new(string.IsNullOrEmpty(SigningKey) ? System.Security.Cryptography.RandomNumberGenerator.GetBytes(64) : Encoding.UTF8.GetBytes(SigningKey));
}

/// <summary>Issues the host's JWTs: HS256, claims <c>sub</c> (the account) and <c>tenant_id</c> (its tenant), with <c>iss</c>, <c>aud</c>, <c>iat</c> and <c>exp</c>.</summary>
public sealed class JwtAccessTokenIssuer : IAccessTokenIssuer
{
    private readonly AccessTokenOptions _options;
    private readonly SigningCredentials _credentials;
    private readonly TimeProvider _time;
    private readonly JsonWebTokenHandler _handler = new();

    /// <summary>Creates the issuer.</summary>
    public JwtAccessTokenIssuer(AccessTokenOptions options, SymmetricSecurityKey key, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        _time = time;
    }

    /// <inheritdoc />
    public string Issue(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return Issue(account.Id, account.TenantId);
    }

    /// <summary>A token for <paramref name="subject"/> in <paramref name="tenant"/>, or a host-level one (no <c>tenant_id</c>) when it is null. Only the host's own code calls it (accounts, and the development principals).</summary>
    public string Issue(Guid subject, Guid? tenant)
    {
        var claims = new Dictionary<string, object> { [EolentClaims.Subject] = subject.ToString() };
        if (tenant is { } tenantId)
        {
            claims[EolentClaims.Tenant] = tenantId.ToString();
        }

        var now = _time.GetUtcNow().UtcDateTime;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Issuer,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + _options.Lifetime,
            SigningCredentials = _credentials,
            Claims = claims,
        });
    }

    /// <summary>Validates the tokens the issuer writes, read from <c>Authorization: Token &lt;jwt&gt;</c> (the RealWorld scheme) or <c>Bearer &lt;jwt&gt;</c>.</summary>
    public static void Configure(JwtBearerOptions bearer, AccessTokenOptions options, SymmetricSecurityKey key)
    {
        ArgumentNullException.ThrowIfNull(bearer);
        ArgumentNullException.ThrowIfNull(options);
        // The claims keep the names of the token (sub, tenant_id): the kernel reads them as they are.
        bearer.MapInboundClaims = false;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = options.Issuer,
            ValidAudience = options.Issuer,
            IssuerSigningKey = key,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = EolentClaims.Subject,
        };
        bearer.Events = new JwtBearerEvents
        {
            OnMessageReceived = static context =>
            {
                var header = context.Request.Headers.Authorization.ToString();
                if (header.StartsWith("Token ", StringComparison.OrdinalIgnoreCase))
                {
                    context.Token = header["Token ".Length..].Trim();
                }

                return System.Threading.Tasks.Task.CompletedTask;
            },
        };
    }
}
