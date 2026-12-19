using System.Net;
using System.Text.RegularExpressions;
using Questline.Domain;
using Questline.Infrastructure.GitHub;

namespace Questline.Tests;

public class HelpPageTests(QuestlineAppFactory factory) : IClassFixture<QuestlineAppFactory>
{
    private async Task<string> GetHelpAsync(string url)
    {
        var response = await factory.CreateClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static List<string> HighlightedRoles(string html) =>
        Regex.Matches(html, "id=\"(\\w+)\"[^>]*data-testid=\"highlighted-role\"").Select(m => m.Groups[1].Value).ToList();

    [Fact]
    public async Task Opens_without_a_chosen_user_and_has_every_section_anchor()
    {
        var html = await GetHelpAsync("/help");

        foreach (var anchor in new[] { "about", "roles", "newcomer", "buddy", "lead", "levels", "missions", "xp-badges-graduation", "due-dates", "demo" })
            Assert.Contains($"id=\"{anchor}\"", html);
        foreach (var role in Enum.GetValues<UserRole>())
            Assert.Contains(System.Net.WebUtility.HtmlEncode(Components.Shared.RoleInfo.Description(role)), html);
        Assert.Contains("href=\"/\"", html);
        Assert.Contains("https://github.com/cocolucio/Questline", html);
    }

    [Fact]
    public async Task Logo_links_to_the_picker()
    {
        var html = await GetHelpAsync("/help?role=lead");

        Assert.Matches("<a href=\"/\"[^>]*aria-label=\"Questline home\"[^>]*data-testid=\"home-link\"", html);
    }

    [Fact]
    public async Task Shows_the_numbers_from_the_domain_rules()
    {
        var html = await GetHelpAsync("/help");

        Assert.Matches($"data-testid=\"level-count\"[^>]*>{ProjectRules.LevelCount}<", html);
        Assert.Matches($"data-testid=\"min-xp\"[^>]*>{ProjectRules.MinXp}<", html);
        Assert.Matches($"data-testid=\"max-xp\"[^>]*>{ProjectRules.MaxXp}<", html);
        Assert.Matches($"data-testid=\"quiz-question-count\"[^>]*>{QuizRules.QuestionCount}<", html);
        Assert.Matches($"data-testid=\"quiz-min-options\"[^>]*>{QuizRules.MinOptions}<", html);
        Assert.Matches($"data-testid=\"quiz-max-options\"[^>]*>{QuizRules.MaxOptions}<", html);
        Assert.Matches($"data-testid=\"github-interval\"[^>]*>{GitHubPoller.Interval.TotalSeconds}<", html);
    }

    [Fact]
    public async Task Explains_awards_in_the_xp_section_with_the_cost_range_from_the_rules()
    {
        var html = await GetHelpAsync("/help");

        var section = html[html.IndexOf("id=\"xp-badges-graduation\"")..html.IndexOf("id=\"demo\"")];
        Assert.Contains("id=\"awards\"", section);
        Assert.Matches($"data-testid=\"award-min-cost\"[^>]*>{AwardRules.MinCost}<", section);
        Assert.Matches($"data-testid=\"award-max-cost\"[^>]*>{AwardRules.MaxCost}<", section);
        Assert.Contains("Awards are optional", section);
        Assert.Contains("lower the total XP", section);
        Assert.Contains("rejects it and the XP is refunded", section);
    }

    [Fact]
    public async Task Explains_due_dates_with_the_percentages_from_the_rules()
    {
        var html = await GetHelpAsync("/help");

        var section = html[html.IndexOf("id=\"due-dates\"")..html.IndexOf("id=\"demo\"")];
        Assert.Matches($"data-testid=\"early-bonus-per-day\"[^>]*>{QuestRules.EarlyBonusPercentPerDay}<", section);
        Assert.Matches($"data-testid=\"max-early-bonus\"[^>]*>{QuestRules.MaxEarlyBonusPercent}<", section);
        Assert.Matches($"data-testid=\"late-penalty-per-day\"[^>]*>{QuestRules.LatePenaltyPercentPerDay}<", section);
        Assert.Matches($"data-testid=\"max-late-penalty\"[^>]*>{QuestRules.MaxLatePenaltyPercent}<", section);
        Assert.Matches($"data-testid=\"min-due-days\"[^>]*>{ProjectRules.MinDueDays}<", section);
        Assert.Matches($"data-testid=\"max-due-days\"[^>]*>{ProjectRules.MaxDueDays}<", section);
        Assert.Contains("Overdue", section);
        Assert.Contains("marks it as done counts", section);
    }

    [Fact]
    public async Task Lists_the_four_mission_types()
    {
        var html = await GetHelpAsync("/help");

        Assert.Contains("Manual, approved by a buddy.", html);
        Assert.Contains("Quiz.", html);
        Assert.Contains("Automatic on first commit.", html);
        Assert.Contains("Automatic on first merged PR.", html);
    }

    [Theory]
    [InlineData("buddy")]
    [InlineData("BUDDY")]
    public async Task Highlights_the_role_named_in_the_query(string role)
    {
        var html = await GetHelpAsync($"/help?role={role}");

        Assert.Equal(["buddy"], HighlightedRoles(html));
        Assert.Single(Regex.Matches(html, "Your role"));
    }

    [Theory]
    [InlineData("/help")]
    [InlineData("/help?role=wizard")]
    [InlineData("/help?role=1")]
    public async Task Highlights_no_role_otherwise(string url)
    {
        var html = await GetHelpAsync(url);

        Assert.Empty(HighlightedRoles(html));
        Assert.DoesNotContain("Your role", html);
    }
}
