using Microsoft.Extensions.DependencyInjection;
using Questline.Domain;
using Questline.Infrastructure;
using Questline.Infrastructure.GitHub;

namespace Questline.Tests;

public class GitHubNotConfiguredTests : IClassFixture<QuestlineAppFactory>
{
    private readonly QuestlineAppFactory _factory;

    public GitHubNotConfiguredTests(QuestlineAppFactory factory)
    {
        factory.ConfigureServices = services =>
        {
            services.AddSingleton(new FakeGitHub("acme/storefront"));
            services.AddSingleton<IGitHubActivityService>(sp => sp.GetRequiredService<FakeGitHub>());
            // Overrides a token a developer may have in user-secrets.
            services.Configure<GitHubOptions>(o => (o.Token, o.Repo) = (null, null));
        };
        _factory = factory;
    }

    [Fact]
    public async Task App_starts_and_the_poll_cycle_makes_no_github_calls()
    {
        Assert.True((await _factory.CreateClient().GetAsync("/")).IsSuccessStatusCode);
        using (var scope = _factory.Services.CreateScope())
        {
            await using var db = await scope.ServiceProvider
                .GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<QuestlineDbContext>>().CreateDbContextAsync();
            db.Users.Add(new User { Name = "Has a username", Role = UserRole.Newcomer, GitHubUsername = "someone" });
            await db.SaveChangesAsync();
        }

        await _factory.Services.GetRequiredService<GitHubPoller>().RunCycleAsync();

        Assert.Empty(_factory.Services.GetRequiredService<FakeGitHub>().Calls);
    }
}
