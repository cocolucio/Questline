namespace Questline.Infrastructure.GitHub;

/// <summary>Bound from the "GitHub" configuration section.</summary>
public class GitHubOptions
{
    public string? Token { get; set; }
    public string? Repo { get; set; }

    /// <summary>Without both, no GitHub call is made (unauthenticated calls are limited to 60 per hour).</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Token) && !string.IsNullOrWhiteSpace(Repo);
}
