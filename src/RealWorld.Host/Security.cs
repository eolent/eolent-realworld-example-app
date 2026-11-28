using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Text;
using Eolent.Kernel.AspNetCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Host;

/// <summary>The settings of the host's own tokens (<c>Jwt</c>) and of the first moderator (<c>Conduit:Bootstrap:Moderator</c>), and the checks a host outside Development makes before it starts.</summary>
public static class HostSecrets
{
    /// <summary>The setting of the signing key (environment: <c>Jwt__SigningKey</c>).</summary>
    public const string SigningKeySetting = "Jwt:SigningKey";

    /// <summary>The setting of the first moderator's password (environment: <c>Conduit__Bootstrap__Moderator__Password</c>).</summary>
    public const string BootstrapPasswordSetting = "Conduit:Bootstrap:Moderator:Password";

    /// <summary>The issuer and the audience of the tokens.</summary>
    public const string Issuer = "realworld";

    /// <summary>The fewest bytes of an HS256 key: the size of the hash, 256 bits.</summary>
    public const int MinimumKeyBytes = 32;

    /// <summary>The shortest bootstrap password outside Development.</summary>
    public const int MinimumBootstrapPassword = 12;

    /// <summary>
    /// The signing key that appsettings.Development.json carries. It is public (it is in the repository), so a host outside Development refuses it. It is a constant here only so that the check can
    /// recognise it; the Development host reads it from its settings like any other value.
    /// </summary>
    public const string DevelopmentSigningKey = "development-only-signing-key-of-realworld-do-not-use-anywhere-else";

    /// <summary>The development bootstrap password (appsettings.Development.json), refused outside Development.</summary>
    public const string DevelopmentBootstrapPassword = "moderator-password-dev";

    /// <summary>The problems that stop a host outside Development: a missing, short or development signing key; a missing or short bootstrap password. The messages name the setting, never its value.</summary>
    public static IReadOnlyList<string> Problems(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var problems = new List<string>();
        if (environment.IsDevelopment())
        {
            return problems;
        }

        var key = configuration[SigningKeySetting];
        if (string.IsNullOrEmpty(key))
        {
            problems.Add($"{SigningKeySetting} is not set: give the host a random signing key of at least {MinimumKeyBytes} bytes (environment variable Jwt__SigningKey).");
        }
        else if (Encoding.UTF8.GetByteCount(key) < MinimumKeyBytes)
        {
            problems.Add($"{SigningKeySetting} is too short: HS256 needs at least {MinimumKeyBytes} bytes.");
        }
        else if (key == DevelopmentSigningKey)
        {
            problems.Add($"{SigningKeySetting} is the development key, which is public: set a key of your own.");
        }

        var password = configuration[BootstrapPasswordSetting];
        if (string.IsNullOrEmpty(password))
        {
            problems.Add($"{BootstrapPasswordSetting} is not set: the first moderator needs a password (environment variable Conduit__Bootstrap__Moderator__Password).");
        }
        else if (password.Length < MinimumBootstrapPassword)
        {
            problems.Add($"{BootstrapPasswordSetting} is too short: at least {MinimumBootstrapPassword} characters.");
        }
        else if (password == DevelopmentBootstrapPassword)
        {
            problems.Add($"{BootstrapPasswordSetting} is the development password: set one of your own.");
        }

        return problems;
    }

    /// <summary>The key the tokens are signed and checked with.</summary>
    public static SymmetricSecurityKey Key(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var key = configuration[SigningKeySetting];
        if (string.IsNullOrEmpty(key) || Encoding.UTF8.GetByteCount(key) < MinimumKeyBytes)
        {
            throw new InvalidOperationException($"{SigningKeySetting} must be set to at least {MinimumKeyBytes} bytes.");
        }

        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
    }

    /// <summary>The validation of the host's tokens: HS256 with the host's key, its issuer and audience, and a lifetime.</summary>
    public static TokenValidationParameters Validation(IConfiguration configuration) => new()
    {
        ValidIssuer = Issuer,
        ValidAudience = Issuer,
        IssuerSigningKey = Key(configuration),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ClockSkew = TimeSpan.FromMinutes(1),
        NameClaimType = EolentClaims.Subject,
    };

    /// <summary>A signed token with the claims the kernel reads: <c>sub</c> (the account) and <c>tenant_id</c> (none for a host principal).</summary>
    public static string Mint(IConfiguration configuration, Guid subject, Guid? tenant, TimeSpan lifetime)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Issuer,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(lifetime),
            Subject = new ClaimsIdentity(tenant is { } t
                ? [new Claim(EolentClaims.Subject, subject.ToString()), new Claim(EolentClaims.Tenant, t.ToString())]
                : [new Claim(EolentClaims.Subject, subject.ToString())]),
            SigningCredentials = new SigningCredentials(Key(configuration), SecurityAlgorithms.HmacSha256),
        });
    }
}

/// <summary>The host's tokens for the accounts of the Conduit module.</summary>
public sealed class JwtAccessTokens : IAccessTokens
{
    private readonly IConfiguration _configuration;

    /// <summary>Creates the issuer.</summary>
    public JwtAccessTokens(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
    }

    /// <summary>How long a token is valid.</summary>
    public static TimeSpan Lifetime { get; } = TimeSpan.FromDays(7);

    /// <inheritdoc />
    public string Issue(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return HostSecrets.Mint(_configuration, account.Id, account.TenantId, Lifetime);
    }
}
