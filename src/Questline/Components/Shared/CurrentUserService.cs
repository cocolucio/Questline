using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.EntityFrameworkCore;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Components.Shared;

/// <summary>
/// The user chosen in the picker, kept in ProtectedSessionStorage (per browser tab).
/// Scoped per circuit; needs JS interop, so prerendering is off.
/// </summary>
public class CurrentUserService(ProtectedSessionStorage storage, IDbContextFactory<QuestlineDbContext> dbFactory,
    ILogger<CurrentUserService> logger)
{
    private const string Key = "questline-user-id";
    private Task<User?>? _user;

    public event Action? Changed;

    public virtual Task<User?> GetAsync() => _user ??= LoadAsync();

    public async Task SetAsync(User user)
    {
        await storage.SetAsync(Key, user.Id);
        _user = Task.FromResult<User?>(user);
        Changed?.Invoke();
    }

    public async Task ClearAsync()
    {
        await storage.DeleteAsync(Key);
        _user = Task.FromResult<User?>(null);
        Changed?.Invoke();
    }

    private async Task<User?> LoadAsync()
    {
        ProtectedBrowserStorageResult<int> stored;
        try
        {
            stored = await storage.GetAsync<int>(Key);
        }
        catch (Exception e) when (e is CryptographicException or FormatException or JsonException)
        {
            // Data protection keys are not persisted, so a tab's value from before a restart can't be read.
            logger.LogWarning(e, "Could not read the saved user; treating it as no user chosen");
            await storage.DeleteAsync(Key);
            return null;
        }
        if (!stored.Success) return null;
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Users.FindAsync(stored.Value);
    }
}
