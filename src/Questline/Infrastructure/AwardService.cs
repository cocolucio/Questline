using Microsoft.EntityFrameworkCore;
using Questline.Domain;

namespace Questline.Infrastructure;

/// <summary>An active award in the newcomer's shop; Reason says why it can't be redeemed now, if so.</summary>
public record AwardOffer(Award Award, bool CanRedeem, string? Reason);

/// <summary>What the newcomer's Awards page shows. Redemptions are newest first, with their Award.</summary>
public record AwardShop(
    bool AwardsEnabled, int TotalXp, int AvailableXp, IReadOnlyList<AwardOffer> Awards, IReadOnlyList<Redemption> Redemptions);

/// <summary>Awards catalog, redemptions and their review. Rules live in AwardRules.</summary>
public class AwardService(IDbContextFactory<QuestlineDbContext> dbFactory, ProgressNotifier notifier, TimeProvider time)
{
    public Task SetAwardsEnabledAsync(int projectId, bool enabled) =>
        EditCatalogAsync(async db =>
        {
            (await db.Projects.SingleAsync(p => p.Id == projectId)).AwardsEnabled = enabled;
            return projectId;
        });

    /// <summary>Cheapest first.</summary>
    public async Task<List<Award>> ListAwardsAsync(int projectId, bool includeArchived)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Awards
            .Where(a => a.ProjectId == projectId && (includeArchived || a.IsActive))
            .OrderBy(a => a.XpCost).ThenBy(a => a.Name)
            .ToListAsync();
    }

    public async Task<int> AddAwardAsync(int projectId, string name, string description, string icon, int xpCost, int? stock)
    {
        Award award = null!;
        await EditCatalogAsync(async db =>
        {
            award = AwardRules.AddAward(await db.Projects.SingleAsync(p => p.Id == projectId), name, description, icon, xpCost, stock);
            return projectId;
        });
        return award.Id;
    }

    public Task UpdateAwardAsync(int awardId, string name, string description, string icon, int xpCost, int? stock) =>
        EditAwardAsync(awardId, award => AwardRules.UpdateAward(award, name, description, icon, xpCost, stock));

    /// <summary>Archived awards stay in the history of redemptions but can't be redeemed.</summary>
    public Task SetAwardActiveAsync(int awardId, bool active) =>
        EditAwardAsync(awardId, award => award.IsActive = active);

    /// <summary>The project's redemptions, oldest first, with Award and Enrollment.Newcomer.</summary>
    public async Task<List<Redemption>> ListRedemptionsAsync(int projectId, RedemptionStatus? status)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Redemptions
            .Include(r => r.Award)
            .Include(r => r.Enrollment!).ThenInclude(e => e.Newcomer)
            .Where(r => r.Enrollment!.ProjectId == projectId && (status == null || r.Status == status))
            .OrderBy(r => r.RequestedAt)
            .ToListAsync();
    }

    public Task DeliverAsync(int redemptionId, string? note) =>
        ResolveAsync(redemptionId, redemption => AwardRules.Deliver(redemption, note, time));

    public Task RejectAsync(int redemptionId, string? note) =>
        ResolveAsync(redemptionId, redemption => AwardRules.Reject(redemption, note, time));

    public async Task<AwardShop> GetShopAsync(int enrollmentId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var enrollment = await LoadQuestAsync(db, enrollmentId);
        var awards = await db.Awards
            .Where(a => a.ProjectId == enrollment.ProjectId && a.IsActive)
            .OrderBy(a => a.XpCost).ThenBy(a => a.Name)
            .ToListAsync();
        // Loads the Award of each redemption into the tracked enrollment, archived ones included.
        await db.Awards.Where(a => a.ProjectId == enrollment.ProjectId).LoadAsync();

        return new AwardShop(
            enrollment.Project!.AwardsEnabled,
            QuestRules.TotalXp(enrollment),
            AwardRules.AvailableXp(enrollment),
            awards.Select(a => AwardRules.WhyNotRedeemable(enrollment, a) is { } reason
                ? new AwardOffer(a, false, reason)
                : new AwardOffer(a, true, null)).ToList(),
            enrollment.Redemptions.OrderByDescending(r => r.RequestedAt).ThenByDescending(r => r.Id).ToList());
    }

    /// <summary>
    /// Runs in an immediate (write-locking) transaction, so two requests for the last unit of stock or the
    /// last XP of the balance are serialized and the second one is refused.
    /// </summary>
    public async Task<int> RedeemAsync(int enrollmentId, int awardId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var enrollment = await LoadQuestAsync(db, enrollmentId);
        var award = await db.Awards.SingleOrDefaultAsync(a => a.Id == awardId)
            ?? throw new RuleViolationException("This award no longer exists.");
        var redemption = AwardRules.Redeem(enrollment, award, time);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        notifier.Notify(enrollmentId);
        return redemption.Id;
    }

    /// <summary>In an immediate transaction, so a double click can't resolve (and restock) a request twice.</summary>
    private async Task ResolveAsync(int redemptionId, Action<Redemption> resolve)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var redemption = await db.Redemptions.Include(r => r.Award).SingleAsync(r => r.Id == redemptionId);
        resolve(redemption);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        notifier.Notify(redemption.EnrollmentId);
    }

    private Task EditAwardAsync(int awardId, Action<Award> edit) =>
        EditCatalogAsync(async db =>
        {
            var award = await db.Awards.SingleAsync(a => a.Id == awardId);
            edit(award);
            return award.ProjectId;
        });

    /// <summary>
    /// Saves a catalog change, made by edit, which returns the project id, and tells the project's open quests,
    /// whose balance view or shop may change.
    /// </summary>
    private async Task EditCatalogAsync(Func<QuestlineDbContext, Task<int>> edit)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var projectId = await edit(db);
        await db.SaveChangesAsync();
        foreach (var enrollmentId in await db.Enrollments.Where(e => e.ProjectId == projectId).Select(e => e.Id).ToListAsync())
            notifier.Notify(enrollmentId);
    }

    private static async Task<Enrollment> LoadQuestAsync(QuestlineDbContext db, int enrollmentId) =>
        await db.LoadQuestAsync(enrollmentId)
            ?? throw new ArgumentException($"Enrollment {enrollmentId} not found.", nameof(enrollmentId));
}
