using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;
using Questline.Components;
using Questline.Components.Shared;
using Questline.Infrastructure;
using Questline.Infrastructure.GitHub;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddMudServices();

builder.Services.AddDbContextFactory<QuestlineDbContext>((sp, options) =>
    options.UseSqlite(sp.GetRequiredService<IConfiguration>().GetConnectionString("Questline")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ProgressNotifier>();
builder.Services.AddScoped<MissionCompletionService>();
builder.Services.AddScoped<ManualMissionService>();
builder.Services.AddScoped<QuestStateService>();
builder.Services.AddScoped<QuizService>();
builder.Services.AddScoped<ProjectEditorService>();
builder.Services.AddScoped<EnrollmentService>();
builder.Services.AddScoped<AwardService>();
builder.Services.AddScoped<CurrentUserService>();

builder.Services.Configure<GitHubOptions>(builder.Configuration.GetSection("GitHub"));
var gitHub = builder.Configuration.GetSection("GitHub").Get<GitHubOptions>() ?? new GitHubOptions();
if (gitHub.IsConfigured)
    builder.Services.AddSingleton<IGitHubActivityService>(new OctokitGitHubActivityService(gitHub.Token!));
else
    builder.Services.AddSingleton<IGitHubActivityService, NotConfiguredGitHubActivityService>();
builder.Services.AddSingleton<GitHubPoller>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<GitHubPoller>());
builder.Services.AddHealthChecks();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();
    DemoSeeder.EnsureSeeded(db, scope.ServiceProvider.GetRequiredService<TimeProvider>());
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapHealthChecks("/healthz");
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public partial class Program;
