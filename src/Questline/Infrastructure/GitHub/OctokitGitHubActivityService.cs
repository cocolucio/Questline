using Octokit;

namespace Questline.Infrastructure.GitHub;

/// <summary>Reads activity from GitHub. Repositories are given in owner/name form.</summary>
public class OctokitGitHubActivityService(string token) : IGitHubActivityService
{
    private readonly GitHubClient _client = new(new ProductHeaderValue("Questline")) { Credentials = new Credentials(token) };

    public async Task<bool> HasFirstCommitAsync(string repo, string username)
    {
        var (owner, name) = Split(repo);
        var commits = await _client.Repository.Commit.GetAll(owner, name,
            new CommitRequest { Author = username }, new ApiOptions { PageSize = 1, PageCount = 1 });
        return commits.Count > 0;
    }

    public async Task<bool> HasMergedPrAsync(string repo, string username)
    {
        var result = await _client.Search.SearchIssues(new SearchIssuesRequest
        {
            Type = IssueTypeQualifier.PullRequest,
            Is = [IssueIsQualifier.Merged],
            Author = username,
            Repos = new RepositoryCollection { repo },
            PerPage = 1,
        });
        return result.TotalCount > 0;
    }

    private static (string Owner, string Name) Split(string repo) =>
        repo.Split('/') is [var owner, var name]
            ? (owner, name)
            : throw new ArgumentException($"GitHub repository '{repo}' is not in owner/name form.", nameof(repo));
}
