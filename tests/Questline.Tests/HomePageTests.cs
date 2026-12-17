using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Questline.Components.Pages;
using Questline.Components.Shared;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>Renders the home page on a seeded temporary SQLite file.</summary>
public class HomePageTests : BunitContext
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");

    public HomePageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
        Services.AddSingleton(new CurrentUserService(null!, null!, null!));

        using var db = Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();
        DemoSeeder.EnsureSeeded(db, TimeProvider.System);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public void Shows_the_demo_banner_role_descriptions_and_walkthrough()
    {
        var cut = Render<Home>();

        var banner = cut.Find("[data-testid=demo-banner]").TextContent;
        Assert.Contains("demo, so there is no login", banner);
        Assert.Contains("reset when the server restarts", banner);
        Assert.Contains("not configured", banner);
        Assert.Contains("fictional", banner);

        var descriptions = cut.FindAll("[data-testid=role-description]").Select(d => d.TextContent).ToList();
        Assert.Contains("Follows the quest map and completes missions.", descriptions);
        Assert.Contains("Reviews and approves manual missions.", descriptions);
        Assert.Contains("Creates projects, edits missions and enrolls newcomers.", descriptions);

        var steps = cut.FindAll("[data-testid=walkthrough] li");
        Assert.Equal(4, steps.Count);
        Assert.Contains("Sam Ortiz", steps[0].TextContent);

        Assert.Equal("/help", cut.Find("[data-testid=help-link]").GetAttribute("href"));
    }

    [Fact]
    public void Choosing_a_role_keeps_the_banner_and_lists_its_users()
    {
        var cut = Render<Home>();

        cut.FindAll(".cursor-pointer")[2].Click(); // Newcomer, Lead, Buddy

        cut.WaitForAssertion(() => Assert.Contains("Sam Ortiz", cut.Markup));
        Assert.Single(cut.FindAll("[data-testid=demo-banner]"));
        Assert.Contains("Choose another role", cut.Markup);
    }
}
