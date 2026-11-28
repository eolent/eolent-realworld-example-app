using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace RealWorld.Integration.Tests;

/// <summary>
/// The application that dev/up.sh started (RW_BASE_URL, default http://localhost:8000) and its database (RW_DB, default the development container on port 54329).
/// These tests need it running: the harness and CI start dev/up.sh before them.
/// </summary>
internal static class App
{
    public static readonly string BaseUrl = Environment.GetEnvironmentVariable("RW_BASE_URL") ?? "http://localhost:8000";

    public static readonly string Database = Environment.GetEnvironmentVariable("RW_DB") ?? "Host=localhost;Port=54329;Username=postgres;Password=postgres;Database=realworld_dev";

    public const string ModeratorEmail = "moderator@conduit.local";

    public const string ModeratorPassword = "moderator-password-dev";

    public static readonly HttpClient Http = new() { BaseAddress = new Uri(BaseUrl), Timeout = TimeSpan.FromSeconds(60) };

    public static string Root
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RealWorld.slnx")))
            {
                directory = directory.Parent;
            }

            return directory?.FullName ?? throw new InvalidOperationException("RealWorld.slnx not found");
        }
    }

    public static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..Math.Min(prefix.Length + 16, prefix.Length + 32)];

    public static async Task<Response> SendAsync(HttpMethod method, string path, object? body = null, string? token = null, string scheme = "Token", IDictionary<string, string>? headers = null, string contentType = "application/json")
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(scheme, token);
        }

        foreach (var (k, v) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.TryAddWithoutValidation(k, v);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body is string s ? s : JsonSerializer.Serialize(body), Encoding.UTF8, contentType);
        }

        using var response = await Http.SendAsync(request).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        return new Response((int)response.StatusCode, text, response.Headers.ETag?.Tag, response.Content.Headers.ContentType?.MediaType);
    }

    public static Task<Response> GetAsync(string path, string? token = null) => SendAsync(HttpMethod.Get, path, token: token);

    public static Task<Response> PostAsync(string path, object? body, string? token = null) => SendAsync(HttpMethod.Post, path, body, token);

    public static Task<Response> PutAsync(string path, object? body, string? token = null) => SendAsync(HttpMethod.Put, path, body, token);

    public static Task<Response> DeleteAsync(string path, string? token = null) => SendAsync(HttpMethod.Delete, path, token: token);

    public static async Task<User> RegisterAsync(string prefix = "u", string password = "password123")
    {
        var name = Unique(prefix);
        var r = await PostAsync("/api/users", new { user = new { username = name, email = name + "@test.local", password } }).ConfigureAwait(false);
        Assert.Equal(201, r.Status);
        return new User(name, name + "@test.local", r.Json["user"]!["token"]!.GetValue<string>(), password);
    }

    public static async Task<string> LoginAsync(string email, string password)
    {
        var r = await PostAsync("/api/users/login", new { user = new { email, password } }).ConfigureAwait(false);
        Assert.Equal(200, r.Status);
        return r.Json["user"]!["token"]!.GetValue<string>();
    }

    public static Task<string> ModeratorAsync() => LoginAsync(ModeratorEmail, ModeratorPassword);

    public static async Task<Guid> AccountIdAsync(string username)
    {
        await using var db = new NpgsqlConnection(Database);
        await db.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand("select \"Id\" from conduit_accounts where \"Username\" = @u", db);
        command.Parameters.AddWithValue("u", username);
        return (Guid)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    public static async Task<object?> ScalarAsync(string sql, string? connection = null, params (string Name, object Value)[] parameters)
    {
        await using var db = new NpgsqlConnection(connection ?? Database);
        await db.OpenAsync().ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, db);
        foreach (var (n, v) in parameters)
        {
            command.Parameters.AddWithValue(n, v);
        }

        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    public static async Task<string> CreateArticleAsync(string token, string title = "Title", string[]? tags = null)
    {
        var r = await PostAsync("/api/articles", new { article = new { title, description = "d", body = "b", tagList = tags ?? [] } }, token).ConfigureAwait(false);
        Assert.Equal(201, r.Status);
        return r.Json["article"]!["slug"]!.GetValue<string>();
    }

    public static async Task<Guid> ArticleIdAsync(string slug) => (Guid)(await ScalarAsync("select \"Id\" from conduit_articles where \"Slug\" = @s", null, ("s", slug)).ConfigureAwait(false))!;

    /// <summary>Waits until the kernel's cache of effective permissions (2 s in this host) has expired.</summary>
    public static Task GrantsSettleAsync() => Task.Delay(2500);
}

internal sealed record User(string Username, string Email, string Token, string Password);

internal sealed record Response(int Status, string Text, string? ETag, string? ContentType)
{
    public JsonNode Json => JsonNode.Parse(Text) ?? throw new InvalidOperationException("empty body");
}

/// <summary>A host process started from the built host (src/RealWorld.Host/bin/Debug/net10.0), with its own environment and port.</summary>
internal sealed class HostProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _output = new();

    private HostProcess(Process process, int port)
    {
        _process = process;
        Port = port;
    }

    public int Port { get; }

    public string Output
    {
        get
        {
            lock (_output)
            {
                return _output.ToString();
            }
        }
    }

    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    public static HostProcess Start(IDictionary<string, string?> environment, params string[] args)
    {
        var port = FreePort();
        var root = App.Root;
        var info = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = root,
        };
        info.ArgumentList.Add(Path.Combine(root, "src", "RealWorld.Host", "bin", "Debug", "net10.0", "RealWorld.Host.dll"));
        info.ArgumentList.Add("--contentRoot");
        info.ArgumentList.Add(Path.Combine(root, "src", "RealWorld.Host"));
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        info.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
        info.Environment.Remove("Jwt__SigningKey");
        info.Environment.Remove("Conduit__Bootstrap__Moderator__Password");
        foreach (var (k, v) in environment)
        {
            if (v is null)
            {
                info.Environment.Remove(k);
            }
            else
            {
                info.Environment[k] = v;
            }
        }

        var process = new Process { StartInfo = info };
        var host = new HostProcess(process, port);
        process.OutputDataReceived += (_, e) => host.Append(e.Data);
        process.ErrorDataReceived += (_, e) => host.Append(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return host;
    }

    /// <summary>True when the host answers /health/live, false when it exited first.</summary>
    public async Task<bool> WaitUntilLiveAsync(TimeSpan timeout)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (_process.HasExited)
            {
                return false;
            }

            try
            {
                using var response = await client.GetAsync(new Uri($"http://127.0.0.1:{Port}/health/live")).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return true;
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException)
            {
            }

            await Task.Delay(250).ConfigureAwait(false);
        }

        return false;
    }

    public async Task<int> WaitForExitAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        await _process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        return _process.ExitCode;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync().ConfigureAwait(false);
        }

        _process.Dispose();
    }

    private void Append(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_output)
        {
            _output.AppendLine(line);
        }
    }
}

/// <summary>A database of its own on the development PostgreSQL, migrated, dropped at the end.</summary>
internal sealed class ScratchDatabase : IAsyncDisposable
{
    private ScratchDatabase(string name, string connection)
    {
        Name = name;
        Connection = connection;
    }

    public string Name { get; }

    public string Connection { get; }

    public static async Task<ScratchDatabase> CreateAsync()
    {
        var name = "rw_test_" + Guid.NewGuid().ToString("N")[..12];
        await App.ScalarAsync($"create database {name}").ConfigureAwait(false);
        var builder = new NpgsqlConnectionStringBuilder(App.Database) { Database = name };
        var db = new ScratchDatabase(name, builder.ConnectionString);
        await using var migrate = HostProcess.Start(new Dictionary<string, string?> { ["ASPNETCORE_ENVIRONMENT"] = "Production", ["APP_CONNECTION"] = db.Connection }, "--migrate");
        Assert.Equal(0, await migrate.WaitForExitAsync(TimeSpan.FromMinutes(2)).ConfigureAwait(false));
        return db;
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await App.ScalarAsync($"drop database if exists {Name} with (force)").ConfigureAwait(false);
    }
}
