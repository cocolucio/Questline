using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Questline.Components.Missions;
using Questline.Domain;
using Questline.Infrastructure;

namespace Questline.Tests;

/// <summary>Renders the quiz panel and editor with the real services on a seeded temporary SQLite file.</summary>
public class QuizComponentTests : BunitContext, IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"questline-bunit-{Guid.NewGuid():N}.db");

    public QuizComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddDbContextFactory<QuestlineDbContext>(o => o.UseSqlite($"Data Source={_dbPath}"));
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ProgressNotifier>();
        Services.AddScoped<MissionCompletionService>();
        Services.AddScoped<QuestStateService>();
        Services.AddScoped<QuizService>();

        using var db = Db();
        DemoSeeder.EnsureSeeded(db, TimeProvider.System);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudRadio uses a service that can only be disposed asynchronously.
    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    private QuestlineDbContext Db() => Services.GetRequiredService<IDbContextFactory<QuestlineDbContext>>().CreateDbContext();

    /// <summary>Jamie's enrollment (level 2 unlocked) and the demo project's quiz mission.</summary>
    private async Task<(Enrollment Enrollment, Mission Quiz)> JamieAndQuizAsync()
    {
        await using var db = Db();
        var enrollment = await db.Enrollments.Include(e => e.Project).SingleAsync(e => e.Newcomer!.Name == "Jamie Chen");
        var quiz = await db.Missions.Include(m => m.QuizQuestions)
            .SingleAsync(m => m.Level!.ProjectId == enrollment.ProjectId && m.ValidationType == ValidationType.Quiz);
        return (enrollment, quiz);
    }

    private IRenderedComponent<QuizMissionPanel> RenderPanel(Enrollment enrollment, Mission quiz)
    {
        var cut = Render<QuizMissionPanel>(p => p.Add(c => c.Mission, quiz).Add(c => c.Enrollment, enrollment));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-testid=quiz-submit], [data-testid=quiz-not-ready], [data-testid=quiz-passed]")));
        return cut;
    }

    private static void Answer(IRenderedComponent<QuizMissionPanel> cut, params int[] answers)
    {
        for (var q = 0; q < answers.Length; q++)
            cut.FindAll($"[data-testid=quiz-question-{q + 1}] input[type=radio]")[answers[q]].Click();
    }

    private static int[] CorrectAnswers(Mission quiz) =>
        quiz.QuizQuestions.OrderBy(q => q.Order).Select(q => q.CorrectOptionIndex).ToArray();

    private async Task<MissionStatus?> StatusAsync(int enrollmentId, int missionId)
    {
        await using var db = Db();
        return await db.MissionProgress.Where(p => p.EnrollmentId == enrollmentId && p.MissionId == missionId)
            .Select(p => (MissionStatus?)p.Status).SingleOrDefaultAsync();
    }

    [Fact]
    public async Task Newcomer_sees_the_seeded_quiz_and_passing_completes_the_mission_live()
    {
        var (enrollment, quiz) = await JamieAndQuizAsync();
        var before = (await Services.GetRequiredService<QuestStateService>().GetAsync(enrollment.Id))!;
        var raised = new List<int>();
        Services.GetRequiredService<ProgressNotifier>().ProgressChanged += raised.Add;
        var cut = RenderPanel(enrollment, quiz);

        foreach (var question in quiz.QuizQuestions)
        {
            var block = cut.Find($"[data-testid=quiz-question-{question.Order}]");
            Assert.Contains(question.Text, block.TextContent);
            Assert.Equal(question.Options.Count, block.QuerySelectorAll("input[type=radio]").Length);
            Assert.All(question.Options, o => Assert.Contains(o, block.TextContent));
        }

        Answer(cut, CorrectAnswers(quiz));
        cut.Find("[data-testid=quiz-submit]").Click();

        cut.WaitForElement("[data-testid=quiz-passed]");
        Assert.Equal(MissionStatus.Completed, await StatusAsync(enrollment.Id, quiz.Id));
        Assert.Equal([enrollment.Id], raised);
        var after = (await Services.GetRequiredService<QuestStateService>().GetAsync(enrollment.Id))!;
        Assert.Equal(before.TotalXp + before.Levels.SelectMany(l => l.Missions).Single(m => m.Mission.Id == quiz.Id).Xp, after.TotalXp);
    }

    [Fact]
    public async Task A_wrong_answer_shows_the_score_and_the_newcomer_can_retry()
    {
        var (enrollment, quiz) = await JamieAndQuizAsync();
        var cut = RenderPanel(enrollment, quiz);
        var answers = CorrectAnswers(quiz);
        var wrong = answers.ToArray();
        wrong[0] = (wrong[0] + 1) % quiz.QuizQuestions.Single(q => q.Order == 1).Options.Count;

        Answer(cut, wrong);
        cut.Find("[data-testid=quiz-submit]").Click();

        cut.WaitForAssertion(() => Assert.Contains("2/3", cut.Find("[data-testid=quiz-score]").TextContent));
        Assert.Null(await StatusAsync(enrollment.Id, quiz.Id));

        Answer(cut, answers);
        cut.Find("[data-testid=quiz-submit]").Click();

        cut.WaitForElement("[data-testid=quiz-passed]");
        Assert.Equal(MissionStatus.Completed, await StatusAsync(enrollment.Id, quiz.Id));
    }

    [Fact]
    public async Task Submitting_with_an_unanswered_question_does_not_pass()
    {
        var (enrollment, quiz) = await JamieAndQuizAsync();
        var cut = RenderPanel(enrollment, quiz);

        Answer(cut, CorrectAnswers(quiz)[..2]);
        cut.Find("[data-testid=quiz-submit]").Click();

        cut.WaitForAssertion(() => Assert.Contains("2/3", cut.Find("[data-testid=quiz-score]").TextContent));
        Assert.Null(await StatusAsync(enrollment.Id, quiz.Id));
    }

    [Fact]
    public async Task A_quiz_with_fewer_than_3_valid_questions_is_not_ready_and_cannot_be_submitted()
    {
        var (enrollment, quiz) = await JamieAndQuizAsync();
        await using (var db = Db())
        {
            await db.QuizQuestions.Where(q => q.MissionId == quiz.Id && q.Order == 3).ExecuteDeleteAsync();
        }

        var cut = RenderPanel(enrollment, quiz);

        Assert.Contains("not ready", cut.Find("[data-testid=quiz-not-ready]").TextContent);
        Assert.Empty(cut.FindAll("[data-testid=quiz-submit]"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Services.GetRequiredService<QuizService>().SubmitAsync(enrollment.Id, quiz.Id, [0, 0]));
    }

    [Fact]
    public async Task Lead_edits_questions_and_options_and_saves_a_valid_quiz()
    {
        var (_, quiz) = await JamieAndQuizAsync();
        var cut = Render<QuizQuestionsEditor>(p => p.Add(c => c.MissionId, quiz.Id));
        cut.WaitForElement("[data-testid=question-3]");

        // Remove question 3 and add a new one with three options, the third correct.
        cut.Find("[data-testid=question-3] [data-testid=remove-question]").Click();
        cut.Find("[data-testid=add-question]").Click();
        cut.Find("[data-testid=question-3] [data-testid=add-option]").Click();
        cut.Find("[data-testid=question-3] input[data-testid=question-text]").Change("What does CI run?");
        for (var o = 1; o <= 3; o++)
            cut.Find($"[data-testid=question-3] [data-testid=option-{o}] input[type=text]").Change($"Answer {o}");
        cut.FindAll("[data-testid=question-3] input[type=radio]")[2].Click();
        // Edit question 1: new text, drop its first option (the correct one moves from index 1 to 0).
        cut.Find("[data-testid=question-1] input[data-testid=question-text]").Change("Where do the rules live?");
        cut.Find("[data-testid=question-1] [data-testid=option-1] [data-testid=remove-option]").Click();

        cut.Find("[data-testid=save-quiz]").Click();

        cut.WaitForElement("[data-testid=quiz-saved]");
        var saved = await Services.GetRequiredService<QuizService>().GetQuestionsAsync(quiz.Id);
        Assert.Equal(3, saved.Count);
        Assert.Equal("Where do the rules live?", saved[0].Text);
        Assert.Equal(["In the Domain layer", "In the database"], saved[0].Options);
        Assert.Equal(0, saved[0].CorrectOptionIndex);
        Assert.Equal(quiz.QuizQuestions.Single(q => q.Order == 2).Text, saved[1].Text);
        Assert.Equal("What does CI run?", saved[2].Text);
        Assert.Equal(["Answer 1", "Answer 2", "Answer 3"], saved[2].Options);
        Assert.Equal(2, saved[2].CorrectOptionIndex);
    }

    [Fact]
    public async Task Saving_an_invalid_quiz_fails_with_a_clear_message_and_changes_nothing()
    {
        var (_, quiz) = await JamieAndQuizAsync();
        var cut = Render<QuizQuestionsEditor>(p => p.Add(c => c.MissionId, quiz.Id));
        cut.WaitForElement("[data-testid=question-3]");

        cut.Find("[data-testid=question-3] [data-testid=remove-question]").Click();
        cut.Find("[data-testid=save-quiz]").Click();

        cut.WaitForAssertion(() =>
            Assert.Equal("A quiz needs exactly 3 questions (it has 2).", cut.Find("[data-testid=quiz-error]").TextContent.Trim()));
        Assert.Equal(3, (await Services.GetRequiredService<QuizService>().GetQuestionsAsync(quiz.Id)).Count);

        cut.Find("[data-testid=add-question]").Click();
        cut.Find("[data-testid=save-quiz]").Click();

        cut.WaitForAssertion(() =>
            Assert.Equal("Question 3 has no text.", cut.Find("[data-testid=quiz-error]").TextContent.Trim()));
    }

    [Fact]
    public async Task A_quiz_already_passed_shows_as_completed_when_reopened()
    {
        var (enrollment, quiz) = await JamieAndQuizAsync();
        Assert.Equal(CompletionResult.Completed,
            await Services.GetRequiredService<MissionCompletionService>().CompleteAsync(enrollment.Id, quiz.Id));

        var cut = RenderPanel(enrollment, quiz);

        cut.WaitForElement("[data-testid=quiz-passed]");
        Assert.Empty(cut.FindAll("[data-testid=quiz-submit]"));
    }

    [Fact]
    public async Task Editor_also_accepts_the_mission_as_its_parameter()
    {
        var (_, quiz) = await JamieAndQuizAsync();

        var cut = Render<QuizQuestionsEditor>(p => p.Add(c => c.Mission, quiz));

        cut.WaitForElement("[data-testid=question-3]");
        foreach (var question in quiz.QuizQuestions)
            Assert.Equal(question.Text,
                cut.Find($"[data-testid=question-{question.Order}] input[data-testid=question-text]").GetAttribute("value"));
    }
}
