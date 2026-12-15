using Microsoft.EntityFrameworkCore;
using Questline.Domain;

namespace Questline.Infrastructure;

/// <summary>The only way a mission becomes Completed.</summary>
public class MissionCompletionService(
    IDbContextFactory<QuestlineDbContext> dbFactory, ProgressNotifier notifier, TimeProvider time)
{
    public async Task<CompletionResult> CompleteAsync(int enrollmentId, int missionId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var enrollment = await db.LoadQuestAsync(enrollmentId)
            ?? throw new ArgumentException($"Enrollment {enrollmentId} not found.", nameof(enrollmentId));

        var result = QuestRules.Complete(enrollment, missionId, time);
        if (result == CompletionResult.Completed)
        {
            await db.SaveChangesAsync();
            notifier.Notify(enrollmentId);
        }
        return result;
    }
}
