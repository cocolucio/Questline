using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

public class DueDatesServiceTests : IClassFixture<QuestlineAppFactory>
{
    private static readonly DateTimeOffset Now = new(2026, 6, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly QuestlineAppFactory _factory;

    public DueDatesServiceTests(QuestlineAppFactory factory)
    {
        factory.ConfigureServices = services => services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
        _factory = factory;
    }

    private T Get<T>() where T : notnull => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    [Fact]
    public async Task Mission_completed_late_gives_reduced_xp_and_switching_off_restores_base_xp_and_keeps_the_deadline()
    {
        Project project;
        int enrollmentId;
        await using (var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync())
        {
            project = await db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions)
                .SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
            var enrollment = new Enrollment
            {
                Newcomer = new User { Name = "Late newcomer", Role = UserRole.Newcomer },
                ProjectId = project.Id,
                StartedAt = Now.AddDays(-5), // due 2026-06-07 with 2 days: done 3 days late
            };
            db.Add(enrollment);
            await db.SaveChangesAsync();
            enrollmentId = enrollment.Id;
        }
        var mission = project.Levels.OrderBy(l => l.Order).First().Missions.OrderBy(m => m.Order).First();
        var editor = Get<ProjectEditorService>();

        var raised = new List<int>();
        var notifier = Get<ProgressNotifier>();
        notifier.ProgressChanged += raised.Add;
        try
        {
            await editor.SetDueDatesEnabledAsync(project.Id, true);
            await editor.UpdateMissionAsync(mission.Id, mission.Title, mission.Description, mission.Xp, mission.ValidationType, 2);
        }
        finally
        {
            notifier.ProgressChanged -= raised.Add;
        }
        Assert.Equal(2, raised.Count(id => id == enrollmentId));

        await Get<MissionCompletionService>().CompleteAsync(enrollmentId, mission.Id);

        var state = (await Get<QuestStateService>().GetAsync(enrollmentId))!;
        var expected = QuestRules.XpFor(mission.Xp, new DateOnly(2026, 6, 7), new DateOnly(2026, 6, 10));
        Assert.True(state.DueDatesEnabled);
        Assert.True(expected < mission.Xp);
        Assert.Equal(expected, state.TotalXp);
        var missionState = state.Levels.SelectMany(l => l.Missions).Single(m => m.Mission.Id == mission.Id);
        Assert.Equal(new DateOnly(2026, 6, 7), missionState.DueDate);
        Assert.Equal(expected, missionState.Xp);

        await editor.SetDueDatesEnabledAsync(project.Id, false);
        state = (await Get<QuestStateService>().GetAsync(enrollmentId))!;
        Assert.Equal(mission.Xp, state.TotalXp);
        Assert.Equal(2, (await editor.LoadAsync(project.Id))!.Levels.SelectMany(l => l.Missions).Single(m => m.Id == mission.Id).DueDays);
    }
}
