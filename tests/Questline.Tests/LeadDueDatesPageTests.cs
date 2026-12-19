using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Questline.Components.Pages;
using Questline.Components.Shared;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>The lead's Due dates switch and per-mission days field in the project editor, on a seeded temporary SQLite file.</summary>
public class LeadDueDatesPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");
    private readonly int _demoId;
    private readonly int _missionId;

    public LeadDueDatesPageTests()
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
        Services.AddSingleton<CurrentUserService>(new LeadUserService());

        using var db = Db();
        DemoSeeder.EnsureSeeded(db, TimeProvider.System);
        _demoId = db.Projects.Single(p => p.Name == DemoSeeder.DemoProjectName).Id;
        _missionId = db.Missions.Where(m => m.Level!.ProjectId == _demoId && m.Level.Order == 1).OrderBy(m => m.Order).First().Id;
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

    private string MissionRow => $"[data-testid=mission-{_missionId}]";

    private QuestlineDbContext Db() => Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();

    private IRenderedComponent<ProjectEditor> RenderEditor()
    {
        var cut = Render<ProjectEditor>(p => p.Add(x => x.ProjectId, _demoId));
        cut.WaitForElement("[data-testid=due-dates]");
        return cut;
    }

    private void Arrange(bool enabled, int? dueDays)
    {
        using var db = Db();
        db.Projects.Single(p => p.Id == _demoId).DueDatesEnabled = enabled;
        db.Missions.Single(m => m.Id == _missionId).DueDays = dueDays;
        db.SaveChanges();
    }

    private bool DueDatesEnabled()
    {
        using var db = Db();
        return db.Projects.Single(p => p.Id == _demoId).DueDatesEnabled;
    }

    private int? StoredDueDays()
    {
        using var db = Db();
        return db.Missions.Single(m => m.Id == _missionId).DueDays;
    }

    private void SaveDueDays(IRenderedComponent<ProjectEditor> cut, string days)
    {
        cut.Find($"{MissionRow} [data-testid=edit-mission]").Click();
        cut.Find(Input("mission-due-days")).Change(days);
        cut.Find("[data-testid=save-mission]").Click();
    }

    [Fact]
    public void Turning_due_dates_on_saves_it_and_shows_the_days_field()
    {
        Arrange(false, null);
        var cut = RenderEditor();
        Assert.False(cut.Find(Input("due-dates-enabled")).HasAttribute("checked"));
        cut.Find($"{MissionRow} [data-testid=edit-mission]").Click();
        Assert.Empty(cut.FindAll(Input("mission-due-days")));

        cut.Find(Input("due-dates-enabled")).Change(true);

        cut.WaitForAssertion(() => Assert.True(DueDatesEnabled()));
        Assert.True(cut.Find(Input("due-dates-enabled")).HasAttribute("checked"));
        cut.Find($"{MissionRow} [data-testid=edit-mission]").Click();
        Assert.NotEmpty(cut.FindAll(Input("mission-due-days")));
    }

    [Fact]
    public void Setting_days_on_a_mission_shows_the_due_day_and_survives_a_reload()
    {
        Arrange(true, null);
        var cut = RenderEditor();

        SaveDueDays(cut, "3");

        cut.WaitForAssertion(() => Assert.Contains("due day 3", cut.Find($"{MissionRow} [data-testid=mission-due]").TextContent));
        Assert.Equal(3, StoredDueDays());
        var reloaded = RenderEditor();
        Assert.Contains("due day 3", reloaded.Find($"{MissionRow} [data-testid=mission-due]").TextContent);
    }

    [Fact]
    public void Clearing_the_days_removes_the_deadline()
    {
        Arrange(true, 3);
        var cut = RenderEditor();
        Assert.NotEmpty(cut.FindAll($"{MissionRow} [data-testid=mission-due]"));

        SaveDueDays(cut, "");

        cut.WaitForAssertion(() => Assert.Null(StoredDueDays()));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll($"{MissionRow} [data-testid=mission-due]")));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("366")]
    public void Out_of_range_days_are_refused_with_the_rule_message(string days)
    {
        Arrange(true, 5);
        var cut = RenderEditor();

        SaveDueDays(cut, days);

        cut.WaitForAssertion(() => Assert.Contains("A deadline must be between 1 and 365 days after the start",
            cut.Find("[data-testid=level-1] [data-testid=error]").TextContent));
        Assert.NotEmpty(cut.FindAll("[data-testid=mission-form]"));
        Assert.Equal(5, StoredDueDays());
    }

    [Fact]
    public void Turning_due_dates_off_asks_first_hides_deadlines_and_keeps_them()
    {
        Arrange(true, 3);
        var cut = RenderEditor();

        cut.Find(Input("due-dates-enabled")).Change(false);
        cut.WaitForElement("[data-testid=confirm-due-dates-off]");
        cut.Find("[data-testid=confirm-due-dates-off-cancel]").Click();

        Assert.Empty(cut.FindAll("[data-testid=confirm-due-dates-off]"));
        Assert.True(DueDatesEnabled());
        Assert.True(cut.Find(Input("due-dates-enabled")).HasAttribute("checked"));
        Assert.NotEmpty(cut.FindAll($"{MissionRow} [data-testid=mission-due]"));

        cut.Find(Input("due-dates-enabled")).Change(false);
        cut.WaitForElement("[data-testid=confirm-due-dates-off]");
        cut.Find("[data-testid=confirm-due-dates-off-yes]").Click();

        cut.WaitForAssertion(() => Assert.False(DueDatesEnabled()));
        Assert.Empty(cut.FindAll("[data-testid=confirm-due-dates-off]"));
        Assert.Empty(cut.FindAll($"{MissionRow} [data-testid=mission-due]"));
        cut.Find($"{MissionRow} [data-testid=edit-mission]").Click();
        Assert.Empty(cut.FindAll(Input("mission-due-days")));
        Assert.Equal(3, StoredDueDays());

        cut.Find(Input("due-dates-enabled")).Change(true);

        cut.WaitForAssertion(() => Assert.Contains("due day 3", cut.Find($"{MissionRow} [data-testid=mission-due]").TextContent));
    }

    private class LeadUserService() : CurrentUserService(null!, null!, null!)
    {
        public override Task<User?> GetAsync() => Task.FromResult<User?>(new User { Name = "Lead", Role = UserRole.Lead });
    }
}
