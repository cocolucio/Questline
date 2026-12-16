using Questline.Domain;

namespace Questline.Tests;

public class ManualMissionRulesTests
{
    private const int BuddyId = 42;
    private static readonly FixedTimeProvider Time = new(new DateTimeOffset(2026, 3, 2, 9, 0, 0, TimeSpan.Zero));

    // Level 1: missions 1 (Manual), 2 (Quiz), 3 (AutoCommit). Level 2: mission 4 (Manual).
    private static Enrollment NewEnrollment()
    {
        var project = new Project
        {
            Levels =
            [
                new Level
                {
                    Id = 1, Order = 1,
                    Missions =
                    [
                        new Mission { Id = 1, Xp = 10, ValidationType = ValidationType.Manual },
                        new Mission { Id = 2, Xp = 20, ValidationType = ValidationType.Quiz },
                        new Mission { Id = 3, Xp = 30, ValidationType = ValidationType.AutoCommit },
                    ],
                },
                new Level { Id = 2, Order = 2, Missions = [new Mission { Id = 4, Xp = 40, ValidationType = ValidationType.Manual }] },
            ],
        };
        return new Enrollment { Id = 7, Project = project, BuddyId = BuddyId };
    }

    private static MissionStatus StatusOf(Enrollment e, int missionId) =>
        e.Progress.FirstOrDefault(p => p.MissionId == missionId)?.Status ?? MissionStatus.NotStarted;

    [Fact]
    public void Submitting_moves_a_not_started_manual_mission_to_pending_approval()
    {
        var e = NewEnrollment();
        Assert.Equal(SubmitResult.Submitted, ManualMissionRules.Submit(e, 1, Time));
        var progress = e.Progress.Single(p => p.MissionId == 1);
        Assert.Equal(MissionStatus.PendingApproval, progress.Status);
        Assert.Equal(Time.Now, progress.SubmittedAt);
    }

    [Fact]
    public void A_pending_mission_cannot_be_submitted_twice()
    {
        var e = NewEnrollment();
        ManualMissionRules.Submit(e, 1, Time);
        Assert.Equal(SubmitResult.AlreadySubmitted, ManualMissionRules.Submit(e, 1, Time));
    }

    [Fact]
    public void A_mission_in_a_locked_level_cannot_be_submitted()
    {
        var e = NewEnrollment();
        Assert.Equal(SubmitResult.LevelLocked, ManualMissionRules.Submit(e, 4, Time));
        Assert.Empty(e.Progress);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Quiz_and_auto_missions_cannot_be_submitted_or_reviewed(int missionId)
    {
        var e = NewEnrollment();
        Assert.Equal(SubmitResult.NotManual, ManualMissionRules.Submit(e, missionId, Time));
        Assert.Empty(e.Progress);

        // Even if one somehow ended up pending, the buddy cannot approve or reject it.
        e.Progress.Add(new MissionProgress { MissionId = missionId, Status = MissionStatus.PendingApproval });
        Assert.Equal(ReviewResult.NotManual, ManualMissionRules.CanReview(e, missionId, BuddyId));
        Assert.Equal(ReviewResult.NotManual, ManualMissionRules.Reject(e, missionId, BuddyId, null));
        Assert.Equal(MissionStatus.PendingApproval, StatusOf(e, missionId));
    }

    [Fact]
    public void Only_the_enrollments_buddy_can_approve_or_reject()
    {
        var e = NewEnrollment();
        ManualMissionRules.Submit(e, 1, Time);

        Assert.Equal(ReviewResult.NotBuddy, ManualMissionRules.CanReview(e, 1, BuddyId + 1));
        Assert.Equal(ReviewResult.NotBuddy, ManualMissionRules.Reject(e, 1, BuddyId + 1, "no"));
        Assert.Equal(MissionStatus.PendingApproval, StatusOf(e, 1));

        Assert.Equal(ReviewResult.Allowed, ManualMissionRules.CanReview(e, 1, BuddyId));
    }

    [Fact]
    public void A_mission_that_is_not_pending_cannot_be_reviewed()
    {
        var e = NewEnrollment();
        Assert.Equal(ReviewResult.NotPending, ManualMissionRules.CanReview(e, 1, BuddyId));
    }

    [Fact]
    public void Rejecting_returns_the_mission_to_not_started_with_the_note_and_it_can_be_submitted_again()
    {
        var e = NewEnrollment();
        ManualMissionRules.Submit(e, 1, Time);

        Assert.Equal(ReviewResult.Allowed, ManualMissionRules.Reject(e, 1, BuddyId, "  Please read chapter 3 too. "));
        var progress = e.Progress.Single(p => p.MissionId == 1);
        Assert.Equal(MissionStatus.NotStarted, progress.Status);
        Assert.Equal("Please read chapter 3 too.", progress.ReviewNote);
        Assert.Null(progress.SubmittedAt);

        Assert.Equal(SubmitResult.Submitted, ManualMissionRules.Submit(e, 1, Time));
        Assert.Null(progress.ReviewNote);
    }

    [Fact]
    public void Rejecting_without_a_note_keeps_no_note()
    {
        var e = NewEnrollment();
        ManualMissionRules.Submit(e, 1, Time);
        ManualMissionRules.Reject(e, 1, BuddyId, " ");
        Assert.Null(e.Progress.Single().ReviewNote);
    }
}
