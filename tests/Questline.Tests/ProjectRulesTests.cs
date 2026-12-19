using Questline.Domain;

namespace Questline.Tests;

public class ProjectRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static Project Template(int levelCount = 5) => new()
    {
        Name = "Template",
        IsTemplate = true,
        Levels = Enumerable.Range(1, levelCount).Select(order => new Level
        {
            Order = order, Title = $"Level {order}", BadgeName = $"Badge {order}", BadgeIcon = "🏅",
            Missions =
            [
                new Mission
                {
                    Order = 1, Title = $"Quiz {order}", Xp = 100, ValidationType = ValidationType.Quiz,
                    QuizQuestions = [new QuizQuestion { Order = 1, Text = "Q?", Options = ["a", "b"], CorrectOptionIndex = 1 }],
                },
                new Mission { Order = 2, Title = $"Manual {order}", Xp = 50 },
            ],
        }).ToList(),
    };

    private static Level LevelWith(int missionCount) => new()
    {
        Order = 1,
        Missions = Enumerable.Range(1, missionCount).Select(i => new Mission { Id = i, Order = i, Title = $"M{i}", Xp = 10 }).ToList(),
    };

    [Fact]
    public void Creating_from_a_template_copies_mission_deadlines_with_the_switch_off()
    {
        var template = Template();
        template.DueDatesEnabled = true;
        template.Levels[0].Missions[0].DueDays = 3;

        var project = ProjectRules.CreateFromTemplate(template, "Payments");

        Assert.False(project.DueDatesEnabled);
        Assert.Equal(template.Levels.SelectMany(l => l.Missions).Select(m => m.DueDays),
            project.Levels.SelectMany(l => l.Missions).Select(m => m.DueDays));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(366)]
    public void Deadlines_outside_1_to_365_days_are_refused_and_nothing_changes(int dueDays)
    {
        var level = LevelWith(1);
        var mission = level.Missions[0];
        mission.DueDays = 5;

        Assert.Contains("between 1 and 365 days", Assert.Throws<RuleViolationException>(
            () => ProjectRules.AddMission(level, "New", "", 10, ValidationType.Manual, dueDays)).Message);
        Assert.Contains("between 1 and 365 days", Assert.Throws<RuleViolationException>(
            () => ProjectRules.UpdateMission(mission, "M1", "", 10, ValidationType.Manual, dueDays)).Message);

        Assert.Single(level.Missions);
        Assert.Equal(5, mission.DueDays);
    }

    [Fact]
    public void Saving_a_deadline_sets_it_and_saving_none_clears_it()
    {
        var level = LevelWith(1);
        Assert.Equal(365, ProjectRules.AddMission(level, "New", "", 10, ValidationType.Manual, 365).DueDays);

        ProjectRules.UpdateMission(level.Missions[0], "M1", "", 10, ValidationType.Manual, 1);
        Assert.Equal(1, level.Missions[0].DueDays);
        ProjectRules.UpdateMission(level.Missions[0], "M1", "", 10, ValidationType.Manual, null);
        Assert.Null(level.Missions[0].DueDays);
    }

    [Fact]
    public void Creating_from_a_template_deep_copies_levels_badges_missions_and_quiz_questions()
    {
        var template = Template();

        var project = ProjectRules.CreateFromTemplate(template, "  Payments  ");

        Assert.Equal("Payments", project.Name);
        Assert.False(project.IsTemplate);
        Assert.Equal(template.Levels.Select(l => (l.Order, l.Title, l.BadgeName, l.BadgeIcon)),
            project.Levels.Select(l => (l.Order, l.Title, l.BadgeName, l.BadgeIcon)));
        Assert.Equal(template.Levels.SelectMany(l => l.Missions).Select(m => (m.Order, m.Title, m.Xp, m.ValidationType)),
            project.Levels.SelectMany(l => l.Missions).Select(m => (m.Order, m.Title, m.Xp, m.ValidationType)));

        var copiedQuestion = project.Levels[0].Missions[0].QuizQuestions.Single();
        var templateQuestion = template.Levels[0].Missions[0].QuizQuestions.Single();
        Assert.NotSame(templateQuestion, copiedQuestion);
        Assert.NotSame(templateQuestion.Options, copiedQuestion.Options);

        // Editing the copy leaves the template unchanged.
        ProjectRules.UpdateLevel(project.Levels[0], "Changed", "Changed badge", "⭐");
        ProjectRules.UpdateMission(project.Levels[0].Missions[0], "Changed", "", 999, ValidationType.Manual, null);
        ProjectRules.RemoveMission(project.Levels[1], project.Levels[1].Missions[1]);
        copiedQuestion.Options.Add("c");
        Assert.Equal("Level 1", template.Levels[0].Title);
        Assert.Equal("Badge 1", template.Levels[0].BadgeName);
        Assert.Equal(("Quiz 1", 100, ValidationType.Quiz),
            (template.Levels[0].Missions[0].Title, template.Levels[0].Missions[0].Xp, template.Levels[0].Missions[0].ValidationType));
        Assert.Equal(2, template.Levels[1].Missions.Count);
        Assert.Equal(["a", "b"], templateQuestion.Options);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    public void A_project_must_have_exactly_5_levels(int levelCount)
    {
        var e = Assert.Throws<RuleViolationException>(() => ProjectRules.CreateFromTemplate(Template(levelCount), "P"));
        Assert.Contains("exactly 5 levels", e.Message);
    }

    [Fact]
    public void Only_a_template_with_a_name_makes_a_project()
    {
        Assert.Throws<RuleViolationException>(() => ProjectRules.CreateFromTemplate(Template(), " "));
        var notTemplate = Template();
        notTemplate.IsTemplate = false;
        Assert.Throws<RuleViolationException>(() => ProjectRules.CreateFromTemplate(notTemplate, "P"));
    }

    [Theory]
    [InlineData("", 100, "title")]
    [InlineData("   ", 100, "title")]
    [InlineData("Ok", 0, "between 1 and 1000")]
    [InlineData("Ok", 1001, "between 1 and 1000")]
    [InlineData("Ok", -5, "between 1 and 1000")]
    public void Invalid_missions_are_refused_and_nothing_changes(string title, int xp, string message)
    {
        var level = LevelWith(1);
        var mission = level.Missions[0];

        Assert.Contains(message, Assert.Throws<RuleViolationException>(() => ProjectRules.AddMission(level, title, "", xp, ValidationType.Manual, null)).Message);
        Assert.Contains(message, Assert.Throws<RuleViolationException>(() => ProjectRules.UpdateMission(mission, title, "", xp, ValidationType.Manual, null)).Message);

        Assert.Single(level.Missions);
        Assert.Equal(("M1", 10), (mission.Title, mission.Xp));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void Xp_from_1_to_1000_is_accepted(int xp)
    {
        var level = LevelWith(1);

        var added = ProjectRules.AddMission(level, " New ", " Desc ", xp, ValidationType.AutoPr, null);
        ProjectRules.UpdateMission(level.Missions[0], "Edited", "", xp, ValidationType.Quiz, null);

        Assert.Equal((2, "New", "Desc", xp, ValidationType.AutoPr), (added.Order, added.Title, added.Description, added.Xp, added.ValidationType));
        Assert.Equal(("Edited", xp, ValidationType.Quiz), (level.Missions[0].Title, level.Missions[0].Xp, level.Missions[0].ValidationType));
    }

    [Fact]
    public void A_level_keeps_at_least_one_mission()
    {
        var level = LevelWith(1);

        var e = Assert.Throws<RuleViolationException>(() => ProjectRules.RemoveMission(level, level.Missions[0]));

        Assert.Contains("at least one mission", e.Message);
        Assert.Single(level.Missions);
    }

    [Fact]
    public void Removing_a_mission_renumbers_the_rest()
    {
        var level = LevelWith(3);

        ProjectRules.RemoveMission(level, level.Missions[0]);

        Assert.Equal([(2, 1), (3, 2)], level.Missions.Select(m => (m.Id, m.Order)));
    }

    [Fact]
    public void Missions_move_up_and_down_within_their_level()
    {
        var level = LevelWith(3);
        int[] Ids() => level.Missions.OrderBy(m => m.Order).Select(m => m.Id).ToArray();

        ProjectRules.MoveMission(level, level.Missions.Single(m => m.Id == 3), -1);
        Assert.Equal([1, 3, 2], Ids());

        ProjectRules.MoveMission(level, level.Missions.Single(m => m.Id == 1), 1);
        Assert.Equal([3, 1, 2], Ids());

        ProjectRules.MoveMission(level, level.Missions.Single(m => m.Id == 3), -1);
        ProjectRules.MoveMission(level, level.Missions.Single(m => m.Id == 2), 1);
        Assert.Equal([3, 1, 2], Ids());
    }

    [Fact]
    public void A_level_needs_a_title_and_a_badge()
    {
        var level = new Level { Title = "T", BadgeName = "B", BadgeIcon = "I" };

        Assert.Throws<RuleViolationException>(() => ProjectRules.UpdateLevel(level, "", "B", "I"));
        Assert.Throws<RuleViolationException>(() => ProjectRules.UpdateLevel(level, "T", " ", "I"));
        Assert.Throws<RuleViolationException>(() => ProjectRules.UpdateLevel(level, "T", "B", ""));
        Assert.Equal(("T", "B", "I"), (level.Title, level.BadgeName, level.BadgeIcon));
    }

    private static readonly User Newcomer = new() { Id = 1, Name = "Ada", Role = UserRole.Newcomer };
    private static readonly User Buddy = new() { Id = 2, Name = "Bo", Role = UserRole.Buddy };
    private static readonly Project Project = new() { Id = 7, Name = "Payments" };

    [Fact]
    public void Enrollment_starts_now_with_the_newcomer_buddy_and_project()
    {
        var enrollment = ProjectRules.Enroll(Newcomer, Buddy, Project, [], new FixedTimeProvider(Now));

        Assert.Equal((1, 2, 7, Now), (enrollment.NewcomerId, enrollment.BuddyId, enrollment.ProjectId, enrollment.StartedAt));
    }

    [Fact]
    public void Enrollment_needs_a_newcomer_a_buddy_and_a_project()
    {
        var time = new FixedTimeProvider(Now);
        Assert.Contains("newcomer", Assert.Throws<RuleViolationException>(() => ProjectRules.Enroll(null, Buddy, Project, [], time)).Message);
        Assert.Contains("buddy", Assert.Throws<RuleViolationException>(() => ProjectRules.Enroll(Newcomer, null, Project, [], time)).Message);
        Assert.Contains("project", Assert.Throws<RuleViolationException>(() => ProjectRules.Enroll(Newcomer, Buddy, null, [], time)).Message);
        Assert.Throws<RuleViolationException>(() => ProjectRules.Enroll(Buddy, Buddy, Project, [], time));
        Assert.Throws<RuleViolationException>(() => ProjectRules.Enroll(Newcomer, Newcomer, Project, [], time));
        Assert.Throws<RuleViolationException>(() => ProjectRules.Enroll(Newcomer, Buddy, Template(), [], time));
    }

    [Fact]
    public void A_newcomer_is_enrolled_in_a_project_only_once()
    {
        var time = new FixedTimeProvider(Now);
        var first = ProjectRules.Enroll(Newcomer, Buddy, Project, [], time);

        var e = Assert.Throws<RuleViolationException>(() => ProjectRules.Enroll(Newcomer, Buddy, Project, [first], time));
        Assert.Contains("already enrolled", e.Message);

        var otherProject = new Project { Id = 8, Name = "Other" };
        Assert.Equal(8, ProjectRules.Enroll(Newcomer, Buddy, otherProject, [first], time).ProjectId);
    }

    [Fact]
    public void A_new_newcomer_needs_a_name_and_a_github_username()
    {
        Assert.Throws<RuleViolationException>(() => ProjectRules.NewNewcomer("", "ada"));
        Assert.Throws<RuleViolationException>(() => ProjectRules.NewNewcomer("Ada", " "));

        var user = ProjectRules.NewNewcomer(" Ada ", " ada-gh ");

        Assert.Equal(("Ada", UserRole.Newcomer, "ada-gh"), (user.Name, user.Role, user.GitHubUsername));
    }
}
