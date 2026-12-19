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

/// <summary>Renders the quest map with the real quest services on a seeded temporary SQLite file.</summary>
public class QuestMapTests : BunitContext
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");
    private readonly ChosenUserService _currentUser = new();

    public QuestMapTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ProgressNotifier>();
        Services.AddScoped<MissionCompletionService>();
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

    private async Task<(int EnrollmentId, QuestState State)> ChooseAsync(string name)
    {
        await using var db = Db();
        var enrollment = await db.Enrollments.Include(e => e.Newcomer).SingleAsync(e => e.Newcomer!.Name == name);
        _currentUser.User = enrollment.Newcomer;
        return (enrollment.Id, (await Services.GetRequiredService<QuestStateService>().GetAsync(enrollment.Id))!);
    }

    private IRenderedComponent<QuestMap> RenderLoaded()
    {
        var cut = Render<QuestMap>();
        cut.WaitForElement("[data-testid=level-1]");
        return cut;
    }

    private static string[] Classes(IRenderedComponent<QuestMap> cut, int level) =>
        cut.Find($"[data-testid=level-{level}]").ClassList.ToArray();

    [Fact]
    public async Task Mid_quest_newcomer_sees_levels_xp_and_badges_from_the_quest_state()
    {
        var (_, state) = await ChooseAsync("Jamie Chen");
        var cut = RenderLoaded();

        Assert.Equal(5, cut.FindAll("section.level").Count);

        var level1 = cut.Find("[data-testid=level-1]");
        Assert.Contains("completed", level1.ClassList);
        Assert.Contains(state.Levels[0].Level.BadgeIcon, level1.TextContent);

        Assert.Contains("unlocked", Classes(cut, 2));
        var links = cut.FindAll("[data-testid=level-2] a.mission").Select(a => a.GetAttribute("href")).ToList();
        Assert.Equal(state.Levels[1].Missions.Select(m => $"/missions/{m.Mission.Id}"), links);
        Assert.Contains(state.Levels[1].Missions, m => m.Status == MissionStatus.PendingApproval);
        Assert.Single(cut.FindAll("[data-testid=level-2] a.mission.pending"));

        for (var level = 3; level <= 5; level++)
        {
            Assert.Contains("locked", Classes(cut, level));
            Assert.Empty(cut.FindAll($"[data-testid=level-{level}] a"));
        }

        Assert.Contains($"{state.TotalXp} XP", cut.Find("[data-testid=total-xp]").TextContent);
        Assert.Equal($"{state.ProgressPercent}%", cut.Find("[data-testid=progress-percent]").TextContent);
        Assert.Equal(5, cut.FindAll("span.badge").Count);
        Assert.Equal(state.EarnedBadges.Count, cut.FindAll("span.badge.earned").Count);
    }

    [Fact]
    public async Task Completing_level_2_updates_the_open_map_and_animates_the_level_3_unlock()
    {
        var (enrollmentId, state) = await ChooseAsync("Jamie Chen");
        var cut = RenderLoaded();
        Assert.Contains("locked", Classes(cut, 3));

        var toComplete = state.Levels[1].Missions.Where(m => m.Status != MissionStatus.Completed).ToList();
        var completion = Services.GetRequiredService<MissionCompletionService>();
        foreach (var mission in toComplete)
            Assert.Equal(CompletionResult.Completed, await completion.CompleteAsync(enrollmentId, mission.Mission.Id));

        var expectedXp = state.TotalXp + toComplete.Sum(m => m.Xp);
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("unlocked", Classes(cut, 3));
            Assert.Contains("just-unlocked", Classes(cut, 3));
            Assert.Contains("completed", Classes(cut, 2));
            Assert.Contains($"{expectedXp} XP", cut.Find("[data-testid=total-xp]").TextContent);
            Assert.Equal(state.EarnedBadges.Count + 1, cut.FindAll("span.badge.earned").Count);
            Assert.Single(cut.FindAll("span.badge.just-earned"));
        });
    }

    [Fact]
    public async Task Progress_of_another_enrollment_does_not_change_the_map()
    {
        var (jamieEnrollmentId, _) = await ChooseAsync("Jamie Chen");
        var cut = RenderLoaded();
        var before = cut.Markup;

        int otherEnrollmentId, missionId;
        await using (var db = Db())
        {
            // Change Jamie's progress without a notification: a wrongful reload would now show it.
            var pending = await db.Set<MissionProgress>()
                .SingleAsync(p => p.EnrollmentId == jamieEnrollmentId && p.Status == MissionStatus.PendingApproval);
            pending.Status = MissionStatus.Completed;
            await db.SaveChangesAsync();

            var project = await db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions)
                .SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
            var other = new Enrollment
            {
                Newcomer = new User { Name = "Other newcomer", Role = UserRole.Newcomer },
                ProjectId = project.Id,
                StartedAt = DateTimeOffset.UtcNow,
            };
            db.Add(other);
            await db.SaveChangesAsync();
            otherEnrollmentId = other.Id;
            missionId = project.Levels.Single(l => l.Order == 1).Missions.OrderBy(m => m.Order).First().Id;
        }

        var result = await Services.GetRequiredService<MissionCompletionService>().CompleteAsync(otherEnrollmentId, missionId);

        Assert.Equal(CompletionResult.Completed, result);
        Assert.Equal(before, cut.Markup);
    }

    [Fact]
    public async Task With_awards_on_the_header_shows_the_xp_to_spend_beside_total_xp()
    {
        var (_, state) = await ChooseAsync("Riley Novak");
        var cut = RenderLoaded();

        Assert.True(state.AwardsEnabled);
        Assert.Equal(100, state.AvailableXp);
        Assert.Contains($"{state.TotalXp} XP", cut.Find("[data-testid=total-xp]").TextContent);
        Assert.Contains("100 to spend", cut.Find("[data-testid=available-xp]").TextContent);
    }

    [Fact]
    public async Task With_awards_off_the_header_shows_only_total_xp()
    {
        await using (var db = Db())
        {
            var demo = await db.Projects.SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
            demo.AwardsEnabled = false;
            await db.SaveChangesAsync();
        }
        var (_, state) = await ChooseAsync("Riley Novak");
        var cut = RenderLoaded();

        Assert.Contains($"{state.TotalXp} XP", cut.Find("[data-testid=total-xp]").TextContent);
        Assert.Empty(cut.FindAll("[data-testid=available-xp]"));
        Assert.DoesNotContain("to spend", cut.Markup);
    }

    [Fact]
    public async Task Graduated_newcomer_sees_a_link_to_their_graduation_card()
    {
        var (enrollmentId, _) = await ChooseAsync("Riley Novak");
        var cut = RenderLoaded();

        Assert.Equal($"/graduation/{enrollmentId}", cut.Find("[data-testid=quest-complete]").GetAttribute("href"));
    }

    [Fact]
    public async Task Newcomer_without_an_enrollment_sees_the_not_enrolled_notice()
    {
        await using (var db = Db())
        {
            var user = new User { Name = "Unenrolled newcomer", Role = UserRole.Newcomer };
            db.Add(user);
            await db.SaveChangesAsync();
            _currentUser.User = user;
        }

        var cut = Render<QuestMap>();

        cut.WaitForAssertion(() => Assert.Contains("You are not enrolled in a quest yet.", cut.Markup));
        Assert.Empty(cut.FindAll("section.level"));
    }

    /// <summary>
    /// A newcomer who started 6 days ago on the demo project: level 1 done on day 1, "Set up your workstation"
    /// (100 XP, due day 3) so 2 days early, and "Run the project locally" (100 XP, due day 1) done on day 3, so 2 days late.
    /// The quiz (due day 3) is overdue and the walkthrough (due day 7) is still ahead.
    /// </summary>
    private async Task<int> TimedEnrollmentAsync(bool dueDatesEnabled = true)
    {
        await using var db = Db();
        var project = await db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions)
            .SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
        project.DueDatesEnabled = dueDatesEnabled;
        var missions = project.Levels.SelectMany(l => l.Missions).ToList();
        Mission Find(string title) => missions.Single(m => m.Title == title);
        Find("Set up your workstation").DueDays = 3;

        var start = DateTimeOffset.UtcNow.AddDays(-6);
        var newcomer = new User { Name = "Timed newcomer", Role = UserRole.Newcomer };
        var enrollment = new Enrollment { Newcomer = newcomer, ProjectId = project.Id, StartedAt = start };
        foreach (var mission in project.Levels.Single(l => l.Order == 1).Missions)
            enrollment.Progress.Add(Done(mission, start.AddDays(1)));
        enrollment.Progress.Add(Done(Find("Run the project locally"), start.AddDays(3)));
        db.Add(enrollment);
        await db.SaveChangesAsync();
        _currentUser.User = newcomer;
        return enrollment.Id;
    }

    private static MissionProgress Done(Mission mission, DateTimeOffset at) =>
        new() { MissionId = mission.Id, Status = MissionStatus.Completed, SubmittedAt = at, CompletedAt = at };

    private static AngleSharp.Dom.IElement MissionRow(IRenderedComponent<QuestMap> cut, string title) =>
        cut.FindAll(".mission").Single(e => e.TextContent.Contains(title));

    private static string XpOf(AngleSharp.Dom.IElement row) => row.QuerySelector("[data-testid=mission-xp]")!.TextContent;

    [Fact]
    public async Task With_due_dates_on_missions_show_their_date_xp_for_today_and_overdue()
    {
        var enrollmentId = await TimedEnrollmentAsync();
        var state = (await Services.GetRequiredService<QuestStateService>().GetAsync(enrollmentId))!;
        var cut = RenderLoaded();

        var walkthrough = MissionRow(cut, "Architecture walkthrough");
        var due = state.Levels[1].Missions.Single(m => m.Mission.Title == "Architecture walkthrough").DueDate!.Value;
        Assert.Equal($"Due {due.ToString("d MMM yyyy")}", walkthrough.QuerySelector("[data-testid=due-date]")!.TextContent);
        Assert.Equal("+105 XP · 1 day early", XpOf(walkthrough));
        Assert.Null(walkthrough.QuerySelector("[data-testid=overdue]"));

        var quiz = MissionRow(cut, "Architecture quiz");
        Assert.Contains("Overdue", quiz.QuerySelector("[data-testid=overdue]")!.TextContent);
        Assert.Equal("+105 XP · 3 days late", XpOf(quiz));
        Assert.Single(cut.FindAll("[data-testid=overdue]"));
    }

    [Fact]
    public async Task Completed_missions_show_the_xp_they_earned_and_the_total_is_their_sum()
    {
        await TimedEnrollmentAsync();
        var cut = RenderLoaded();

        Assert.StartsWith("+110 XP", XpOf(MissionRow(cut, "Set up your workstation")));
        Assert.Contains("+10 early bonus", XpOf(MissionRow(cut, "Set up your workstation")));
        Assert.StartsWith("+80 XP", XpOf(MissionRow(cut, "Run the project locally")));
        Assert.Contains("−20 late penalty", XpOf(MissionRow(cut, "Run the project locally")));

        var shown = cut.FindAll(".mission.completed [data-testid=mission-xp]")
            .Sum(e => int.Parse(System.Text.RegularExpressions.Regex.Match(e.TextContent, @"\+(\d+) XP").Groups[1].Value));
        Assert.Equal(55 + 50 + 110 + 80, shown);
        Assert.Contains($"{shown} XP", cut.Find("[data-testid=total-xp]").TextContent);
    }

    [Fact]
    public async Task With_due_dates_off_nothing_about_them_shows_and_missions_show_their_base_xp()
    {
        var enrollmentId = await TimedEnrollmentAsync(dueDatesEnabled: false);
        var state = (await Services.GetRequiredService<QuestStateService>().GetAsync(enrollmentId))!;
        var cut = RenderLoaded();

        Assert.Empty(cut.FindAll("[data-testid=due-date]"));
        Assert.Empty(cut.FindAll("[data-testid=overdue]"));
        Assert.DoesNotContain("Overdue", cut.Markup);
        var missions = state.Levels.SelectMany(l => l.Missions).ToList();
        Assert.Equal(missions.Select(m => $"+{m.Mission.Xp} XP"), cut.FindAll("[data-testid=mission-xp]").Select(e => e.TextContent));
        Assert.Contains($"{missions.Where(m => m.Status == MissionStatus.Completed).Sum(m => m.Mission.Xp)} XP",
            cut.Find("[data-testid=total-xp]").TextContent);
    }

    [Fact]
    public async Task Completing_an_overdue_mission_updates_its_xp_and_removes_the_overdue_mark_live()
    {
        var enrollmentId = await TimedEnrollmentAsync();
        var cut = RenderLoaded();
        Assert.NotNull(MissionRow(cut, "Architecture quiz").QuerySelector("[data-testid=overdue]"));

        var quizId = (await Services.GetRequiredService<QuestStateService>().GetAsync(enrollmentId))!
            .Levels[1].Missions.Single(m => m.Mission.Title == "Architecture quiz").Mission.Id;
        await Services.GetRequiredService<MissionCompletionService>().CompleteAsync(enrollmentId, quizId);

        cut.WaitForAssertion(() =>
        {
            var quiz = MissionRow(cut, "Architecture quiz");
            Assert.Null(quiz.QuerySelector("[data-testid=overdue]"));
            Assert.Equal("+105 XP · −45 late penalty", XpOf(quiz));
            Assert.Contains($"{55 + 50 + 110 + 80 + 105} XP", cut.Find("[data-testid=total-xp]").TextContent);
        });
    }

    [Fact]
    public async Task Seeded_demo_newcomer_has_early_late_overdue_and_upcoming_missions()
    {
        await ChooseAsync("Jamie Chen");
        var cut = RenderLoaded();

        var xp = cut.FindAll(".mission.completed [data-testid=mission-xp]").Select(e => e.TextContent).ToList();
        Assert.Contains(xp, t => t.Contains("early bonus"));
        Assert.Contains(xp, t => t.Contains("late penalty"));
        Assert.NotEmpty(cut.FindAll("[data-testid=overdue]"));
        Assert.Contains(cut.FindAll(".mission"), m => m.QuerySelector("[data-testid=due-date]") is not null
            && m.QuerySelector("[data-testid=overdue]") is null && !m.ClassList.Contains("completed"));
    }

    /// <summary>Returns the user the test chose instead of reading ProtectedSessionStorage.</summary>
    private class ChosenUserService() : CurrentUserService(null!, null!, null!)
    {
        public User? User { get; set; }
        public override Task<User?> GetAsync() => Task.FromResult(User);
    }
}
