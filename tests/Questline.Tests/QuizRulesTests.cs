using Questline.Domain;

namespace Questline.Tests;

public class QuizRulesTests
{
    private static QuizQuestion Question(int order, int correct = 0, params string[] options) => new()
    {
        Order = order, Text = $"Question {order}?",
        Options = options.Length > 0 ? [.. options] : ["A", "B", "C"], CorrectOptionIndex = correct,
    };

    // Correct answers: 0, 1, 2.
    private static List<QuizQuestion> ValidQuiz() => [Question(1, 0), Question(2, 1), Question(3, 2)];

    [Fact]
    public void Three_complete_questions_are_valid()
    {
        Assert.Null(QuizRules.Validate(ValidQuiz()));
        Assert.True(QuizRules.IsReady(ValidQuiz()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    public void A_quiz_needs_exactly_three_questions(int count)
    {
        var questions = Enumerable.Range(1, count).Select(i => Question(i)).ToList();

        Assert.Contains("exactly 3 questions", QuizRules.Validate(questions));
        Assert.False(QuizRules.IsReady(questions));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_question_needs_text(string text)
    {
        var quiz = ValidQuiz();
        quiz[1].Text = text;

        Assert.Equal("Question 2 has no text.", QuizRules.Validate(quiz));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void A_question_needs_2_to_4_options(int optionCount)
    {
        var quiz = ValidQuiz();
        quiz[0].Options = Enumerable.Range(1, optionCount).Select(i => $"Option {i}").ToList();

        Assert.Contains("Question 1 needs 2 to 4 options", QuizRules.Validate(quiz));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Two_and_four_options_are_allowed(int optionCount)
    {
        var quiz = ValidQuiz();
        quiz[0].Options = Enumerable.Range(1, optionCount).Select(i => $"Option {i}").ToList();

        Assert.Null(QuizRules.Validate(quiz));
    }

    [Fact]
    public void Options_must_not_be_empty()
    {
        var quiz = ValidQuiz();
        quiz[2].Options[1] = " ";

        Assert.Equal("Question 3 has an empty option.", QuizRules.Validate(quiz));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void A_question_needs_a_correct_option_among_its_options(int correct)
    {
        var quiz = ValidQuiz();
        quiz[0].CorrectOptionIndex = correct;

        Assert.Equal("Question 1 has no correct option marked.", QuizRules.Validate(quiz));
    }

    [Fact]
    public void All_three_correct_answers_pass()
    {
        var result = QuizRules.Grade(ValidQuiz(), [0, 1, 2]);

        Assert.Equal(new QuizResult(3, 3), result);
        Assert.True(result.Passed);
    }

    [Fact]
    public void One_wrong_answer_fails_with_the_score()
    {
        var result = QuizRules.Grade(ValidQuiz(), [0, 0, 2]);

        Assert.Equal(new QuizResult(2, 3), result);
        Assert.False(result.Passed);
    }

    [Fact]
    public void An_unanswered_question_is_not_a_pass()
    {
        var result = QuizRules.Grade(ValidQuiz(), [0, null, 2]);

        Assert.Equal(new QuizResult(2, 3), result);
        Assert.False(result.Passed);
    }

    [Fact]
    public void Answers_follow_the_question_order_not_the_list_order()
    {
        var quiz = ValidQuiz();
        quiz.Reverse();

        Assert.True(QuizRules.Grade(quiz, [0, 1, 2]).Passed);
    }

    [Fact]
    public void A_quiz_that_is_not_valid_cannot_be_graded()
    {
        var quiz = ValidQuiz().Take(2).ToList();

        Assert.Throws<InvalidOperationException>(() => QuizRules.Grade(quiz, [0, 1]));
    }
}
