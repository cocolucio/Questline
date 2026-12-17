using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Questline.Infrastructure;

namespace Questline.Tests;

public class SmokeTests(QuestlineAppFactory factory) : IClassFixture<QuestlineAppFactory>
{
    [Fact]
    public async Task Landing_page_loads_and_demo_project_is_seeded()
    {
        var response = await factory.CreateClient().GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var db = await factory.Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
        Assert.True(await db.Projects.AnyAsync(p => p.Name == DemoSeeder.DemoProjectName && !p.IsTemplate));
    }

    [Fact]
    public async Task Health_check_returns_200_over_http_without_redirect()
    {
        var client = factory.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri("http://localhost") });
        var response = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
