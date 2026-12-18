using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Questline.Components.Pages;
using Questline.Components.Shared;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>The lead's Awards section in the project editor and the Requests page, on a seeded temporary SQLite file.</summary>
public class LeadAwardsPagesTests : BunitContext, IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");
    private readonly ChosenUserService _user = new();
    private readonly int _demoId;

    public LeadAwardsPagesTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ProgressNotifier>();
        Services.AddScoped<MissionCompletionService>();
        Services.AddScoped<QuizService>();
        Services.AddScoped<ProjectEditorService>();
        Services.AddScoped<EnrollmentService>();
        Services.AddScoped<AwardService>();
        Services.AddScoped<QuestStateService>();
        Services.AddSingleton<CurrentUserService>(_user);

        using var db = Db();
        DemoSeeder.EnsureSeeded(db, TimeProvider.System);
        _demoId = db.Projects.Single(p => p.Name == DemoSeeder.DemoProjectName).Id;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's inputs register services that can only be disposed asynchronously.
    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private static string Input(string testId) => $"input[data-testid={testId}], [data-testid={testId}] input";

    private QuestlineDbContext Db() => Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();

    private IRenderedComponent<ProjectEditor> RenderEditor()
    {
        var cut = Render<ProjectEditor>(p => p.Add(x => x.ProjectId, _demoId));
        cut.WaitForElement("[data-testid=awards]");
        return cut;
    }

    private IRenderedComponent<Requests> RenderRequests()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/requests?project={_demoId}");
        var cut = Render<Requests>();
        cut.WaitForElement("[data-testid=pending]");
        return cut;
    }

    private void SetAwardsEnabled(bool enabled)
    {
        using var db = Db();
        db.Projects.Single(p => p.Id == _demoId).AwardsEnabled = enabled;
        db.SaveChanges();
    }

    private bool AwardsEnabled()
    {
        using var db = Db();
        return db.Projects.Single(p => p.Id == _demoId).AwardsEnabled;
    }

    [Fact]
    public void Turning_awards_on_saves_it_and_survives_a_reload()
    {
        SetAwardsEnabled(false);
        var cut = RenderEditor();
        Assert.False(cut.Find(Input("awards-enabled")).HasAttribute("checked"));

        cut.Find(Input("awards-enabled")).Change(true);

        cut.WaitForAssertion(() => Assert.True(AwardsEnabled()));
        var reloaded = RenderEditor();
        Assert.True(reloaded.Find(Input("awards-enabled")).HasAttribute("checked"));
    }

    [Fact]
    public void Turning_awards_off_asks_first_and_leaves_pending_requests_alone()
    {
        var cut = RenderEditor();

        cut.Find(Input("awards-enabled")).Change(false);

        cut.WaitForElement("[data-testid=confirm-awards-off]");
        Assert.True(AwardsEnabled());

        cut.Find("[data-testid=confirm-awards-off-yes]").Click();

        cut.WaitForAssertion(() => Assert.False(AwardsEnabled()));
        Assert.Empty(cut.FindAll("[data-testid=confirm-awards-off]"));
        using var db = Db();
        Assert.Contains(db.Redemptions, r => r.Status == RedemptionStatus.Requested);
    }

    [Theory]
    [InlineData("", "100", "An award needs a name.")]
    [InlineData("Sticker", "0", "An award must cost between 1 and 10000 XP.")]
    public void An_invalid_award_shows_the_rule_message_and_saves_nothing(string name, string cost, string message)
    {
        var cut = RenderEditor();
        int count;
        using (var db = Db()) count = db.Awards.Count();

        cut.Find("[data-testid=add-award]").Click();
        cut.Find(Input("award-name")).Change(name);
        cut.Find(Input("award-cost")).Change(cost);
        cut.Find("[data-testid=save-award]").Click();

        cut.WaitForAssertion(() => Assert.Contains(message, cut.Find("[data-testid=awards] [data-testid=error]").TextContent));
        using (var db = Db()) Assert.Equal(count, db.Awards.Count());
    }

    [Fact]
    public void A_new_award_is_listed_with_its_cost_and_unlimited_stock_then_edited_archived_and_restored()
    {
        var cut = RenderEditor();

        cut.Find("[data-testid=add-award]").Click();
        cut.Find(Input("award-icon")).Change("🧁");
        cut.Find(Input("award-name")).Change("Cupcake");
        cut.Find("textarea[data-testid=award-description]").Change("A sweet treat.");
        cut.Find(Input("award-cost")).Change("50");
        cut.Find("[data-testid=save-award]").Click();

        Award award;
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid=award-form]")));
        using (var db = Db()) award = db.Awards.Single(a => a.Name == "Cupcake");
        Assert.Equal(("🧁", "A sweet treat.", 50, (int?)null), (award.Icon, award.Description, award.XpCost, award.Stock));
        var row = $"[data-testid=award-{award.Id}]";
        Assert.Contains("50 XP · stock: unlimited", cut.Find(row).TextContent);

        cut.Find($"{row} [data-testid=edit-award]").Click();
        cut.Find(Input("award-cost")).Change("75");
        cut.Find(Input("award-stock")).Change("3");
        cut.Find("[data-testid=save-award]").Click();
        cut.WaitForAssertion(() => Assert.Contains("75 XP · stock: 3", cut.Find(row).TextContent));

        cut.Find($"{row} [data-testid=archive-award]").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find($"[data-testid=archived-awards] {row} [data-testid=archived]")));
        using (var db = Db()) Assert.False(db.Awards.Single(a => a.Id == award.Id).IsActive);

        cut.Find($"{row} [data-testid=restore-award]").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll($"[data-testid=archived-awards] {row}")));
        Assert.Empty(cut.FindAll($"{row} [data-testid=archived]"));
        using (var db = Db()) Assert.True(db.Awards.Single(a => a.Id == award.Id).IsActive);
    }

    [Fact]
    public void Requests_lists_pending_requests_oldest_first_and_resolved_ones_in_history()
    {
        using (var db = Db())
        {
            // Jamie asks for a coffee now, after Riley's seeded request for a hoodie a day ago.
            var jamie = db.Enrollments.Single(e => e.Newcomer!.Name == "Jamie Chen");
            var coffee = db.Awards.Single(a => a.Name == "Coffee with the team");
            db.Redemptions.Add(new Redemption
            {
                EnrollmentId = jamie.Id, AwardId = coffee.Id, XpCost = coffee.XpCost,
                Status = RedemptionStatus.Requested, RequestedAt = DateTimeOffset.UtcNow,
            });
            db.SaveChanges();
        }
        var cut = RenderRequests();

        Assert.Equal(["Riley Novak", "Jamie Chen"], cut.FindAll("[data-testid=request-newcomer]").Select(c => c.TextContent));
        Assert.Contains("Company hoodie", cut.FindAll("[data-testid=request-award]")[0].TextContent);
        Assert.Contains("1000 XP", cut.Find("[data-testid=pending]").TextContent);
        Assert.Equal(["Delivered"], cut.FindAll("[data-testid=history-status]").Select(c => c.TextContent));
    }

    [Fact]
    public void Delivering_a_request_with_a_note_moves_it_to_history()
    {
        var cut = RenderRequests();

        cut.Find(Input("request-note")).Input("Left on your desk");
        cut.Find("[data-testid=deliver]").Click();

        cut.WaitForElement("[data-testid=no-requests]");
        Assert.Equal(["Delivered", "Delivered"], cut.FindAll("[data-testid=history-status]").Select(c => c.TextContent));
        Assert.Contains(cut.FindAll("[data-testid=history-note]"), n => n.TextContent == "Left on your desk");
    }

    [Fact]
    public async Task Rejecting_a_request_moves_it_to_history_and_refunds_the_xp()
    {
        int enrollmentId;
        using (var db = Db()) enrollmentId = db.Redemptions.Single(r => r.Status == RedemptionStatus.Requested).EnrollmentId;
        var quests = Services.GetRequiredService<QuestStateService>();
        var before = (await quests.GetAsync(enrollmentId))!.AvailableXp;
        var cut = RenderRequests();

        cut.Find(Input("request-note")).Input("Out of hoodies");
        cut.Find("[data-testid=reject]").Click();

        cut.WaitForElement("[data-testid=no-requests]");
        Assert.Contains(cut.FindAll("[data-testid=history-status]"), s => s.TextContent == "Rejected");
        Assert.Contains(cut.FindAll("[data-testid=history-note]"), n => n.TextContent == "Out of hoodies");
        Assert.Equal(before + 1000, (await quests.GetAsync(enrollmentId))!.AvailableXp);
    }

    [Theory]
    [InlineData("deliver", RedemptionStatus.Delivered)]
    [InlineData("reject", RedemptionStatus.Rejected)]
    public void A_request_for_an_archived_award_is_marked_and_can_still_be_resolved(string button, RedemptionStatus status)
    {
        var cut = RenderRequests();
        Assert.Empty(cut.FindAll("[data-testid=request-award] [data-testid=archived]"));
        using (var db = Db())
        {
            db.Redemptions.Include(r => r.Award).Single(r => r.Status == RedemptionStatus.Requested).Award!.IsActive = false;
            db.SaveChanges();
        }
        cut = RenderRequests();

        Assert.NotNull(cut.Find("[data-testid=request-award] [data-testid=archived]"));
        cut.Find($"[data-testid={button}]").Click();

        cut.WaitForElement("[data-testid=no-requests]");
        Assert.Contains(cut.FindAll("[data-testid=history-status]"), s => s.TextContent == status.ToString());
    }

    [Fact]
    public void Template_projects_have_no_awards_section()
    {
        int templateId;
        using (var db = Db()) templateId = db.Projects.First(p => p.IsTemplate).Id;

        var cut = Render<ProjectEditor>(p => p.Add(x => x.ProjectId, templateId));

        cut.WaitForElement("[data-testid=level-1]");
        Assert.Empty(cut.FindAll("[data-testid=awards]"));
    }

    [Theory]
    [InlineData(UserRole.Buddy)]
    [InlineData(UserRole.Newcomer)]
    public void Other_roles_are_sent_away_from_the_lead_awards_pages(UserRole role)
    {
        _user.User = new User { Name = "Not a lead", Role = role };
        var navigation = Services.GetRequiredService<NavigationManager>();

        var requests = Render<Requests>();
        Assert.Equal(navigation.BaseUri, navigation.Uri);
        Assert.Empty(requests.FindAll("[data-testid=pending], [data-testid=history]"));

        var editor = Render<ProjectEditor>(p => p.Add(x => x.ProjectId, _demoId));
        Assert.Empty(editor.FindAll("[data-testid=awards]"));
    }

    private class ChosenUserService() : CurrentUserService(null!, null!, null!)
    {
        public User User { get; set; } = new() { Name = "Lead", Role = UserRole.Lead };
        public override Task<User?> GetAsync() => Task.FromResult<User?>(User);
    }
}
