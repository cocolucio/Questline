using Microsoft.EntityFrameworkCore;
using Questline.Domain;

namespace Questline.Infrastructure;

public class QuizService(IDbContextFactory<QuestlineDbContext> dbFactory, MissionCompletionService completion)
{
    public async Task<List<QuizQuestion>> GetQuestionsAsync(int missionId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.QuizQuestions.AsNoTracking().Where(q => q.MissionId == missionId).OrderBy(q => q.Order).ToListAsync();
    }

    public async Task<MissionStatus> GetStatusAsync(int enrollmentId, int missionId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.MissionProgress.Where(p => p.EnrollmentId == enrollmentId && p.MissionId == missionId)
            .Select(p => (MissionStatus?)p.Status).SingleOrDefaultAsync() ?? MissionStatus.NotStarted;
    }

    /// <summary>Replaces the mission's questions. Returns the validation error, or null when saved.</summary>
    public async Task<string?> SaveAsync(int missionId, IReadOnlyList<QuizQuestion> questions)
    {
        if (QuizRules.Validate(questions) is { } error) return error;

        await using var db = await dbFactory.CreateDbContextAsync();
        db.QuizQuestions.RemoveRange(await db.QuizQuestions.Where(q => q.MissionId == missionId).ToListAsync());
        db.QuizQuestions.AddRange(questions.OrderBy(q => q.Order).Select((q, i) => new QuizQuestion
        {
            MissionId = missionId, Order = i + 1, Text = q.Text.Trim(),
            Options = q.Options.Select(o => o.Trim()).ToList(), CorrectOptionIndex = q.CorrectOptionIndex,
        }));
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>Grades the answers; a pass completes the mission. Completion is null when the quiz failed.</summary>
    public async Task<(QuizResult Result, CompletionResult? Completion)> SubmitAsync(
        int enrollmentId, int missionId, IReadOnlyList<int?> answers)
    {
        var result = QuizRules.Grade(await GetQuestionsAsync(missionId), answers);
        return (result, result.Passed ? await completion.CompleteAsync(enrollmentId, missionId) : null);
    }
}
