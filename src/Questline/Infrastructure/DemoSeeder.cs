using Questline.Domain;

namespace Questline.Infrastructure;

/// <summary>Creates the database and seeds the demo when no project exists.</summary>
public static class DemoSeeder
{
    public const string DemoProjectName = "Acme Storefront";

    public static void EnsureSeeded(QuestlineDbContext db, TimeProvider time)
    {
        db.Database.EnsureCreated();
        if (db.Projects.Any()) return;

        var template = BuildTemplate();
        var demo = CopyOf(template, DemoProjectName);

        var lead = new User { Name = "Morgan Lee", Role = UserRole.Lead };
        var buddy = new User { Name = "Sam Ortiz", Role = UserRole.Buddy };
        var midQuest = new User { Name = "Jamie Chen", Role = UserRole.Newcomer };
        var graduate = new User { Name = "Riley Novak", Role = UserRole.Newcomer };

        var now = time.GetUtcNow();
        var missions = demo.Levels.OrderBy(l => l.Order).SelectMany(l => l.Missions.OrderBy(m => m.Order)).ToList();
        Mission Find(string title) => missions.Single(m => m.Title == title);

        // Mid-quest: level 1 done, level 2 in progress with one manual mission awaiting approval.
        var jamie = new Enrollment { Newcomer = midQuest, Project = demo, Buddy = buddy, StartedAt = now.AddDays(-4) };
        foreach (var mission in demo.Levels.Single(l => l.Order == 1).Missions)
            jamie.Progress.Add(Done(mission, now.AddDays(-3)));
        jamie.Progress.Add(Done(Find("Run the project locally"), now.AddDays(-2)));
        jamie.Progress.Add(new MissionProgress
        {
            Mission = Find("Architecture walkthrough"),
            Status = MissionStatus.PendingApproval,
            SubmittedAt = now.AddHours(-5),
        });

        // Graduated: everything completed.
        var riley = new Enrollment
        {
            Newcomer = graduate, Project = demo, Buddy = buddy,
            StartedAt = now.AddDays(-30), GraduatedAt = now.AddDays(-18),
        };
        for (var i = 0; i < missions.Count; i++)
            riley.Progress.Add(Done(missions[i], now.AddDays(-30 + 1 + i)));
        riley.Progress[^1].CompletedAt = riley.GraduatedAt;

        db.AddRange(template, demo, lead);
        db.AddRange(jamie, riley);
        db.SaveChanges();
    }

    private static MissionProgress Done(Mission mission, DateTimeOffset at) =>
        new() { Mission = mission, Status = MissionStatus.Completed, SubmittedAt = at, CompletedAt = at };

    private static Project BuildTemplate() => new()
    {
        Name = "Standard onboarding",
        IsTemplate = true,
        Levels =
        [
            new Level
            {
                Order = 1, Title = "Welcome aboard", BadgeName = "Explorer", BadgeIcon = "🧭",
                Missions =
                [
                    Manual(1, "Meet your buddy", "Have a 30-minute intro chat with your buddy.", 50),
                    Manual(2, "Read the team handbook", "Read the handbook: rituals, channels and on-call.", 50),
                    Manual(3, "Set up your workstation", "Install the tools and get access to the repositories.", 100),
                ],
            },
            new Level
            {
                Order = 2, Title = "Know the codebase", BadgeName = "Cartographer", BadgeIcon = "🗺️",
                Missions =
                [
                    Manual(1, "Run the project locally", "Clone the repository, build it and run the tests.", 100),
                    new Mission
                    {
                        Order = 2, Title = "Architecture quiz", Xp = 150, ValidationType = ValidationType.Quiz,
                        Description = "Answer three questions about how the system is put together.",
                        QuizQuestions =
                        [
                            new QuizQuestion
                            {
                                Order = 1, Text = "Where do business rules live?",
                                Options = ["In the Razor pages", "In the Domain layer", "In the database"], CorrectOptionIndex = 1,
                            },
                            new QuizQuestion
                            {
                                Order = 2, Text = "How is the database schema created?",
                                Options = ["EF migrations", "EnsureCreated on startup", "A SQL script run by hand", "It is not"], CorrectOptionIndex = 1,
                            },
                            new QuizQuestion
                            {
                                Order = 3, Text = "Who approves manual missions?",
                                Options = ["The buddy", "The newcomer"], CorrectOptionIndex = 0,
                            },
                        ],
                    },
                    Manual(3, "Architecture walkthrough", "Walk through the architecture with your buddy.", 100),
                ],
            },
            new Level
            {
                Order = 3, Title = "First contribution", BadgeName = "Committer", BadgeIcon = "⚒️",
                Missions =
                [
                    new Mission
                    {
                        Order = 1, Title = "Make your first commit", Xp = 200, ValidationType = ValidationType.AutoCommit,
                        Description = "Push your first commit to the repository. It completes itself.",
                    },
                ],
            },
            new Level
            {
                Order = 4, Title = "Ship it", BadgeName = "Shipper", BadgeIcon = "🚀",
                Missions =
                [
                    new Mission
                    {
                        Order = 1, Title = "Get your first PR merged", Xp = 300, ValidationType = ValidationType.AutoPr,
                        Description = "Open a pull request and get it merged. It completes itself.",
                    },
                ],
            },
            new Level
            {
                Order = 5, Title = "Part of the crew", BadgeName = "Crew member", BadgeIcon = "🏆",
                Missions =
                [
                    Manual(1, "Pair on a production issue", "Pair with a teammate on a real production issue.", 150),
                    Manual(2, "Share your takeaways", "Present what you learned during onboarding to the team.", 150),
                ],
            },
        ],
    };

    private static Mission Manual(int order, string title, string description, int xp) =>
        new() { Order = order, Title = title, Description = description, Xp = xp, ValidationType = ValidationType.Manual };

    private static Project CopyOf(Project template, string name) => new()
    {
        Name = name,
        Levels = template.Levels.Select(l => new Level
        {
            Order = l.Order, Title = l.Title, BadgeName = l.BadgeName, BadgeIcon = l.BadgeIcon,
            Missions = l.Missions.Select(m => new Mission
            {
                Order = m.Order, Title = m.Title, Description = m.Description, Xp = m.Xp, ValidationType = m.ValidationType,
                QuizQuestions = m.QuizQuestions.Select(q => new QuizQuestion
                {
                    Order = q.Order, Text = q.Text, Options = [.. q.Options], CorrectOptionIndex = q.CorrectOptionIndex,
                }).ToList(),
            }).ToList(),
        }).ToList(),
    };
}
