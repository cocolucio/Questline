using Bunit;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Questline.Components.Shared;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>Drives the real CurrentUserService on a ProtectedSessionStorage backed by bUnit's JS interop.</summary>
public class CurrentUserServiceTests : BunitContext
{
    private const string Key = "questline-user-id";
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");

    public CurrentUserServiceTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));

        using var db = Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();
        DemoSeeder.EnsureSeeded(db, TimeProvider.System);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private ProtectedSessionStorage NewStorage(IDataProtectionProvider keys) => new(JSInterop.JSRuntime, keys);

    private CurrentUserService NewService(ProtectedSessionStorage storage) => new(
        storage,
        Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>(),
        NullLogger<CurrentUserService>.Instance);

    /// <summary>The value ProtectedSessionStorage writes to sessionStorage for the given id and keys.</summary>
    private async Task<string> ProtectedValue(IDataProtectionProvider keys, int userId)
    {
        await NewStorage(keys).SetAsync(Key, userId);
        var written = JSInterop.Invocations["sessionStorage.setItem"].Last();
        return (string)written.Arguments[1]!;
    }

    [Theory]
    [InlineData(true)]  // written with other keys, as before a restart
    [InlineData(false)] // not even base64
    public async Task An_unreadable_saved_user_is_no_user_and_is_removed(bool otherKeys)
    {
        var saved = otherKeys ? await ProtectedValue(new EphemeralDataProtectionProvider(), 1) : "not a protected value!";
        JSInterop.Setup<string>("sessionStorage.getItem", Key).SetResult(saved);

        var user = await NewService(NewStorage(new EphemeralDataProtectionProvider())).GetAsync();

        Assert.Null(user);
        var removed = JSInterop.VerifyInvoke("sessionStorage.removeItem");
        Assert.Equal(Key, removed.Arguments[0]);
    }

    [Fact]
    public async Task A_valid_saved_id_returns_that_user()
    {
        var keys = new EphemeralDataProtectionProvider();
        JSInterop.Setup<string>("sessionStorage.getItem", Key).SetResult(await ProtectedValue(keys, 1));

        var user = await NewService(NewStorage(keys)).GetAsync();

        Assert.NotNull(user);
        Assert.Equal(1, user.Id);
        JSInterop.VerifyNotInvoke("sessionStorage.removeItem");
    }
}
