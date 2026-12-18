using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Questline.Components.Layout;
using Questline.Components.Pages;
using Questline.Components.Shared;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>The newcomer's Awards page and navigation button, with the real services on a seeded temporary SQLite file.</summary>
public class AwardsPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");
    private readonly ChosenUserService _currentUser = new();

    public AwardsPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ProgressNotifier>();
        Services.AddScoped<MissionCompletionService>();
        Services.AddScoped<QuestStateService>();
        Services.AddScoped<AwardService>();
        Services.AddSingleton<CurrentUserService>(_currentUser);

        using var db = Db();
        DemoSeeder.EnsureSeeded(db, TimeProvider.System);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private QuestlineDbContext Db() => Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();

    private async Task<int> ChooseAsync(string name)
    {
        await using var db = Db();
        var enrollment = await db.Enrollments.Include(e => e.Newcomer).SingleAsync(e => e.Newcomer!.Name == name);
        _currentUser.User = enrollment.Newcomer;
        return enrollment.Id;
    }

    private async Task<int> AwardIdAsync(string name)
    {
        await using var db = Db();
        return await db.Awards.Where(a => a.Name == name).Select(a => a.Id).SingleAsync();
    }

    /// <summary>Changes the demo project directly, without the notification a service would raise.</summary>
    private async Task EditDemoAsync(Action<Project> edit)
    {
        await using var db = Db();
        edit(await db.Projects.Include(p => p.Awards).SingleAsync(p => p.Name == DemoSeeder.DemoProjectName));
        await db.SaveChangesAsync();
    }

    private IRenderedComponent<Awards> RenderShop()
    {
        var cut = Render<Awards>();
        cut.WaitForElement("[data-testid=balance]");
        return cut;
    }

    private static string Card(int awardId) => $"[data-testid=award-{awardId}]";

    [Fact]
    public async Task Lists_the_active_awards_with_icon_name_description_cost_and_stock()
    {
        await ChooseAsync("Jamie Chen");
        var cut = RenderShop();

        Assert.Contains("300 to spend", cut.Find("[data-testid=balance]").TextContent);
        var cap = cut.Find(Card(await AwardIdAsync("Company cap"))).TextContent;
        Assert.Contains("🧢 Company cap", cap);
        Assert.Contains("A cap with the company logo.", cap);
        Assert.Contains("250 XP", cap);
        Assert.Contains("9 left", cap);
        Assert.Contains("Unlimited", cut.Find(Card(await AwardIdAsync("Coffee with the team"))).TextContent);
        Assert.Equal(4, cut.FindAll("[data-testid=redeem]").Count);
    }

    [Fact]
    public async Task An_award_costing_more_than_the_balance_or_out_of_stock_is_disabled_with_the_reason()
    {
        await EditDemoAsync(p => p.Awards.Single(a => a.Name == "Company cap").Stock = 0);
        await ChooseAsync("Jamie Chen");
        var cut = RenderShop();

        var mug = cut.Find(Card(await AwardIdAsync("Company mug")));
        Assert.True(mug.QuerySelector("[data-testid=redeem]")!.HasAttribute("disabled"));
        Assert.Contains("You need 100 more XP", mug.QuerySelector("[data-testid=reason]")!.TextContent);

        var cap = cut.Find(Card(await AwardIdAsync("Company cap")));
        Assert.True(cap.QuerySelector("[data-testid=redeem]")!.HasAttribute("disabled"));
        Assert.Contains("out of stock", cap.QuerySelector("[data-testid=reason]")!.TextContent);

        var coffee = cut.Find(Card(await AwardIdAsync("Coffee with the team")));
        Assert.False(coffee.QuerySelector("[data-testid=redeem]")!.HasAttribute("disabled"));
        Assert.Null(coffee.QuerySelector("[data-testid=reason]"));
    }

    [Fact]
    public async Task Redeeming_confirms_then_lowers_available_xp_on_the_page_and_the_quest_map_but_not_total_xp()
    {
        var enrollmentId = await ChooseAsync("Jamie Chen");
        var capId = await AwardIdAsync("Company cap");
        var map = Render<QuestMap>();
        map.WaitForElement("[data-testid=available-xp]");
        var cut = RenderShop();

        cut.Find($"{Card(capId)} [data-testid=redeem]").Click();
        var confirm = cut.Find($"{Card(capId)} [data-testid=confirm]").TextContent;
        Assert.Contains("250 XP", confirm);
        Assert.Contains("50 XP left", confirm);
        cut.Find($"{Card(capId)} [data-testid=confirm-redeem]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("⭐ 300 XP", cut.Find("[data-testid=balance]").TextContent);
            Assert.Contains("50 to spend", cut.Find("[data-testid=balance]").TextContent);
            Assert.Contains("8 left", cut.Find(Card(capId)).TextContent);
            var request = cut.Find("[data-testid=my-requests] tbody tr");
            Assert.Contains("Company cap", request.TextContent);
            Assert.Contains("250 XP", request.TextContent);
            Assert.Contains("Requested", request.TextContent);
        });
        map.WaitForAssertion(() =>
        {
            Assert.Contains("300 XP", map.Find("[data-testid=total-xp]").TextContent);
            Assert.Contains("50 to spend", map.Find("[data-testid=available-xp]").TextContent);
        });
        Assert.Equal(300, (await Services.GetRequiredService<QuestStateService>().GetAsync(enrollmentId))!.TotalXp);
    }

    [Fact]
    public async Task A_refused_redemption_shows_the_rule_message_and_refreshes_the_page()
    {
        await ChooseAsync("Jamie Chen");
        var capId = await AwardIdAsync("Company cap");
        var cut = RenderShop();

        cut.Find($"{Card(capId)} [data-testid=redeem]").Click();
        // The last cap goes to someone else meanwhile.
        await EditDemoAsync(p => p.Awards.Single(a => a.Id == capId).Stock = 0);
        cut.Find($"{Card(capId)} [data-testid=confirm-redeem]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Company cap is out of stock.", cut.Find("[data-testid=error]").TextContent);
            Assert.True(cut.Find($"{Card(capId)} [data-testid=redeem]").HasAttribute("disabled"));
            Assert.Contains("300 to spend", cut.Find("[data-testid=balance]").TextContent);
        });
        Assert.Empty(cut.FindAll("[data-testid=my-requests]"));
    }

    [Fact]
    public async Task My_requests_update_live_when_a_lead_resolves_one()
    {
        await ChooseAsync("Riley Novak");
        var cut = RenderShop();

        var rows = cut.FindAll("[data-testid=my-requests] tbody tr");
        Assert.Equal(2, rows.Count);
        Assert.Contains("Company hoodie", rows[0].TextContent);
        Assert.Contains("Requested", rows[0].TextContent);
        Assert.Contains("Delivered", rows[1].TextContent);
        Assert.Contains("Enjoy it!", rows[1].TextContent);
        Assert.Contains("100 to spend", cut.Find("[data-testid=balance]").TextContent);

        await using (var db = Db())
        {
            var hoodieRequest = await db.Redemptions.SingleAsync(r => r.Status == RedemptionStatus.Requested && r.Award!.Name == "Company hoodie");
            await Services.GetRequiredService<AwardService>().RejectAsync(hoodieRequest.Id, "Out of sizes, sorry");
        }

        cut.WaitForAssertion(() =>
        {
            var first = cut.FindAll("[data-testid=my-requests] tbody tr")[0].TextContent;
            Assert.Contains("Rejected", first);
            Assert.Contains("Out of sizes, sorry", first);
            Assert.Contains("1100 to spend", cut.Find("[data-testid=balance]").TextContent);
        });
    }

    [Fact]
    public async Task With_awards_off_the_page_says_so_and_the_navigation_has_no_awards_button()
    {
        await EditDemoAsync(p => p.AwardsEnabled = false);
        await ChooseAsync("Jamie Chen");

        var cut = Render<Awards>();
        cut.WaitForAssertion(() =>
            Assert.Contains("Awards is not available for your project.", cut.Find("[data-testid=awards-off]").TextContent));
        Assert.Empty(cut.FindAll("[data-testid=balance]"));
        Assert.Empty(cut.FindAll("[data-testid=redeem]"));

        var layout = RenderLayout();
        Assert.Empty(layout.FindAll("[data-testid=awards-nav]"));
    }

    [Fact]
    public async Task With_awards_on_the_newcomers_navigation_has_an_awards_button()
    {
        await ChooseAsync("Jamie Chen");

        var layout = RenderLayout();

        layout.WaitForAssertion(() => Assert.Equal("/awards", layout.Find("[data-testid=awards-nav]").GetAttribute("href")));
    }

    [Theory]
    [InlineData(UserRole.Buddy)]
    [InlineData(UserRole.Lead)]
    public void Leads_and_buddies_are_sent_back_to_the_user_picker(UserRole role)
    {
        _currentUser.User = new User { Name = "Someone", Role = role };
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/awards");

        var cut = Render<Awards>();

        Assert.Equal(navigation.BaseUri, navigation.Uri);
        Assert.DoesNotContain("Awards is not available", cut.Markup);
        Assert.Empty(cut.FindAll("[data-testid=balance]"));
    }

    private IRenderedComponent<MainLayout> RenderLayout() =>
        Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(_ => { })));

    /// <summary>Returns the user the test chose instead of reading ProtectedSessionStorage.</summary>
    private class ChosenUserService() : CurrentUserService(null!, null!, null!)
    {
        public User? User { get; set; }
        public override Task<User?> GetAsync() => Task.FromResult(User);
    }
}
