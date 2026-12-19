using Microsoft.EntityFrameworkCore;
using Questline.Domain;

namespace Questline.Infrastructure;

/// <summary>What the newcomer's manual mission panel shows. Xp is the XP earned once completed.</summary>
public record ManualMissionView(MissionStatus Status, bool CanSubmit, string? ReviewNote, string? BuddyName, int Xp);

/// <summary>A row of the buddy's approvals list.</summary>
public record ApprovalRequest(int EnrollmentId, int MissionId, string Newcomer, string Mission, DateTimeOffset SubmittedAt);

/// <summary>Submit, approve and reject manual missions. Rules live in ManualMissionRules.</summary>
public class ManualMissionService(
    IDbContextFactory<QuestlineDbContext> dbFactory,
    MissionCompletionService completion,
    ProgressNotifier notifier,
    TimeProvider time)
{
    public async Task<ManualMissionView> GetViewAsync(int enrollmentId, int missionId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var enrollment = await LoadAsync(db, enrollmentId);
        var progress = enrollment.Progress.FirstOrDefault(p => p.MissionId == missionId);
        var buddyName = await db.Users.Where(u => u.Id == enrollment.BuddyId).Select(u => u.Name).SingleOrDefaultAsync();
        return new ManualMissionView(
            progress?.Status ?? MissionStatus.NotStarted,
            ManualMissionRules.CanSubmit(enrollment, missionId) == SubmitResult.Submitted,
            progress?.ReviewNote,
            buddyName,
            QuestRules.EarnedXp(enrollment, QuestRules.Missions(enrollment).Single(m => m.Id == missionId)));
    }

    public async Task<SubmitResult> SubmitAsync(int enrollmentId, int missionId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var enrollment = await LoadAsync(db, enrollmentId);
        var result = ManualMissionRules.Submit(enrollment, missionId, time);
        if (result == SubmitResult.Submitted)
        {
            await db.SaveChangesAsync();
            notifier.Notify(enrollmentId);
        }
        return result;
    }

    public async Task<ReviewResult> ApproveAsync(int enrollmentId, int missionId, int buddyId)
    {
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var result = ManualMissionRules.CanReview(await LoadAsync(db, enrollmentId), missionId, buddyId);
            if (result != ReviewResult.Allowed) return result;
        }
        await completion.CompleteAsync(enrollmentId, missionId);
        return ReviewResult.Allowed;
    }

    public async Task<ReviewResult> RejectAsync(int enrollmentId, int missionId, int buddyId, string? note)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var enrollment = await LoadAsync(db, enrollmentId);
        var result = ManualMissionRules.Reject(enrollment, missionId, buddyId, note);
        if (result == ReviewResult.Allowed)
        {
            await db.SaveChangesAsync();
            notifier.Notify(enrollmentId);
        }
        return result;
    }

    /// <summary>Pending manual missions of the buddy's own newcomers, oldest first.</summary>
    public async Task<List<ApprovalRequest>> GetPendingAsync(int buddyId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.MissionProgress
            .Where(p => p.Status == MissionStatus.PendingApproval
                && p.Mission!.ValidationType == ValidationType.Manual
                && p.Enrollment!.BuddyId == buddyId)
            .OrderBy(p => p.SubmittedAt)
            .Select(p => new ApprovalRequest(p.EnrollmentId, p.MissionId, p.Enrollment!.Newcomer!.Name, p.Mission!.Title, p.SubmittedAt!.Value))
            .ToListAsync();
    }

    private static async Task<Enrollment> LoadAsync(QuestlineDbContext db, int enrollmentId) =>
        await db.LoadQuestAsync(enrollmentId)
            ?? throw new ArgumentException($"Enrollment {enrollmentId} not found.", nameof(enrollmentId));
}
