using System.Threading.Tasks;

namespace RealWorld.Host.Tests;

/// <summary>One Production host on a database of its own, shared by the tests of a class.</summary>
public sealed class HostFixture : IAsyncLifetime
{
    public TestDatabase Database { get; private set; } = null!;

    public TestHost Host { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Database = await TestDatabase.CreateAsync();
        Host = await TestHost.StartAsync(Database.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        await Host.DisposeAsync();
        await Database.DisposeAsync();
    }

    public Task<string> ModeratorTokenAsync() => Host.LoginAsync(TestHost.ModeratorEmail, TestHost.ModeratorPassword);
}
