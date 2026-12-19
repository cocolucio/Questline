using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Questline.Infrastructure;

namespace Questline.Tests;

public class GraduationPageTests(QuestlineAppFactory factory) : IClassFixture<QuestlineAppFactory>
{
    private async Task<int> EnrollmentIdOf(string newcomerName)
    {
        await using var db = await factory.Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        return await db.Enrollments.Where(e => e.Newcomer!.Name == newcomerName).Select(e => e.Id).SingleAsync();
    }

    [Fact]
    public async Task Graduated_newcomer_gets_a_server_rendered_card_with_open_graph_tags()
    {
        var id = await EnrollmentIdOf("Riley Novak");
        var state = (await factory.Services.CreateScope().ServiceProvider.GetRequiredService<QuestStateService>().GetAsync(id))!;

        var response = await factory.CreateClient().GetAsync($"/graduation/{id}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Riley Novak", html);
        Assert.Matches($"data-testid=\"total-xp\"[^>]*>{state.TotalXp}<", html);
        Assert.Matches($"data-testid=\"days-taken\"[^>]*>{state.DaysTaken}<", html);
        Assert.Contains($"<meta property=\"og:title\" content=\"Riley Novak graduated from {DemoSeeder.DemoProjectName}\"", html);
        Assert.Equal(5, state.EarnedBadges.Count);
    }

    [Fact]
    public async Task The_card_lists_each_missions_earned_xp_and_a_total_equal_to_their_sum()
    {
        var id = await EnrollmentIdOf("Riley Novak");
        var state = (await factory.Services.CreateScope().ServiceProvider.GetRequiredService<QuestStateService>().GetAsync(id))!;
        var missions = state.Levels.SelectMany(l => l.Missions).ToList();
        // The demo has due dates on: Riley finished some missions early and some late.
        Assert.Contains(missions, m => m.Xp > m.Mission.Xp);
        Assert.Contains(missions, m => m.Xp < m.Mission.Xp);

        var html = await factory.CreateClient().GetStringAsync($"/graduation/{id}");

        var listed = Regex.Matches(html, "data-testid=\"mission-xp\"[^>]*>&#x2B;(\\d+) XP<").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        Assert.Equal(missions.Select(m => m.Xp), listed);
        Assert.Equal(state.TotalXp, listed.Sum());
        Assert.Matches($"data-testid=\"total-xp\"[^>]*>{listed.Sum()}<", html);
    }

    [Fact]
    public async Task Newcomer_still_on_the_quest_sees_their_progress_instead_of_the_card()
    {
        var id = await EnrollmentIdOf("Jamie Chen");
        var state = (await factory.Services.CreateScope().ServiceProvider.GetRequiredService<QuestStateService>().GetAsync(id))!;

        var html = await factory.CreateClient().GetStringAsync($"/graduation/{id}");

        Assert.Contains("still on the quest", html);
        Assert.Contains($"{state.ProgressPercent}% complete", html);
        Assert.DoesNotContain("graduation-card", html);
    }

    [Fact]
    public async Task Unknown_enrollment_returns_404()
    {
        var response = await factory.CreateClient().GetAsync("/graduation/999999");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
