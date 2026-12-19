using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>Submit and review manual missions through the app's real services and database.</summary>
public class ManualMissionFlowTests : IClassFixture<QuestlineAppFactory>
{
    private readonly QuestlineAppFactory _factory;

    public ManualMissionFlowTests(QuestlineAppFactory factory) => _factory = factory;

    private T Get<T>() where T : notnull => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    /// <summary>A fresh newcomer of the demo buddy, with no progress, and the first (manual) mission.</summary>
    private async Task<(int EnrollmentId, int BuddyId, Mission Mission)> NewEnrollmentAsync()
    {
        await using var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        var project = await db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions)
            .SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
        var buddy = await db.Users.FirstAsync(u => u.Role == UserRole.Buddy);
        var enrollment = new Enrollment
        {
            Newcomer = new User { Name = $"Newcomer {Guid.NewGuid():N}", Role = UserRole.Newcomer },
            ProjectId = project.Id,
            BuddyId = buddy.Id,
            StartedAt = DateTimeOffset.UtcNow,
        };
        db.Add(enrollment);
        await db.SaveChangesAsync();
        var first = project.Levels.Single(l => l.Order == 1).Missions.Single(m => m.Order == 1);
        Assert.Equal(ValidationType.Manual, first.ValidationType);
        return (enrollment.Id, buddy.Id, first);
    }

    [Fact]
    public async Task Submit_then_approve_completes_the_mission_and_adds_xp()
    {
        var (enrollmentId, buddyId, mission) = await NewEnrollmentAsync();
        var service = Get<ManualMissionService>();
        var raised = new List<int>();
        var notifier = Get<ProgressNotifier>();
        notifier.ProgressChanged += raised.Add;
        try
        {
            Assert.Equal(SubmitResult.Submitted, await service.SubmitAsync(enrollmentId, mission.Id));
            Assert.Contains(await service.GetPendingAsync(buddyId),
                r => r.EnrollmentId == enrollmentId && r.MissionId == mission.Id && r.Mission == mission.Title);

            Assert.Equal(ReviewResult.Allowed, await service.ApproveAsync(enrollmentId, mission.Id, buddyId));
        }
        finally
        {
            notifier.ProgressChanged -= raised.Add;
        }

        Assert.Equal([enrollmentId, enrollmentId], raised);
        var state = await Get<QuestStateService>().GetAsync(enrollmentId);
        Assert.Equal(MissionStatus.Completed, state!.Levels[0].Missions.Single(m => m.Mission.Id == mission.Id).Status);
        Assert.Equal(state.Levels.SelectMany(l => l.Missions).Single(m => m.Mission.Id == mission.Id).Xp, state.TotalXp);
        Assert.DoesNotContain(await service.GetPendingAsync(buddyId), r => r.EnrollmentId == enrollmentId);
    }

    [Fact]
    public async Task Reject_returns_the_mission_with_the_note_and_another_buddy_cannot_review()
    {
        var (enrollmentId, buddyId, mission) = await NewEnrollmentAsync();
        var service = Get<ManualMissionService>();
        await service.SubmitAsync(enrollmentId, mission.Id);

        Assert.Empty(await service.GetPendingAsync(buddyId + 1000));
        Assert.Equal(ReviewResult.NotBuddy, await service.ApproveAsync(enrollmentId, mission.Id, buddyId + 1000));
        Assert.Equal(ReviewResult.Allowed, await service.RejectAsync(enrollmentId, mission.Id, buddyId, "Say hi first."));

        var view = await service.GetViewAsync(enrollmentId, mission.Id);
        Assert.Equal((MissionStatus.NotStarted, true, "Say hi first.", "Sam Ortiz"), (view.Status, view.CanSubmit, view.ReviewNote, view.BuddyName));
        Assert.Equal(0, (await Get<QuestStateService>().GetAsync(enrollmentId))!.TotalXp);
    }
}
