namespace Questline.Domain;

public enum SubmitResult { Submitted, NotManual, LevelLocked, AlreadySubmitted }

public enum ReviewResult { Allowed, NotManual, NotBuddy, NotPending }

/// <summary>
/// Manual missions: the newcomer submits, the enrollment's buddy approves or rejects.
/// Approval itself goes through QuestRules.Complete (via the completion service).
/// </summary>
public static class ManualMissionRules
{
    private static Mission MissionOf(Enrollment enrollment, int missionId) =>
        QuestRules.Missions(enrollment).Single(m => m.Id == missionId);

    private static Level LevelOf(Enrollment enrollment, int missionId) =>
        enrollment.Project!.Levels.Single(l => l.Missions.Any(m => m.Id == missionId));

    public static SubmitResult CanSubmit(Enrollment enrollment, int missionId)
    {
        if (MissionOf(enrollment, missionId).ValidationType != ValidationType.Manual) return SubmitResult.NotManual;
        if (!QuestRules.IsLevelUnlocked(enrollment, LevelOf(enrollment, missionId))) return SubmitResult.LevelLocked;
        if (QuestRules.StatusOf(enrollment, MissionOf(enrollment, missionId)) != MissionStatus.NotStarted)
            return SubmitResult.AlreadySubmitted;
        return SubmitResult.Submitted;
    }

    /// <summary>Moves a NotStarted manual mission in an unlocked level to PendingApproval.</summary>
    public static SubmitResult Submit(Enrollment enrollment, int missionId, TimeProvider time)
    {
        var result = CanSubmit(enrollment, missionId);
        if (result != SubmitResult.Submitted) return result;

        var progress = enrollment.Progress.FirstOrDefault(p => p.MissionId == missionId);
        if (progress is null)
        {
            progress = new MissionProgress { EnrollmentId = enrollment.Id, MissionId = missionId };
            enrollment.Progress.Add(progress);
        }
        progress.Status = MissionStatus.PendingApproval;
        progress.SubmittedAt = time.GetUtcNow();
        progress.ReviewNote = null;
        return result;
    }

    /// <summary>Only the enrollment's buddy may approve or reject, and only a pending manual mission.</summary>
    public static ReviewResult CanReview(Enrollment enrollment, int missionId, int reviewerId)
    {
        var mission = MissionOf(enrollment, missionId);
        if (mission.ValidationType != ValidationType.Manual) return ReviewResult.NotManual;
        if (enrollment.BuddyId != reviewerId) return ReviewResult.NotBuddy;
        if (QuestRules.StatusOf(enrollment, mission) != MissionStatus.PendingApproval) return ReviewResult.NotPending;
        return ReviewResult.Allowed;
    }

    /// <summary>Returns the mission to NotStarted, keeping the buddy's optional note for the newcomer.</summary>
    public static ReviewResult Reject(Enrollment enrollment, int missionId, int reviewerId, string? note)
    {
        var result = CanReview(enrollment, missionId, reviewerId);
        if (result != ReviewResult.Allowed) return result;

        var progress = enrollment.Progress.Single(p => p.MissionId == missionId);
        progress.Status = MissionStatus.NotStarted;
        progress.SubmittedAt = null;
        progress.ReviewNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        return result;
    }
}
