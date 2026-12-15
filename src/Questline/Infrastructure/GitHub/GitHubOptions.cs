namespace Questline.Infrastructure.GitHub;

/// <summary>Bound from the "GitHub" configuration section.</summary>
public class GitHubOptions
{
    public string? Token { get; set; }
    public string? Repo { get; set; }
}
