using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Questline.Components.Missions;
using Questline.Domain;
using Questline.Infrastructure;
using Questline.Infrastructure.GitHub;

namespace Questline.Tests;

public class AutoMissionPanelTests : BunitContext
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");
    private readonly GitHubOptions _gitHub = new();

    public AutoMissionPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ProgressNotifier>();
        Services.AddScoped<MissionCompletionService>();
        Services.Configure<GitHubOptions>(o => (o.Token, o.Repo) = (_gitHub.Token, _gitHub.Repo));

        using var db = Db();
        DemoSeeder.EnsureSeeded(db, TimeProvider.System);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private QuestlineDbContext Db() => Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();

    /// <summary>A newcomer enrolled in the demo project with levels 1 and 2 done, and its AutoCommit mission.</summary>
    private async Task<(Enrollment Enrollment, Mission Mission)> EnrollAsync(string? gitHubUsername)
    {
        Enrollment enrollment;
        List<Level> levels;
        await using (var db = Db())
        {
            var project = await db.Projects.Include(p => p.Levels).ThenInclude(l => l.Missions)
                .SingleAsync(p => p.Name == DemoSeeder.DemoProjectName);
            enrollment = new Enrollment
            {
                Newcomer = new User { Name = "Panel newcomer", Role = UserRole.Newcomer, GitHubUsername = gitHubUsername },
                ProjectId = project.Id,
                StartedAt = DateTimeOffset.UtcNow,
            };
            db.Add(enrollment);
            await db.SaveChangesAsync();
            levels = project.Levels.OrderBy(l => l.Order).ToList();
        }
        var completion = Services.GetRequiredService<MissionCompletionService>();
        foreach (var mission in levels.Take(2).SelectMany(l => l.Missions))
            await completion.CompleteAsync(enrollment.Id, mission.Id);
        return (enrollment, levels[2].Missions.Single());
    }

    private IRenderedComponent<AutoMissionPanel> Render(Enrollment enrollment, Mission mission) =>
        Render<AutoMissionPanel>(p => p.Add(c => c.Mission, mission).Add(c => c.Enrollment, enrollment));

    private void Configure() => (_gitHub.Token, _gitHub.Repo) = ("token", "acme/storefront");

    [Fact]
    public async Task Without_a_token_the_panel_says_github_is_not_configured()
    {
        var (enrollment, mission) = await EnrollAsync("someone");

        var cut = Render(enrollment, mission);

        cut.WaitForAssertion(() => Assert.Contains("GitHub not configured", cut.Markup));
        Assert.Contains("README", cut.Markup);
    }

    [Fact]
    public async Task Newcomer_without_a_github_username_is_told_to_ask_their_lead()
    {
        Configure();
        var (enrollment, mission) = await EnrollAsync(null);

        var cut = Render(enrollment, mission);

        cut.WaitForAssertion(() => Assert.Contains("Ask your lead to set your GitHub username", cut.Markup));
    }

    [Fact]
    public async Task Configured_panel_says_what_is_watched_and_updates_live_when_the_mission_completes()
    {
        Configure();
        var (enrollment, mission) = await EnrollAsync("someone");

        var cut = Render(enrollment, mission);
        cut.WaitForAssertion(() =>
            Assert.Contains("Waiting for your first commit in acme/storefront, checked every 60s.",
                string.Join(' ', cut.Markup.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));

        await Services.GetRequiredService<MissionCompletionService>().CompleteAsync(enrollment.Id, mission.Id);

        cut.WaitForAssertion(() => Assert.Contains("Mission complete", cut.Markup));
    }
}
