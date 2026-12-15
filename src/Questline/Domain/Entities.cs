namespace Questline.Domain;

public enum ValidationType { Manual, Quiz, AutoCommit, AutoPr }

public enum UserRole { Newcomer, Lead, Buddy }

public enum MissionStatus { NotStarted, PendingApproval, Completed }

public class Project
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsTemplate { get; set; }
    public List<Level> Levels { get; set; } = [];
}

public class Level
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project? Project { get; set; }
    /// <summary>1 to 5.</summary>
    public int Order { get; set; }
    public string Title { get; set; } = "";
    public string BadgeName { get; set; } = "";
    public string BadgeIcon { get; set; } = "";
    public List<Mission> Missions { get; set; } = [];
}

public class Mission
{
    public int Id { get; set; }
    public int LevelId { get; set; }
    public Level? Level { get; set; }
    public int Order { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int Xp { get; set; }
    public ValidationType ValidationType { get; set; }
    public List<QuizQuestion> QuizQuestions { get; set; } = [];
}

public class QuizQuestion
{
    public int Id { get; set; }
    public int MissionId { get; set; }
    public Mission? Mission { get; set; }
    public int Order { get; set; }
    public string Text { get; set; } = "";
    /// <summary>2 to 4 options.</summary>
    public List<string> Options { get; set; } = [];
    public int CorrectOptionIndex { get; set; }
}

public class User
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public UserRole Role { get; set; }
    public string? GitHubUsername { get; set; }
}

public class Enrollment
{
    public int Id { get; set; }
    public int NewcomerId { get; set; }
    public User? Newcomer { get; set; }
    public int ProjectId { get; set; }
    public Project? Project { get; set; }
    public int? BuddyId { get; set; }
    public User? Buddy { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? GraduatedAt { get; set; }
    public List<MissionProgress> Progress { get; set; } = [];
}

public class MissionProgress
{
    public int Id { get; set; }
    public int EnrollmentId { get; set; }
    public Enrollment? Enrollment { get; set; }
    public int MissionId { get; set; }
    public Mission? Mission { get; set; }
    public MissionStatus Status { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? ReviewNote { get; set; }
}
