using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Questline.Components.Layout;
using Questline.Components.Shared;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>The header's "?" button in MainLayout, with and without a chosen user.</summary>
public class HelpButtonTests : BunitContext, IAsyncLifetime
{
    private readonly ChosenUserService _currentUser = new();
    // MainLayout looks up a newcomer's enrollment for the Awards button; an empty in-memory database is enough.
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public HelpButtonTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<CurrentUserService>(_currentUser);
        _connection.Open();
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite(_connection));
        using var db = Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();
        db.Database.EnsureCreated();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await _connection.DisposeAsync();
    }

    private string HelpHref()
    {
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(_ => { })));
        return cut.Find("[data-testid=help-button]").GetAttribute("href")!;
    }

    [Fact]
    public void Links_to_plain_help_without_a_chosen_user() => Assert.Equal("/help", HelpHref());

    [Theory]
    [InlineData(UserRole.Newcomer, "/help?role=newcomer#newcomer")]
    [InlineData(UserRole.Buddy, "/help?role=buddy#buddy")]
    [InlineData(UserRole.Lead, "/help?role=lead#lead")]
    public void Links_to_the_chosen_users_role(UserRole role, string expected)
    {
        _currentUser.User = new User { Name = "Someone", Role = role };
        Assert.Equal(expected, HelpHref());
    }

    private class ChosenUserService() : CurrentUserService(null!, null!, null!)
    {
        public User? User { get; set; }
        public override Task<User?> GetAsync() => Task.FromResult(User);
    }
}
