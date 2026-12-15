namespace Questline.Infrastructure.GitHub;

public interface IGitHubActivityService
{
    Task<bool> HasFirstCommitAsync(string repo, string username);
    Task<bool> HasMergedPrAsync(string repo, string username);
}

/// <summary>Default when GitHub is not configured: no activity is ever found.</summary>
public class NotConfiguredGitHubActivityService : IGitHubActivityService
{
    public Task<bool> HasFirstCommitAsync(string repo, string username) => Task.FromResult(false);
    public Task<bool> HasMergedPrAsync(string repo, string username) => Task.FromResult(false);
}
