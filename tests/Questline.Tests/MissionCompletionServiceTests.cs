using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

public class MissionCompletionServiceTests : IClassFixture<QuestlineAppFactory>
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly QuestlineAppFactory _factory;

    public MissionCompletionServiceTests(QuestlineAppFactory factory)
    {
        factory.ConfigureServices = services => services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
        _factory = factory;
    }

    private T Get<T>() where T : notnull => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    /// <summary>A fresh newcomer enrolled in the demo project, with no progress.</summary>
    private async Task<(int EnrollmentId, List<Mission> Missions)> NewEnrollmentAsync()
    {
        await using var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        var project = await db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions)
            .SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
        var enrollment = new Enrollment
        {
            Newcomer = new User { Name = "Test newcomer", Role = UserRole.Newcomer },
            ProjectId = project.Id,
            StartedAt = Now.AddDays(-2),
        };
        db.Add(enrollment);
        await db.SaveChangesAsync();
        var missions = project.Levels.OrderBy(l => l.Order).SelectMany(l => l.Missions.OrderBy(m => m.Order)).ToList();
        return (enrollment.Id, missions);
    }

    [Fact]
    public async Task Mission_in_a_locked_level_is_refused_and_nothing_changes()
    {
        var (enrollmentId, missions) = await NewEnrollmentAsync();
        var lockedMission = missions.First(m => m.Level!.Order == 2);

        var result = await Get<MissionCompletionService>().CompleteAsync(enrollmentId, lockedMission.Id);

        Assert.Equal(CompletionResult.LevelLocked, result);
        var state = await Get<QuestStateService>().GetAsync(enrollmentId);
        Assert.Equal(0, state!.TotalXp);
        Assert.All(state.Levels.SelectMany(l => l.Missions), m => Assert.Equal(MissionStatus.NotStarted, m.Status));
    }

    [Fact]
    public async Task Completing_an_already_completed_mission_does_not_add_xp_twice()
    {
        var (enrollmentId, missions) = await NewEnrollmentAsync();
        var service = Get<MissionCompletionService>();

        Assert.Equal(CompletionResult.Completed, await service.CompleteAsync(enrollmentId, missions[0].Id));
        Assert.Equal(CompletionResult.AlreadyCompleted, await service.CompleteAsync(enrollmentId, missions[0].Id));

        var state = await Get<QuestStateService>().GetAsync(enrollmentId);
        Assert.Equal(state!.Levels.SelectMany(l => l.Missions).Single(m => m.Mission.Id == missions[0].Id).Xp, state.TotalXp);
    }

    [Fact]
    public async Task Completing_the_last_mission_graduates_and_raises_progress_changed()
    {
        var (enrollmentId, missions) = await NewEnrollmentAsync();
        var service = Get<MissionCompletionService>();
        foreach (var mission in missions.SkipLast(1))
            Assert.Equal(CompletionResult.Completed, await service.CompleteAsync(enrollmentId, mission.Id));
        Assert.False((await Get<QuestStateService>().GetAsync(enrollmentId))!.IsGraduated);

        var raised = new List<int>();
        var notifier = Get<ProgressNotifier>();
        notifier.ProgressChanged += raised.Add;
        try
        {
            await service.CompleteAsync(enrollmentId, missions[^1].Id);
        }
        finally
        {
            notifier.ProgressChanged -= raised.Add;
        }

        Assert.Equal([enrollmentId], raised);
        await using var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        Assert.Equal(Now, (await db.Enrollments.FindAsync(enrollmentId))!.GraduatedAt);
        var state = await Get<QuestStateService>().GetAsync(enrollmentId);
        Assert.True(state!.IsGraduated);
        Assert.Equal(2, state.DaysTaken);
    }
}
