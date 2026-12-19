using Microsoft.EntityFrameworkCore;
using Questline.Domain;

namespace Questline.Infrastructure;

public class QuestStateService(IDbContextFactory<QuestlineDbContext> dbFactory, TimeProvider time)
{
    public async Task<QuestState?> GetAsync(int enrollmentId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var enrollment = await db.LoadQuestAsync(enrollmentId);
        return enrollment is null ? null : QuestRules.BuildState(enrollment, time);
    }
}
