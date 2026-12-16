using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Questline.Domain;

namespace Questline.Infrastructure.GitHub;

/// <summary>Every 60s, completes AutoCommit and AutoPr missions whose GitHub activity is found.</summary>
public class GitHubPoller(
    IOptions<GitHubOptions> options,
    IGitHubActivityService github,
    IServiceScopeFactory scopes,
    ILogger<GitHubPoller> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunCycleAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "GitHub poll cycle failed");
            }
        }
    }

    /// <summary>
    /// One pass over every non-graduated enrollment whose newcomer has a GitHub username. Missions in
    /// levels locked at the start of the pass are left for a later pass.
    /// </summary>
    public async Task RunCycleAsync(CancellationToken cancellationToken = default)
    {
        var config = options.Value;
        if (!config.IsConfigured) return;
        var repo = config.Repo!;

        using var scope = scopes.CreateScope();
        var completion = scope.ServiceProvider.GetRequiredService<MissionCompletionService>();
        List<Enrollment> enrollments;
        await using (var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<QuestlineDbContext>>()
                         .CreateDbContextAsync(cancellationToken))
        {
            enrollments = await db.Enrollments
                .Where(e => e.GraduatedAt == null && e.Newcomer!.GitHubUsername != null && e.Newcomer.GitHubUsername != "")
                .Include(e => e.Newcomer)
                .Include(e => e.Project!).ThenInclude(p => p.Levels).ThenInclude(l => l.Missions)
                .Include(e => e.Progress)
                .AsSplitQuery()
                .ToListAsync(cancellationToken);
        }

        foreach (var enrollment in enrollments)
        {
            var username = enrollment.Newcomer!.GitHubUsername!;
            var missions = QuestRules.Levels(enrollment)
                .Where(l => QuestRules.IsLevelUnlocked(enrollment, l))
                .SelectMany(l => l.Missions)
                .Where(m => m.ValidationType is ValidationType.AutoCommit or ValidationType.AutoPr
                            && QuestRules.StatusOf(enrollment, m) != MissionStatus.Completed)
                .ToList();
            foreach (var mission in missions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var found = mission.ValidationType == ValidationType.AutoCommit
                        ? await github.HasFirstCommitAsync(repo, username)
                        : await github.HasMergedPrAsync(repo, username);
                    if (found) await completion.CompleteAsync(enrollment.Id, mission.Id);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "GitHub check for {ValidationType} failed for {Repo} and user {Username}",
                        mission.ValidationType, repo, username);
                }
            }
        }
    }
}
