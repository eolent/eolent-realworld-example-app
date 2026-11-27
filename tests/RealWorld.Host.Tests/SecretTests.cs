using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace RealWorld.Host.Tests;

/// <summary>Decision 4: no secret (hash, password, key, bootstrap password) in a log line, an outbox row, an audit entry or an event; the audit log records the creation of an account with the hash redacted.</summary>
public sealed class SecretTests
{
    [Fact]
    public async Task No_secret_reaches_a_log_line_an_outbox_row_an_event_or_an_audit_entry()
    {
        const string Password = "first-password-6d1f";
        const string NewPassword = "second-password-9b2e";
        await using var database = await TestDatabase.CreateAsync();
        await using var host = await TestHost.StartAsync(database.ConnectionString);

        var (token, _) = await host.RegisterAsync("secretive", Password);
        await host.LoginAsync("secretive@example.com", Password);
        var wrong = await host.Client.PostAsync("/api/users/login", System.Net.Http.Json.JsonContent.Create(new { user = new { email = "secretive@example.com", password = NewPassword } }));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.SendAsync(HttpMethod.Put, "/api/user", token, new { user = new { password = NewPassword, bio = "changed" } })).StatusCode);
        await host.LoginAsync("secretive@example.com", NewPassword);

        // The audit module writes its entries from the outbox, after the commit.
        var audit = await WaitForAsync(database, "SELECT \"Json\" FROM eolent_audit_entries WHERE \"ResourceType\" = 'Conduit.Account'", 3);
        var outbox = await database.TextsAsync("SELECT \"Type\" || ' ' || \"Json\" || ' ' || coalesce(\"LastError\", '') FROM eolent_outbox");
        var hashes = await database.TextsAsync("SELECT \"PasswordHash\" FROM conduit_accounts");
        Assert.NotEmpty(outbox);
        Assert.NotEmpty(host.Logs.Lines);

        var secrets = new List<string> { Password, NewPassword, TestHost.SigningKey, TestHost.ModeratorPassword };
        secrets.AddRange(hashes);
        secrets.AddRange(hashes.Select(static h => h.Split('$')[3]));
        secrets.AddRange(hashes.Select(static h => h.Split('$')[2]));
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(host.Logs.Lines, line => line.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(outbox, row => row.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(audit, entry => entry.Contains(secret, StringComparison.Ordinal));
        }

        // The creation of the account is audited, with the hash redacted; the change of the password says only that it changed.
        var created = audit.Select(static j => System.Text.Json.Nodes.JsonNode.Parse(j)!).Where(static e => e["kind"]!.GetValue<string>() == "create")
            .Single(e => e["changes"]!.AsArray().Any(c => c!["path"]!.GetValue<string>() == "/username" && c["new"]?.GetValue<string>() == "secretive"));
        var hash = created["changes"]!.AsArray().Single(static c => c!["path"]!.GetValue<string>() == "/passwordHash")!;
        Assert.True(hash["redacted"]!.GetValue<bool>());
        Assert.Null(hash["new"]);
        var update = audit.Select(static j => System.Text.Json.Nodes.JsonNode.Parse(j)!).First(static e => e["kind"]!.GetValue<string>() == "update" && e["changes"]!.AsArray().Any(static c => c!["path"]!.GetValue<string>() == "/passwordHash"));
        Assert.True(update["changes"]!.AsArray().Single(static c => c!["path"]!.GetValue<string>() == "/passwordHash")!["redacted"]!.GetValue<bool>());
    }

    [Fact]
    public async Task The_manifest_lists_the_hash_as_sensitive_and_the_audit_covers_the_RealWorld_namespace()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var catalog = (Eolent.Kernel.Modules.IModuleCatalog)host.App.Services.GetService(typeof(Eolent.Kernel.Modules.IModuleCatalog))!;
        Assert.Equal("RealWorld.Conduit.", catalog.RootOf("conduit"));
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(await System.IO.File.ReadAllTextAsync(System.IO.Path.Combine(TestHost.ContentRoot(), "..", "RealWorld.Conduit", "RealWorld.Conduit.Api", "module.json")))!;
        var account = manifest["entities"]!.AsArray().Single(static e => e!["name"]!.GetValue<string>() == "Account")!;
        Assert.Contains(account["sensitiveProperties"]!.AsArray(), static p => p!.GetValue<string>() == "passwordHash");
        Assert.True(account["auditing"]!.GetValue<bool>());

        // The bootstrap's moderator is an audited creation too.
        var entries = await WaitForAsync(database, "SELECT \"Json\" FROM eolent_audit_entries WHERE \"ResourceType\" = 'Conduit.Account' AND \"Kind\" = 'create'", 1);
        Assert.Contains("\"redacted\":true", entries.Single(), StringComparison.Ordinal);
    }

    private static async Task<List<string>> WaitForAsync(TestDatabase database, string sql, int count)
    {
        for (var attempt = 0; ; attempt++)
        {
            var rows = await database.TextsAsync(sql);
            if (rows.Count >= count || attempt > 100)
            {
                Assert.True(rows.Count >= count, $"Expected {count} rows of: {sql}");
                return rows;
            }

            await Task.Delay(100);
        }
    }
}
