using Microsoft.EntityFrameworkCore;
using Questline.Domain;

namespace Questline.Infrastructure;

/// <summary>Loads and saves the lead's project edits; the rules themselves are in ProjectRules.</summary>
public class ProjectEditorService(IDbContextFactory<QuestlineDbContext> dbFactory, ProgressNotifier notifier)
{
    public async Task<List<Project>> ListAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Projects.OrderBy(p => p.Name).ToListAsync();
    }

    public async Task<int> CreateFromTemplateAsync(int templateId, string name)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var template = await db.Projects
            .Include(p => p.Levels).ThenInclude(l => l.Missions).ThenInclude(m => m.QuizQuestions)
            .AsSplitQuery()
            .SingleAsync(p => p.Id == templateId);
        var project = ProjectRules.CreateFromTemplate(template, name);
        db.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    public async Task<Project?> LoadAsync(int projectId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Projects
            .Include(p => p.Levels).ThenInclude(l => l.Missions)
            .AsSplitQuery()
            .SingleOrDefaultAsync(p => p.Id == projectId);
    }

    /// <summary>Turning it off keeps each mission's DueDays. Open newcomer pages refresh, since their XP may change.</summary>
    public async Task SetDueDatesEnabledAsync(int projectId, bool enabled)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        (await db.Projects.SingleAsync(p => p.Id == projectId)).DueDatesEnabled = enabled;
        await db.SaveChangesAsync();
        await NotifyProjectAsync(db, projectId);
    }

    public Task UpdateLevelAsync(int levelId, string title, string badgeName, string badgeIcon) =>
        EditLevelAsync(levelId, level => ProjectRules.UpdateLevel(level, title, badgeName, badgeIcon));

    public Task AddMissionAsync(int levelId, string title, string description, int xp, ValidationType type, int? dueDays) =>
        EditLevelAsync(levelId, level => ProjectRules.AddMission(level, title, description, xp, type, dueDays), notify: true);

    public Task UpdateMissionAsync(int missionId, string title, string description, int xp, ValidationType type, int? dueDays) =>
        EditMissionAsync(missionId, (_, mission) => ProjectRules.UpdateMission(mission, title, description, xp, type, dueDays), notify: true);

    public Task MoveMissionAsync(int missionId, int direction) =>
        EditMissionAsync(missionId, (level, mission) => ProjectRules.MoveMission(level, mission, direction));

    /// <summary>Deletes the mission; the database cascades the delete to its progress records and quiz questions.</summary>
    public Task DeleteMissionAsync(int missionId) =>
        EditMissionAsync(missionId, ProjectRules.RemoveMission);

    /// <summary>How many progress records a delete would remove.</summary>
    public async Task<int> CountProgressAsync(int missionId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.MissionProgress.CountAsync(p => p.MissionId == missionId);
    }

    private async Task EditLevelAsync(int levelId, Action<Level> edit, bool notify = false)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var level = await db.Levels.Include(l => l.Missions).SingleAsync(l => l.Id == levelId);
        edit(level);
        await db.SaveChangesAsync();
        if (notify) await NotifyProjectAsync(db, level.ProjectId);
    }

    private async Task EditMissionAsync(int missionId, Action<Level, Mission> edit, bool notify = false)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var level = await db.Levels.Include(l => l.Missions).SingleAsync(l => l.Missions.Any(m => m.Id == missionId));
        edit(level, level.Missions.Single(m => m.Id == missionId));
        await db.SaveChangesAsync();
        if (notify) await NotifyProjectAsync(db, level.ProjectId);
    }

    /// <summary>Tells the project's open quests, whose due dates or XP may change.</summary>
    private async Task NotifyProjectAsync(QuestlineDbContext db, int projectId)
    {
        foreach (var enrollmentId in await db.Enrollments.Where(e => e.ProjectId == projectId).Select(e => e.Id).ToListAsync())
            notifier.Notify(enrollmentId);
    }
}
