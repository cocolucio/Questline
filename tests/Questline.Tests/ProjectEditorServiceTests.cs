using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

public class ProjectEditorServiceTests : IClassFixture<QuestlineAppFactory>
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly QuestlineAppFactory _factory;

    public ProjectEditorServiceTests(QuestlineAppFactory factory)
    {
        factory.ConfigureServices = services => services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
        _factory = factory;
    }

    private T Get<T>() where T : notnull => _factory.Services.CreateScope().ServiceProvider.GetRequiredService<T>();

    private async Task<QuestlineDbContext> DbAsync() =>
        await Get<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();

    private static Project LoadFull(QuestlineDbContext db, Func<Project, bool> match) =>
        db.Projects
            .Include(p => p.Levels).ThenInclude(l => l.Missions).ThenInclude(m => m.QuizQuestions)
            .AsSplitQuery().AsEnumerable().Single(match);

    /// <summary>Levels, badges, missions and quiz questions, without ids.</summary>
    private static string Snapshot(Project project) => string.Join("\n", project.Levels.OrderBy(l => l.Order).Select(l =>
        $"{l.Order}|{l.Title}|{l.BadgeName}|{l.BadgeIcon}:" + string.Join(";", l.Missions.OrderBy(m => m.Order).Select(m =>
            $"{m.Order}|{m.Title}|{m.Description}|{m.Xp}|{m.ValidationType}:" + string.Join(",", m.QuizQuestions.OrderBy(q => q.Order).Select(q =>
                $"{q.Order}|{q.Text}|{string.Join("/", q.Options)}|{q.CorrectOptionIndex}"))))));

    private async Task<int> NewProjectAsync(string name)
    {
        await using var db = await DbAsync();
        var templateId = await db.Projects.Where(p => p.IsTemplate).Select(p => p.Id).SingleAsync();
        return await Get<ProjectEditorService>().CreateFromTemplateAsync(templateId, name);
    }

    [Fact]
    public async Task Project_from_the_template_has_its_levels_badges_missions_and_quiz_questions_and_edits_leave_the_template_unchanged()
    {
        await using var db = await DbAsync();
        var templateBefore = Snapshot(LoadFull(db, p => p.IsTemplate));

        var projectId = await NewProjectAsync("Payments");

        var project = LoadFull(db, p => p.Id == projectId);
        Assert.False(project.IsTemplate);
        Assert.Equal(5, project.Levels.Count);
        Assert.Equal(templateBefore, Snapshot(project));
        Assert.Contains(project.Levels.SelectMany(l => l.Missions), m => m.QuizQuestions.Count > 0);

        var editor = Get<ProjectEditorService>();
        var level1 = project.Levels.Single(l => l.Order == 1);
        var level2 = project.Levels.Single(l => l.Order == 2);
        await editor.UpdateLevelAsync(level1.Id, "Changed", "Changed badge", "⭐");
        await editor.UpdateMissionAsync(level1.Missions.First().Id, "Changed", "Changed", 999, ValidationType.AutoPr, null);
        await editor.MoveMissionAsync(level1.Missions.First().Id, 1);
        await editor.AddMissionAsync(level1.Id, "Added", "", 10, ValidationType.Manual, null);
        await editor.DeleteMissionAsync(level2.Missions.Single(m => m.ValidationType == ValidationType.Quiz).Id);

        db.ChangeTracker.Clear();
        Assert.NotEqual(templateBefore, Snapshot(LoadFull(db, p => p.Id == projectId)));
        Assert.Equal(templateBefore, Snapshot(LoadFull(db, p => p.IsTemplate)));
    }

    [Fact]
    public async Task Invalid_edits_are_refused_and_not_saved()
    {
        var projectId = await NewProjectAsync("Refusals");
        var editor = Get<ProjectEditorService>();
        var project = (await editor.LoadAsync(projectId))!;
        var single = project.Levels.Single(l => l.Order == 3).Missions.Single();

        await Assert.ThrowsAsync<RuleViolationException>(() => editor.DeleteMissionAsync(single.Id));
        await Assert.ThrowsAsync<RuleViolationException>(() => editor.UpdateMissionAsync(single.Id, "", "", 10, ValidationType.Manual, null));
        await Assert.ThrowsAsync<RuleViolationException>(() => editor.UpdateMissionAsync(single.Id, "T", "", 1001, ValidationType.Manual, null));

        var reloaded = (await editor.LoadAsync(projectId))!.Levels.Single(l => l.Order == 3).Missions.Single();
        Assert.Equal((single.Title, single.Xp), (reloaded.Title, reloaded.Xp));
    }

    [Fact]
    public async Task Xp_changes_apply_to_totals_and_deleting_a_mission_deletes_its_progress()
    {
        var projectId = await NewProjectAsync("Progress");
        var enrollments = Get<EnrollmentService>();
        await using var db = await DbAsync();
        var buddyId = await db.Users.Where(u => u.Role == UserRole.Buddy).Select(u => u.Id).FirstAsync();
        var enrollmentId = await enrollments.EnrollNewAsync(projectId, "Progress newcomer", "progress-gh", buddyId);

        var editor = Get<ProjectEditorService>();
        var level1 = (await editor.LoadAsync(projectId))!.Levels.Single(l => l.Order == 1);
        var (kept, deleted) = (level1.Missions[0], level1.Missions[1]);
        await Get<MissionCompletionService>().CompleteAsync(enrollmentId, kept.Id);
        await Get<MissionCompletionService>().CompleteAsync(enrollmentId, deleted.Id);
        Assert.Equal(1, await editor.CountProgressAsync(deleted.Id));

        await editor.UpdateMissionAsync(kept.Id, kept.Title, kept.Description, 777, kept.ValidationType, null);
        await editor.DeleteMissionAsync(deleted.Id);

        Assert.Equal(777, (await Get<QuestStateService>().GetAsync(enrollmentId))!.TotalXp);
        Assert.False(await db.MissionProgress.AnyAsync(p => p.MissionId == deleted.Id));
    }

    [Fact]
    public async Task Enrolled_newcomer_starts_now_with_level_1_unlocked_and_cannot_be_enrolled_twice()
    {
        var projectId = await NewProjectAsync("Enrollment");
        var enrollments = Get<EnrollmentService>();
        await using var db = await DbAsync();
        var buddyId = await db.Users.Where(u => u.Role == UserRole.Buddy).Select(u => u.Id).FirstAsync();

        var enrollmentId = await enrollments.EnrollNewAsync(projectId, "Ada", "ada-gh", buddyId);

        var enrollment = await db.Enrollments.Include(e => e.Newcomer).SingleAsync(e => e.Id == enrollmentId);
        Assert.Equal((Now, buddyId, "ada-gh", UserRole.Newcomer),
            (enrollment.StartedAt, enrollment.BuddyId, enrollment.Newcomer!.GitHubUsername, enrollment.Newcomer.Role));
        var state = (await Get<QuestStateService>().GetAsync(enrollmentId))!;
        Assert.True(state.Levels[0].IsUnlocked);
        Assert.False(state.Levels[1].IsUnlocked);

        var e = await Assert.ThrowsAsync<RuleViolationException>(() => enrollments.EnrollAsync(projectId, enrollment.NewcomerId, buddyId));
        Assert.Contains("already enrolled", e.Message);
        Assert.Equal(1, await db.Enrollments.CountAsync(x => x.NewcomerId == enrollment.NewcomerId));

        await enrollments.SetGitHubUsernameAsync(enrollment.NewcomerId, " ada-renamed ");
        Assert.Equal("ada-renamed", (await db.Users.AsNoTracking().SingleAsync(u => u.Id == enrollment.NewcomerId)).GitHubUsername);
    }
}
