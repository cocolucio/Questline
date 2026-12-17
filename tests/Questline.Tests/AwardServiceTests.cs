using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>Awards through the app's real services and seeded database.</summary>
public class AwardServiceTests : IClassFixture<QuestlineAppFactory>
{
    private readonly QuestlineAppFactory _factory;

    public AwardServiceTests(QuestlineAppFactory factory) => _factory = factory;

    private T Get<T>() where T : notnull => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    private async Task<Project> DemoProjectAsync()
    {
        await using var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        return await db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions)
            .SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
    }

    /// <summary>A fresh demo newcomer with level 1 completed: 200 XP.</summary>
    private async Task<int> NewEnrollmentAsync()
    {
        var project = await DemoProjectAsync();
        await using var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        var enrollment = new Enrollment
        {
            Newcomer = new User { Name = $"Newcomer {Guid.NewGuid():N}", Role = UserRole.Newcomer },
            ProjectId = project.Id,
            BuddyId = (await db.Users.FirstAsync(u => u.Role == UserRole.Buddy)).Id,
            StartedAt = DateTimeOffset.UtcNow,
        };
        foreach (var mission in project.Levels.Single(l => l.Order == 1).Missions)
            enrollment.Progress.Add(new MissionProgress { MissionId = mission.Id, Status = MissionStatus.Completed });
        db.Add(enrollment);
        await db.SaveChangesAsync();
        Assert.Equal(200, (await Get<QuestStateService>().GetAsync(enrollment.Id))!.TotalXp);
        return enrollment.Id;
    }

    private async Task<List<int>> RecordNotificationsAsync(Func<Task> action)
    {
        var raised = new List<int>();
        var notifier = Get<ProgressNotifier>();
        notifier.ProgressChanged += raised.Add;
        try { await action(); }
        finally { notifier.ProgressChanged -= raised.Add; }
        return raised;
    }

    private async Task<List<Redemption>> RedemptionsOfAsync(int enrollmentId)
    {
        await using var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        return await db.Redemptions.Where(r => r.EnrollmentId == enrollmentId).ToListAsync();
    }

    [Fact]
    public async Task The_seeded_demo_project_has_awards_on_with_its_awards_and_two_redemptions()
    {
        var project = await DemoProjectAsync();
        Assert.True(project.AwardsEnabled);
        var service = Get<AwardService>();
        // Other tests in this class add awards to the demo project, so check the seeded ones are there.
        var names = (await service.ListAwardsAsync(project.Id, includeArchived: true)).Select(a => a.Name).ToList();
        string[] seeded = ["Coffee with the team", "Company cap", "Company mug", "Company hoodie"];
        Assert.Subset(names.ToHashSet(), seeded.ToHashSet());

        var redemptions = (await service.ListRedemptionsAsync(project.Id, null))
            .Where(r => r.Enrollment!.Newcomer!.Name == "Riley Novak").ToList();
        Assert.Equal(2, redemptions.Count);
        Assert.Equal("Company cap", redemptions.Single(r => r.Status == RedemptionStatus.Delivered).Award!.Name);
        Assert.Contains(await service.ListRedemptionsAsync(project.Id, RedemptionStatus.Requested),
            r => r.Award!.Name == "Company hoodie" && r.Enrollment!.Newcomer!.Name == "Riley Novak");

        await using var db = await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        var template = await db.Projects.SingleAsync(p => p.IsTemplate);
        Assert.False(template.AwardsEnabled);
        Assert.Empty(await service.ListAwardsAsync(template.Id, includeArchived: true));

        var riley = redemptions[0].EnrollmentId;
        var state = (await Get<QuestStateService>().GetAsync(riley))!;
        Assert.Equal(1350, state.TotalXp);
        Assert.Equal(100, state.AvailableXp);
        Assert.True(state.IsGraduated);
        var shop = await service.GetShopAsync(riley);
        Assert.Equal(["Coffee with the team"], shop.Awards.Where(o => o.CanRedeem && seeded.Contains(o.Award.Name)).Select(o => o.Award.Name));
        Assert.Equal(["Company hoodie", "Company cap"], shop.Redemptions.Select(r => r.Award!.Name));
    }

    [Fact]
    public async Task Redeem_deliver_and_reject_change_the_balance_and_raise_the_notifier()
    {
        var enrollmentId = await NewEnrollmentAsync();
        var project = await DemoProjectAsync();
        var service = Get<AwardService>();
        var awardId = await service.AddAwardAsync(project.Id, "Sticker", "", "🏷️", 50, 2);

        int first = 0, second = 0;
        var raised = await RecordNotificationsAsync(async () =>
        {
            first = await service.RedeemAsync(enrollmentId, awardId);
            second = await service.RedeemAsync(enrollmentId, awardId);
        });
        Assert.Equal([enrollmentId, enrollmentId], raised);

        var state = (await Get<QuestStateService>().GetAsync(enrollmentId))!;
        Assert.Equal((200, 100, true), (state.TotalXp, state.AvailableXp, state.AwardsEnabled));
        var shop = await service.GetShopAsync(enrollmentId);
        Assert.Equal("Sticker is out of stock.", shop.Awards.Single(o => o.Award.Id == awardId).Reason);

        Assert.Equal([enrollmentId], await RecordNotificationsAsync(() => service.DeliverAsync(first, "Here you go")));
        Assert.Equal([enrollmentId], await RecordNotificationsAsync(() => service.RejectAsync(second, null)));
        await Assert.ThrowsAsync<RuleViolationException>(() => service.RejectAsync(first, null));

        state = (await Get<QuestStateService>().GetAsync(enrollmentId))!;
        Assert.Equal((200, 150), (state.TotalXp, state.AvailableXp));
        Assert.Equal(1, (await service.ListAwardsAsync(project.Id, false)).Single(a => a.Id == awardId).Stock);
        var history = (await service.GetShopAsync(enrollmentId)).Redemptions;
        Assert.Equal([RedemptionStatus.Rejected, RedemptionStatus.Delivered], history.Select(r => r.Status));
        Assert.Equal("Here you go", history[1].Note);
    }

    [Fact]
    public async Task A_refused_redeem_leaves_no_redemption_behind()
    {
        var enrollmentId = await NewEnrollmentAsync();
        var project = await DemoProjectAsync();
        var service = Get<AwardService>();
        var tooDear = await service.AddAwardAsync(project.Id, "Laptop bag", "", "💼", 5000, null);

        var ex = await Assert.ThrowsAsync<RuleViolationException>(() => service.RedeemAsync(enrollmentId, tooDear));
        Assert.Equal("You need 4800 more XP for Laptop bag.", ex.Message);
        Assert.Empty(await RedemptionsOfAsync(enrollmentId));
    }

    [Fact]
    public async Task Two_simultaneous_requests_for_the_last_unit_cannot_both_succeed()
    {
        var enrollmentId = await NewEnrollmentAsync();
        var project = await DemoProjectAsync();
        var service = Get<AwardService>();
        var awardId = await service.AddAwardAsync(project.Id, "Last tote bag", "", "👜", 10, 1);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => TryAsync(() => Get<AwardService>().RedeemAsync(enrollmentId, awardId))));

        Assert.Equal(1, results.Count(ok => ok));
        Assert.Single(await RedemptionsOfAsync(enrollmentId));
        Assert.Equal(0, (await service.ListAwardsAsync(project.Id, false)).Single(a => a.Id == awardId).Stock);
    }

    [Fact]
    public async Task Two_simultaneous_requests_for_the_last_xp_cannot_both_succeed()
    {
        var enrollmentId = await NewEnrollmentAsync();
        var project = await DemoProjectAsync();
        var awardId = await Get<AwardService>().AddAwardAsync(project.Id, "Team lunch", "", "🍱", 150, null);

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => TryAsync(() => Get<AwardService>().RedeemAsync(enrollmentId, awardId))));

        Assert.Equal(1, results.Count(ok => ok));
        Assert.Single(await RedemptionsOfAsync(enrollmentId));
        Assert.Equal(50, (await Get<QuestStateService>().GetAsync(enrollmentId))!.AvailableXp);
    }

    private static async Task<bool> TryAsync(Func<Task> action)
    {
        await Task.Yield();
        try { await action(); return true; }
        catch (RuleViolationException) { return false; }
    }

    [Fact]
    public async Task Awards_off_and_archived_awards_are_refused_and_listed_accordingly()
    {
        var enrollmentId = await NewEnrollmentAsync();
        var project = await DemoProjectAsync();
        var service = Get<AwardService>();
        var awardId = await service.AddAwardAsync(project.Id, "Old pin", "", "📌", 10, null);

        await service.SetAwardActiveAsync(awardId, false);
        Assert.DoesNotContain(await service.ListAwardsAsync(project.Id, false), a => a.Id == awardId);
        Assert.Contains(await service.ListAwardsAsync(project.Id, true), a => a.Id == awardId);
        Assert.Equal("Old pin is no longer available.",
            (await Assert.ThrowsAsync<RuleViolationException>(() => service.RedeemAsync(enrollmentId, awardId))).Message);
        await service.SetAwardActiveAsync(awardId, true);

        var raised = await RecordNotificationsAsync(() => service.SetAwardsEnabledAsync(project.Id, false));
        try
        {
            Assert.Contains(enrollmentId, raised);
            Assert.False((await Get<QuestStateService>().GetAsync(enrollmentId))!.AwardsEnabled);
            Assert.Equal("Awards are turned off for this project.",
                (await Assert.ThrowsAsync<RuleViolationException>(() => service.RedeemAsync(enrollmentId, awardId))).Message);
            Assert.All((await service.GetShopAsync(enrollmentId)).Awards, o => Assert.False(o.CanRedeem));
        }
        finally
        {
            await service.SetAwardsEnabledAsync(project.Id, true);
        }
        Assert.Empty(await RedemptionsOfAsync(enrollmentId));
    }
}
