using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Questline.Components.Missions;
using Questline.Components.Pages;
using Questline.Components.Shared;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>Renders the manual mission panel and the Approvals page on a seeded temporary SQLite file.</summary>
public class ManualMissionUiTests : BunitContext
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");
    private readonly ChosenUserService _currentUser = new();

    public ManualMissionUiTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ProgressNotifier>();
        Services.AddScoped<MissionCompletionService>();
        Services.AddScoped<ManualMissionService>();
        Services.AddScoped<QuestStateService>();
        Services.AddSingleton<CurrentUserService>(_currentUser);

        using var db = Db();
        DemoSeeder.EnsureSeeded(db, TimeProvider.System);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private QuestlineDbContext Db() => Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();

    private ManualMissionService ManualMissions => Services.GetRequiredService<ManualMissionService>();

    /// <summary>A fresh newcomer of the demo buddy, and the first (manual) mission of level 1.</summary>
    private async Task<(Enrollment Enrollment, Mission Mission, User Buddy)> NewEnrollmentAsync(string name)
    {
        await using var db = Db();
        var project = await db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions)
            .SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
        var buddy = await db.Users.SingleAsync(u => u.Role == UserRole.Buddy);
        var enrollment = new Enrollment
        {
            Newcomer = new User { Name = name, Role = UserRole.Newcomer },
            ProjectId = project.Id, BuddyId = buddy.Id, StartedAt = DateTimeOffset.UtcNow,
        };
        db.Add(enrollment);
        await db.SaveChangesAsync();
        return (enrollment, project.Levels.Single(l => l.Order == 1).Missions.Single(m => m.Order == 1), buddy);
    }

    private IRenderedComponent<ManualMissionPanel> RenderPanel(Enrollment enrollment, Mission mission) =>
        Render<ManualMissionPanel>(p => p.Add(x => x.Enrollment, enrollment).Add(x => x.Mission, mission));

    [Fact]
    public async Task Mark_as_done_shows_waiting_for_the_buddy_and_removes_the_button()
    {
        var (enrollment, mission, buddy) = await NewEnrollmentAsync("Panel newcomer");
        var cut = RenderPanel(enrollment, mission);

        cut.WaitForElement("[data-testid=mark-as-done]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.Equal($"Waiting for {buddy.Name}", cut.Find("[data-testid=manual-waiting]").TextContent.Trim());
            Assert.Empty(cut.FindAll("[data-testid=mark-as-done]"));
        });
    }

    [Fact]
    public async Task The_panel_shows_a_rejection_note_and_an_approval_live()
    {
        var (enrollment, mission, buddy) = await NewEnrollmentAsync("Live newcomer");
        await ManualMissions.SubmitAsync(enrollment.Id, mission.Id);
        var cut = RenderPanel(enrollment, mission);
        cut.WaitForElement("[data-testid=manual-waiting]");

        await ManualMissions.RejectAsync(enrollment.Id, mission.Id, buddy.Id, "Book the chat first.");
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Book the chat first.", cut.Find("[data-testid=review-note]").TextContent);
            cut.Find("[data-testid=mark-as-done]");
        });

        await ManualMissions.SubmitAsync(enrollment.Id, mission.Id);
        await ManualMissions.ApproveAsync(enrollment.Id, mission.Id, buddy.Id);
        // The demo mission is due 3 days after the start, so approving it today earns the early bonus.
        var earned = (await Services.GetRequiredService<QuestStateService>().GetAsync(enrollment.Id))!
            .Levels[0].Missions.Single(m => m.Mission.Id == mission.Id).Xp;
        Assert.True(earned > mission.Xp);
        cut.WaitForAssertion(() => Assert.Equal($"Completed: +{earned} XP", cut.Find("[data-testid=manual-completed]").TextContent.Trim()));
    }

    [Fact]
    public async Task Approvals_list_the_buddys_pending_missions_live_and_approving_removes_them()
    {
        var (enrollment, mission, buddy) = await NewEnrollmentAsync("Listed newcomer");
        _currentUser.User = buddy;
        var cut = Render<Approvals>();
        cut.WaitForAssertion(() => Assert.Equal(["Jamie Chen"], cut.FindAll("[data-testid=approval-newcomer]").Select(c => c.TextContent)));

        // Submitted elsewhere (another tab): shows up without a reload.
        await ManualMissions.SubmitAsync(enrollment.Id, mission.Id);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("[data-testid=approval-newcomer]").Count));

        var row = cut.FindAll("tr").Single(r => r.TextContent.Contains("Listed newcomer"));
        row.QuerySelector("[data-testid=approve]")!.Click();

        cut.WaitForAssertion(() => Assert.Equal(["Jamie Chen"], cut.FindAll("[data-testid=approval-newcomer]").Select(c => c.TextContent)));
        var state = (await Services.GetRequiredService<QuestStateService>().GetAsync(enrollment.Id))!;
        Assert.Equal(state.Levels.SelectMany(l => l.Missions).Single(m => m.Mission.Id == mission.Id).Xp, state.TotalXp);
    }

    [Fact]
    public async Task Another_buddy_sees_none_of_these_missions()
    {
        await using (var db = Db())
        {
            var other = new User { Name = "Other buddy", Role = UserRole.Buddy };
            db.Add(other);
            await db.SaveChangesAsync();
            _currentUser.User = other;
        }

        var cut = Render<Approvals>();

        cut.WaitForElement("[data-testid=no-approvals]");
    }

    /// <summary>Returns the user the test chose instead of reading ProtectedSessionStorage.</summary>
    private class ChosenUserService() : CurrentUserService(null!, null!, null!)
    {
        public User? User { get; set; }
        public override Task<User?> GetAsync() => Task.FromResult(User);
    }
}
