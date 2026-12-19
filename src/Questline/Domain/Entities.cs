namespace Questline.Domain;

public enum ValidationType { Manual, Quiz, AutoCommit, AutoPr }

public enum UserRole { Newcomer, Lead, Buddy }

public enum MissionStatus { NotStarted, PendingApproval, Completed }

public enum RedemptionStatus { Requested, Delivered, Rejected }

public class Project
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsTemplate { get; set; }
    /// <summary>Whether its newcomers can exchange XP for awards. Off by default.</summary>
    public bool AwardsEnabled { get; set; }
    /// <summary>Whether missions' deadlines apply. Off by default; turning it off keeps each mission's DueDays.</summary>
    public bool DueDatesEnabled { get; set; }
    public List<Level> Levels { get; set; } = [];
    public List<Award> Awards { get; set; } = [];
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
    /// <summary>Due this many days (1 to 365) after each newcomer's start; null means no deadline.</summary>
    public int? DueDays { get; set; }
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
    public List<Redemption> Redemptions { get; set; } = [];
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

public class Award
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public Project? Project { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>An emoji.</summary>
    public string Icon { get; set; } = "";
    public int XpCost { get; set; }
    /// <summary>Units left; null means unlimited.</summary>
    public int? Stock { get; set; }
    /// <summary>Archived awards stay for the history of redemptions but can't be redeemed.</summary>
    public bool IsActive { get; set; } = true;
}

public class Redemption
{
    public int Id { get; set; }
    public int EnrollmentId { get; set; }
    public Enrollment? Enrollment { get; set; }
    public int AwardId { get; set; }
    public Award? Award { get; set; }
    /// <summary>The award's cost when it was requested; later price changes don't alter it.</summary>
    public int XpCost { get; set; }
    public RedemptionStatus Status { get; set; }
    public DateTimeOffset RequestedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    /// <summary>Optional note from the lead.</summary>
    public string? Note { get; set; }
}
