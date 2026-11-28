using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RealWorld.Integration.Tests;

/// <summary>Decision 4: a Production host refuses to start with a bad signing key or bootstrap password, and starts with good ones. The messages name the setting, never the value.</summary>
public sealed class StartupTests
{
    private static readonly string GoodKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
    private static readonly string GoodPassword = "Bootstrap-" + Guid.NewGuid().ToString("N");

    private static Dictionary<string, string?> Production(string? key, string? password) => new()
    {
        ["ASPNETCORE_ENVIRONMENT"] = "Production",
        ["APP_CONNECTION"] = App.Database,
        ["Jwt__SigningKey"] = key,
        ["Conduit__Bootstrap__Moderator__Password"] = password,
    };

    public static TheoryData<string, string?, string?, string> Bad => new()
    {
        { "missing key", null, GoodPassword, "Jwt:SigningKey is not set" },
        { "empty key", string.Empty, GoodPassword, "Jwt:SigningKey is not set" },
        { "short key", "too-short-key-of-31-bytes-xxxxx", GoodPassword, "Jwt:SigningKey is too short" },
        { "development key", "development-only-signing-key-of-realworld-do-not-use-anywhere-else", GoodPassword, "Jwt:SigningKey is the development key" },
        { "missing password", GoodKey, null, "Conduit:Bootstrap:Moderator:Password is not set" },
        { "short password", GoodKey, "short-pw-11", "Conduit:Bootstrap:Moderator:Password is too short" },
        { "development password", GoodKey, "moderator-password-dev", "Conduit:Bootstrap:Moderator:Password is the development password" },
    };

    [Theory]
    [MemberData(nameof(Bad))]
    public async Task A_production_host_refuses_to_start(string name, string? key, string? password, string message)
    {
        await using var host = HostProcess.Start(Production(key, password));
        var code = await host.WaitForExitAsync(TimeSpan.FromMinutes(1));
        Assert.True(code != 0, name);
        Assert.Contains(message, host.Output, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(key))
        {
            Assert.DoesNotContain(key, host.Output, StringComparison.Ordinal);
        }

        if (!string.IsNullOrEmpty(password))
        {
            Assert.DoesNotContain(password, host.Output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_production_host_starts_with_good_secrets_and_logs_none_of_them()
    {
        await using var host = HostProcess.Start(Production(GoodKey, GoodPassword));
        Assert.True(await host.WaitUntilLiveAsync(TimeSpan.FromMinutes(1)), host.Output);
        Assert.DoesNotContain(GoodKey, host.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(GoodPassword, host.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_token_helper_refuses_outside_development()
    {
        await using var host = HostProcess.Start(Production(GoodKey, GoodPassword), "--mint-token", "sub=" + Guid.NewGuid());
        Assert.Equal(2, await host.WaitForExitAsync(TimeSpan.FromMinutes(1)));
        Assert.Contains("Development environment only", host.Output, StringComparison.Ordinal);
    }
}
