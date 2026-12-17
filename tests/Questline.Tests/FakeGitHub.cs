using System.Collections.Concurrent;
using Questline.Infrastructure.GitHub;

namespace Questline.Tests;

/// <summary>
/// Answers GitHub checks per username and records every call, so tests can prove a check was or was not made.
/// Throws on a repository other than the expected one.
/// </summary>
public class FakeGitHub(string expectedRepo) : IGitHubActivityService
{
    public record Call(string Method, string Repo, string Username);

    public ConcurrentDictionary<string, bool> Commits { get; } = new();
    public ConcurrentDictionary<string, bool> MergedPrs { get; } = new();
    public ConcurrentDictionary<string, bool> Failing { get; } = new();
    public ConcurrentQueue<Call> Calls { get; } = new();

    public Task<bool> HasFirstCommitAsync(string repo, string username) =>
        Check(nameof(HasFirstCommitAsync), Commits, repo, username);

    public Task<bool> HasMergedPrAsync(string repo, string username) =>
        Check(nameof(HasMergedPrAsync), MergedPrs, repo, username);

    public List<Call> CallsFor(string username) => Calls.Where(c => c.Username == username).ToList();

    private Task<bool> Check(string method, ConcurrentDictionary<string, bool> found, string repo, string username)
    {
        Calls.Enqueue(new Call(method, repo, username));
        if (repo != expectedRepo) throw new InvalidOperationException($"Unexpected repository {repo}.");
        if (Failing.ContainsKey(username)) throw new HttpRequestException("GitHub is unreachable");
        return Task.FromResult(found.ContainsKey(username));
    }
}
