using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Questline.Components.Missions;
using Questline.Components.Pages;
using Questline.Components.Shared;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>Renders the lead's pages with the real services on a seeded temporary SQLite file.</summary>
public class ProjectEditorPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");

    public ProjectEditorPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ProgressNotifier>();
        Services.AddScoped<MissionCompletionService>();
        Services.AddScoped<QuizService>();
        Services.AddScoped<ProjectEditorService>();
        Services.AddScoped<EnrollmentService>();
        Services.AddScoped<AwardService>();
        Services.AddSingleton<CurrentUserService>(new LeadUserService());

        using var db = Db();
        DemoSeeder.EnsureSeeded(db, TimeProvider.System);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's text inputs register services that can only be disposed asynchronously.
    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    /// <summary>MudBlazor puts extra attributes on the input itself or on a wrapper, depending on the component.</summary>
    private static string Input(string testId) => $"input[data-testid={testId}], [data-testid={testId}] input";

    private QuestlineDbContext Db() => Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();

    private IRenderedComponent<ProjectEditor> RenderDemo(out Project demo)
    {
        using var db = Db();
        demo = db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions).Single(p => p.Name == DemoSeeder.DemoProjectName);
        var id = demo.Id;
        var cut = Render<ProjectEditor>(p => p.Add(x => x.ProjectId, id));
        cut.WaitForElement("[data-testid=level-1]");
        return cut;
    }

    [Fact]
    public void Projects_page_creates_a_project_from_the_template_and_opens_it()
    {
        var cut = Render<Projects>();
        cut.WaitForAssertion(() => Assert.Contains(DemoSeeder.DemoProjectName, cut.Find("[data-testid=projects]").TextContent));

        cut.Find(Input("project-name")).Change("Payments");
        cut.Find("[data-testid=create-project]").Click();

        cut.WaitForAssertion(() => Assert.Matches(@"/projects/\d+$", Services.GetRequiredService<NavigationManager>().Uri));
        using var db = Db();
        Assert.Equal(5, db.Levels.Count(l => l.Project!.Name == "Payments"));
    }

    [Fact]
    public void Out_of_range_xp_is_refused_with_a_message()
    {
        var cut = RenderDemo(out var demo);
        var mission = demo.Levels.Single(l => l.Order == 1).Missions.OrderBy(m => m.Order).First();

        cut.Find($"[data-testid=mission-{mission.Id}] [data-testid=edit-mission]").Click();
        cut.Find(Input("mission-xp")).Change("0");
        cut.Find("[data-testid=save-mission]").Click();

        cut.WaitForAssertion(() => Assert.Contains("XP must be between 1 and 1000", cut.Find("[data-testid=level-1] [data-testid=error]").TextContent));
        using var db = Db();
        Assert.Equal(mission.Xp, db.Missions.Single(m => m.Id == mission.Id).Xp);
    }

    [Fact]
    public void Deleting_a_mission_with_progress_asks_for_confirmation_first()
    {
        var cut = RenderDemo(out var demo);
        var mission = demo.Levels.Single(l => l.Order == 1).Missions.OrderBy(m => m.Order).First();

        cut.Find($"[data-testid=mission-{mission.Id}] [data-testid=delete-mission]").Click();

        cut.WaitForElement("[data-testid=confirm-delete]");
        using (var db = Db()) Assert.True(db.Missions.Any(m => m.Id == mission.Id));

        cut.Find("[data-testid=confirm-delete-yes]").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll($"[data-testid=mission-{mission.Id}]")));
        using (var db = Db())
        {
            Assert.False(db.Missions.Any(m => m.Id == mission.Id));
            Assert.False(db.MissionProgress.Any(p => p.MissionId == mission.Id));
        }
    }

    [Fact]
    public void Editing_a_quiz_mission_shows_the_quiz_questions_editor_for_it()
    {
        var cut = RenderDemo(out var demo);
        var quiz = demo.Levels.SelectMany(l => l.Missions).Single(m => m.ValidationType == ValidationType.Quiz);

        cut.Find($"[data-testid=mission-{quiz.Id}] [data-testid=edit-mission]").Click();

        var editor = cut.FindComponent<QuizQuestionsEditor>();
        Assert.Equal(quiz.Id, editor.Instance.Mission?.Id ?? editor.Instance.MissionId);
    }

    private class LeadUserService() : CurrentUserService(null!, null!, null!)
    {
        public override Task<User?> GetAsync() => Task.FromResult<User?>(new User { Name = "Lead", Role = UserRole.Lead });
    }
}
