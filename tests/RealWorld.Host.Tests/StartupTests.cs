using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Threading.Tasks;

namespace RealWorld.Host.Tests;

/// <summary>Decision 4: a Production host refuses to start with a weak signing key or bootstrap password, names the setting (never the value), and starts with good ones.</summary>
public sealed class StartupTests
{
    public static TheoryData<string, string?, string> BadSecrets => new()
    {
        { StartupChecks.SigningKeyKey, null, "is not set" },
        { StartupChecks.SigningKeyKey, "", "is not set" },
        { StartupChecks.SigningKeyKey, "too-short-for-hs256-0123456789", "too short" },
        { StartupChecks.SigningKeyKey, StartupChecks.DevelopmentSigningKey, "development key" },
        { StartupChecks.BootstrapPasswordKey, null, "is not set" },
        { StartupChecks.BootstrapPasswordKey, "", "is not set" },
        { StartupChecks.BootstrapPasswordKey, "short pass", "too short" },
        { StartupChecks.BootstrapPasswordKey, StartupChecks.DevelopmentBootstrapPassword, "development password" },
    };

    [Theory]
    [MemberData(nameof(BadSecrets))]
    public void A_Production_host_refuses_to_start_with_a_bad_secret(string key, string? value, string reason)
    {
        var settings = TestHost.Settings("Host=unused", new Dictionary<string, string?> { [key] = value });
        var error = Assert.Throws<InvalidOperationException>(() => TestHost.Build(settings));
        Assert.Contains(key, error.Message, StringComparison.Ordinal);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(value))
        {
            Assert.DoesNotContain(value, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_development_values_are_the_ones_the_check_refuses()
    {
        var development = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(TestHost.ContentRoot(), "appsettings.Development.json")))!;
        Assert.Equal(StartupChecks.DevelopmentSigningKey, development["Conduit"]!["Tokens"]!["SigningKey"]!.GetValue<string>());
        Assert.Equal(StartupChecks.DevelopmentBootstrapPassword, development["Conduit"]!["Bootstrap"]!["Moderator"]!["Password"]!.GetValue<string>());

        // No secret in the files every environment reads.
        var shipped = System.IO.File.ReadAllText(System.IO.Path.Combine(TestHost.ContentRoot(), "appsettings.json")) + System.IO.File.ReadAllText(System.IO.Path.Combine(TestHost.ContentRoot(), "appsettings.Production.json"));
        Assert.DoesNotContain("SigningKey", shipped, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", shipped, StringComparison.Ordinal);
    }

    [Fact]
    public void The_command_line_tools_need_no_secret()
    {
        var settings = TestHost.Settings("Host=unused", new Dictionary<string, string?> { [StartupChecks.SigningKeyKey] = null, [StartupChecks.BootstrapPasswordKey] = null });
        Assert.True(RealWorldHost.IsToolMode(["--manifests=check"]));
        Assert.True(RealWorldHost.IsToolMode(["--openapi=x.json"]));
        Assert.True(RealWorldHost.IsToolMode(["--migrate"]));
        Assert.False(RealWorldHost.IsToolMode([]));
        Assert.Empty(StartupChecks.Problems(new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new DevelopmentEnvironment()));
    }

    [Fact]
    public async Task A_Production_host_with_good_secrets_starts_and_answers()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/health/ready")).StatusCode);
    }

    private sealed class DevelopmentEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";

        public string ApplicationName { get; set; } = "RealWorld.Host";

        public string ContentRootPath { get; set; } = TestHost.ContentRoot();

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
