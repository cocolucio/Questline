using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Questline.Domain;
using Questline.Infrastructure;
using Questline.Infrastructure.GitHub;

namespace Questline.Tests;

public class GitHubPollerTests : IClassFixture<QuestlineAppFactory>
{
    private const string Repo = "acme/storefront";
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly QuestlineAppFactory _factory;

    public GitHubPollerTests(QuestlineAppFactory factory)
    {
        factory.ConfigureServices = services =>
        {
            services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
            services.AddSingleton(new FakeGitHub(Repo));
            services.AddSingleton<IGitHubActivityService>(sp => sp.GetRequiredService<FakeGitHub>());
            services.Configure<GitHubOptions>(o => (o.Token, o.Repo) = ("test-token", Repo));
        };
        _factory = factory;
    }

    /// <summary>Shared by the test class with the app, so each test uses its own usernames.</summary>
    private FakeGitHub Fake => _factory.Services.GetRequiredService<FakeGitHub>();

    private T Get<T>() where T : notnull => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    /// <summary>A newcomer with a GitHub username, enrolled in the demo project, with the first completedLevels levels completed.</summary>
    private async Task<(int EnrollmentId, string Username, List<Level> Levels)> NewEnrollmentAsync(int completedLevels)
    {
        var username = $"dev-{Guid.NewGuid():N}";
        int enrollmentId;
        List<Level> levels;
        await using (var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync())
        {
            var project = await db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions)
                .SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
            var enrollment = new Enrollment
            {
                Newcomer = new User { Name = "Test newcomer", Role = UserRole.Newcomer, GitHubUsername = username },
                ProjectId = project.Id,
                StartedAt = Now.AddDays(-2),
            };
            db.Add(enrollment);
            await db.SaveChangesAsync();
            enrollmentId = enrollment.Id;
            levels = project.Levels.OrderBy(l => l.Order).ToList();
        }

        var completion = Get<MissionCompletionService>();
        foreach (var mission in levels.Take(completedLevels).SelectMany(l => l.Missions.OrderBy(m => m.Order)))
            Assert.Equal(CompletionResult.Completed, await completion.CompleteAsync(enrollmentId, mission.Id));
        return (enrollmentId, username, levels);
    }

    private static Mission Only(List<Level> levels, int order, ValidationType type) =>
        levels.Single(l => l.Order == order).Missions.Single(m => m.ValidationType == type);

    private async Task<QuestState> StateAsync(int enrollmentId) => (await Get<QuestStateService>().GetAsync(enrollmentId))!;

    private static MissionStatus StatusOf(QuestState state, Mission mission) =>
        state.Levels.SelectMany(l => l.Missions).Single(m => m.Mission.Id == mission.Id).Status;

    private Task RunCycleAsync() => _factory.Services.GetRequiredService<GitHubPoller>().RunCycleAsync();

    [Fact]
    public async Task First_commit_completes_the_last_open_mission_adds_xp_and_unlocks_the_next_level()
    {
        var (enrollmentId, username, levels) = await NewEnrollmentAsync(completedLevels: 2);
        var commitMission = Only(levels, 3, ValidationType.AutoCommit);
        var before = await StateAsync(enrollmentId);
        Assert.False(before.Levels[3].IsUnlocked);
        Fake.Commits.TryAdd(username, true);

        await RunCycleAsync();

        var after = await StateAsync(enrollmentId);
        Assert.Equal(MissionStatus.Completed, StatusOf(after, commitMission));
        Assert.Equal(before.TotalXp + before.Levels.SelectMany(l => l.Missions).Single(m => m.Mission.Id == commitMission.Id).Xp, after.TotalXp);
        Assert.True(after.Levels[3].IsUnlocked);
    }

    [Fact]
    public async Task Merged_pr_completes_the_auto_pr_mission()
    {
        var (enrollmentId, username, levels) = await NewEnrollmentAsync(completedLevels: 3);
        Fake.MergedPrs.TryAdd(username, true);

        await RunCycleAsync();

        Assert.Equal(MissionStatus.Completed, StatusOf(await StateAsync(enrollmentId), Only(levels, 4, ValidationType.AutoPr)));
    }

    [Fact]
    public async Task Nothing_reported_leaves_every_mission_as_it_was()
    {
        var (enrollmentId, _, _) = await NewEnrollmentAsync(completedLevels: 2);
        var before = await StateAsync(enrollmentId);

        await RunCycleAsync();

        var after = await StateAsync(enrollmentId);
        Assert.Equal(before.TotalXp, after.TotalXp);
        Assert.Equal(
            before.Levels.SelectMany(l => l.Missions).Select(m => m.Status),
            after.Levels.SelectMany(l => l.Missions).Select(m => m.Status));
    }

    [Fact]
    public async Task Auto_mission_in_a_locked_level_waits_until_the_cycle_after_its_level_unlocks()
    {
        var (enrollmentId, username, levels) = await NewEnrollmentAsync(completedLevels: 1);
        var commitMission = Only(levels, 3, ValidationType.AutoCommit);
        Fake.Commits.TryAdd(username, true);

        await RunCycleAsync();
        Assert.Equal(MissionStatus.NotStarted, StatusOf(await StateAsync(enrollmentId), commitMission));

        var completion = Get<MissionCompletionService>();
        foreach (var mission in levels.Single(l => l.Order == 2).Missions)
            await completion.CompleteAsync(enrollmentId, mission.Id);

        await RunCycleAsync();
        Assert.Equal(MissionStatus.Completed, StatusOf(await StateAsync(enrollmentId), commitMission));
    }

    [Fact]
    public async Task A_failing_check_for_one_newcomer_does_not_stop_another_newcomers_mission()
    {
        var (_, failingUsername, _) = await NewEnrollmentAsync(completedLevels: 2);
        var (enrollmentId, username, levels) = await NewEnrollmentAsync(completedLevels: 2);
        Fake.Failing.TryAdd(failingUsername, true);
        Fake.Commits.TryAdd(username, true);

        await RunCycleAsync();

        Assert.Equal(MissionStatus.Completed, StatusOf(await StateAsync(enrollmentId), Only(levels, 3, ValidationType.AutoCommit)));
    }

    [Fact]
    public async Task Graduated_newcomer_is_not_checked()
    {
        var (enrollmentId, username, _) = await NewEnrollmentAsync(completedLevels: 2);
        await using (var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync())
        {
            (await db.Enrollments.FindAsync(enrollmentId))!.GraduatedAt = Now.AddDays(-1);
            await db.SaveChangesAsync();
        }
        Fake.Commits.TryAdd(username, true);
        Fake.MergedPrs.TryAdd(username, true);
        var before = await StateAsync(enrollmentId);

        await RunCycleAsync();

        Assert.Empty(Fake.CallsFor(username));
        AssertUnchanged(before, await StateAsync(enrollmentId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Newcomer_without_a_github_username_is_not_checked(string? missingUsername)
    {
        var (enrollmentId, _, _) = await NewEnrollmentAsync(completedLevels: 3);
        await using (var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync())
        {
            var enrollment = await db.Enrollments.Include(e => e.Newcomer).SingleAsync(e => e.Id == enrollmentId);
            enrollment.Newcomer!.GitHubUsername = missingUsername;
            await db.SaveChangesAsync();
        }
        Fake.Commits.TryAdd("", true);
        Fake.MergedPrs.TryAdd("", true);
        var before = await StateAsync(enrollmentId);

        await RunCycleAsync();

        Assert.DoesNotContain(Fake.Calls, c => string.IsNullOrEmpty(c.Username));
        AssertUnchanged(before, await StateAsync(enrollmentId));
    }

    [Fact]
    public async Task Completed_github_mission_is_not_checked_again()
    {
        var (enrollmentId, username, _) = await NewEnrollmentAsync(completedLevels: 2);
        Fake.Commits.TryAdd(username, true);
        await RunCycleAsync();
        var afterFirst = await StateAsync(enrollmentId);

        await RunCycleAsync();

        Assert.Single(Fake.CallsFor(username), c => c.Method == nameof(IGitHubActivityService.HasFirstCommitAsync));
        Assert.Equal(afterFirst.TotalXp, (await StateAsync(enrollmentId)).TotalXp);
    }

    [Fact]
    public async Task Commit_and_merged_pr_found_together_complete_one_level_per_cycle()
    {
        var (enrollmentId, username, levels) = await NewEnrollmentAsync(completedLevels: 2);
        var commitMission = Only(levels, 3, ValidationType.AutoCommit);
        var prMission = Only(levels, 4, ValidationType.AutoPr);
        Fake.Commits.TryAdd(username, true);
        Fake.MergedPrs.TryAdd(username, true);

        await RunCycleAsync();

        var afterFirst = await StateAsync(enrollmentId);
        Assert.Equal(MissionStatus.Completed, StatusOf(afterFirst, commitMission));
        Assert.Equal(MissionStatus.NotStarted, StatusOf(afterFirst, prMission));

        await RunCycleAsync();

        Assert.Equal(MissionStatus.Completed, StatusOf(await StateAsync(enrollmentId), prMission));
    }

    [Fact]
    public async Task Github_mission_that_is_the_last_open_one_graduates_the_newcomer_at_the_current_time()
    {
        var username = $"dev-{Guid.NewGuid():N}";
        var project = new Project
        {
            Name = $"GitHub last {Guid.NewGuid():N}",
            Levels = Enumerable.Range(1, ProjectRules.LevelCount).Select(order => new Level
            {
                Order = order, Title = $"Level {order}", BadgeName = $"Badge {order}", BadgeIcon = "star",
                Missions =
                [
                    new Mission
                    {
                        Order = 1, Title = $"Mission {order}", Xp = 10,
                        ValidationType = order == ProjectRules.LevelCount ? ValidationType.AutoPr : ValidationType.Manual,
                    },
                ],
            }).ToList(),
        };
        ProjectRules.EnsureLevels(project);
        var enrollment = new Enrollment
        {
            Newcomer = new User { Name = "Test newcomer", Role = UserRole.Newcomer, GitHubUsername = username },
            Project = project,
            StartedAt = Now.AddDays(-2),
        };
        await using (var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync())
        {
            db.Add(enrollment);
            await db.SaveChangesAsync();
        }
        var completion = Get<MissionCompletionService>();
        foreach (var mission in project.Levels.Where(l => l.Order < ProjectRules.LevelCount).SelectMany(l => l.Missions))
            Assert.Equal(CompletionResult.Completed, await completion.CompleteAsync(enrollment.Id, mission.Id));
        Fake.MergedPrs.TryAdd(username, true);

        await RunCycleAsync();

        await using var check = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        Assert.Equal(Now, (await check.Enrollments.FindAsync(enrollment.Id))!.GraduatedAt);
    }

    [Fact]
    public async Task Every_github_call_uses_the_configured_repository()
    {
        var (_, username, _) = await NewEnrollmentAsync(completedLevels: 2);
        Fake.Commits.TryAdd(username, true);

        await RunCycleAsync();
        await RunCycleAsync();

        Assert.Equal(
            [nameof(IGitHubActivityService.HasFirstCommitAsync), nameof(IGitHubActivityService.HasMergedPrAsync)],
            Fake.CallsFor(username).Select(c => c.Method));
        Assert.All(Fake.Calls, c => Assert.Equal(Repo, c.Repo));
    }

    private static void AssertUnchanged(QuestState before, QuestState after)
    {
        Assert.Equal(before.TotalXp, after.TotalXp);
        Assert.Equal(
            before.Levels.SelectMany(l => l.Missions).Select(m => m.Status),
            after.Levels.SelectMany(l => l.Missions).Select(m => m.Status));
    }
}
