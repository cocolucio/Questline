using System.Net;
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
