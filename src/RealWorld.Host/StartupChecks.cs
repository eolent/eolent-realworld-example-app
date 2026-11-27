using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace RealWorld.Host;

/// <summary>
/// The application's own refusal to start with weak secrets (the kernel has no such check). Outside Development the host refuses to start when the token signing key is missing, shorter than HS256 needs
/// (32 bytes) or equal to the development value, and when the password of the first moderator is missing, short or equal to the development value. The secrets come from the environment or a secret store
/// (<c>Conduit__Tokens__SigningKey</c>, <c>Conduit__Bootstrap__Moderator__Password</c>); the development values are only in <c>appsettings.Development.json</c>.
/// </summary>
public static class StartupChecks
{
    /// <summary>The configuration key of the signing key.</summary>
    public const string SigningKeyKey = "Conduit:Tokens:SigningKey";

    /// <summary>The configuration key of the bootstrap password.</summary>
    public const string BootstrapPasswordKey = "Conduit:Bootstrap:Moderator:Password";

    /// <summary>The fewest bytes of an HS256 key (RFC 7518 section 3.2: a key of the size of the hash output).</summary>
    public const int MinimumKeyBytes = 32;

    /// <summary>The fewest characters of the bootstrap password outside Development.</summary>
    public const int MinimumBootstrapPasswordLength = 12;

    /// <summary>The development signing key, as in <c>appsettings.Development.json</c>: refused anywhere else.</summary>
    public const string DevelopmentSigningKey = "development-only-signing-key-of-realworld-do-not-deploy";

    /// <summary>The development bootstrap password, as in <c>appsettings.Development.json</c>: refused anywhere else.</summary>
    public const string DevelopmentBootstrapPassword = "development-moderator";

    /// <summary>The problems of the configuration; empty when the host may start. Development has none (its values come from <c>appsettings.Development.json</c>).</summary>
    public static IReadOnlyList<string> Problems(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var problems = new List<string>();
        if (environment.IsDevelopment())
        {
            return problems;
        }

        // The messages name the setting, never its value.
        var key = configuration[SigningKeyKey];
        if (string.IsNullOrWhiteSpace(key))
        {
            problems.Add($"{SigningKeyKey} is not set: give the host a signing key of at least {MinimumKeyBytes} bytes from the environment (Conduit__Tokens__SigningKey) or a secret store.");
        }
        else if (Encoding.UTF8.GetByteCount(key) < MinimumKeyBytes)
        {
            problems.Add($"{SigningKeyKey} is too short for HS256: it needs at least {MinimumKeyBytes} bytes.");
        }
        else if (string.Equals(key, DevelopmentSigningKey, StringComparison.Ordinal))
        {
            problems.Add($"{SigningKeyKey} is the development key: set a secret one.");
        }

        var password = configuration[BootstrapPasswordKey];
        if (string.IsNullOrEmpty(password))
        {
            problems.Add($"{BootstrapPasswordKey} is not set: give the first moderator a password from the environment (Conduit__Bootstrap__Moderator__Password) or a secret store.");
        }
        else if (password.Length < MinimumBootstrapPasswordLength)
        {
            problems.Add($"{BootstrapPasswordKey} is too short: it needs at least {MinimumBootstrapPasswordLength} characters.");
        }
        else if (string.Equals(password, DevelopmentBootstrapPassword, StringComparison.Ordinal))
        {
            problems.Add($"{BootstrapPasswordKey} is the development password: set a secret one.");
        }

        return problems;
    }

    /// <summary>Throws when <see cref="Problems"/> finds any: the host does not start.</summary>
    public static void Enforce(IConfiguration configuration, IHostEnvironment environment)
    {
        var problems = Problems(configuration, environment);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException("The host refuses to start: " + string.Join(" ", problems));
        }
    }
}
