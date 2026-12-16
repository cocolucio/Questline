namespace Questline.Domain;

public record QuizResult(int Correct, int Total)
{
    public bool Passed => Correct == Total;
}

/// <summary>Quiz validation and grading. Questions are taken in their Order.</summary>
public static class QuizRules
{
    public const int QuestionCount = 3;
    public const int MinOptions = 2;
    public const int MaxOptions = 4;

    /// <summary>Returns why the questions don't make a valid quiz, or null when they do.</summary>
    public static string? Validate(IReadOnlyList<QuizQuestion> questions)
    {
        if (questions.Count != QuestionCount)
            return $"A quiz needs exactly {QuestionCount} questions (it has {questions.Count}).";
        var number = 0;
        foreach (var q in questions.OrderBy(q => q.Order))
        {
            number++;
            if (string.IsNullOrWhiteSpace(q.Text)) return $"Question {number} has no text.";
            if (q.Options.Count is < MinOptions or > MaxOptions)
                return $"Question {number} needs {MinOptions} to {MaxOptions} options (it has {q.Options.Count}).";
            if (q.Options.Any(string.IsNullOrWhiteSpace)) return $"Question {number} has an empty option.";
            if (q.CorrectOptionIndex < 0 || q.CorrectOptionIndex >= q.Options.Count)
                return $"Question {number} has no correct option marked.";
        }
        return null;
    }

    public static bool IsReady(IReadOnlyList<QuizQuestion> questions) => Validate(questions) is null;

    /// <summary>
    /// Grades one answer per question (in question order; null means unanswered).
    /// Passes only when every answer is correct. Refuses quizzes that aren't valid.
    /// </summary>
    public static QuizResult Grade(IReadOnlyList<QuizQuestion> questions, IReadOnlyList<int?> answers)
    {
        if (Validate(questions) is { } error) throw new InvalidOperationException($"Quiz is not ready: {error}");
        if (answers.Count != questions.Count)
            throw new ArgumentException($"Expected {questions.Count} answers, got {answers.Count}.", nameof(answers));
        var correct = questions.OrderBy(q => q.Order).Where((q, i) => answers[i] == q.CorrectOptionIndex).Count();
        return new QuizResult(correct, questions.Count);
    }
}
