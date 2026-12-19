using Questline.Domain;

namespace Questline.Components.Shared;

/// <summary>Each role's one-line description and icon, shared by the home page and the help page.</summary>
public static class RoleInfo
{
    public static string Description(UserRole role) => role switch
    {
        UserRole.Newcomer => "Follows the quest map and completes missions.",
        UserRole.Buddy => "Reviews and approves manual missions.",
        _ => "Creates projects, edits missions and enrolls newcomers.",
    };

    public static string Icon(UserRole role) => role switch
    {
        UserRole.Newcomer => "🧙",
        UserRole.Buddy => "🛡️",
        _ => "👑",
    };

    /// <summary>The role's section id on the help page, also its value in /help?role=.</summary>
    public static string Anchor(UserRole role) => role.ToString().ToLowerInvariant();

    /// <summary>Where the role lands after picking a user, also where the header logo leads.</summary>
    public static string StartPage(UserRole role) => role switch
    {
        UserRole.Newcomer => "/quest",
        UserRole.Buddy => "/approvals",
        _ => "/projects",
    };
}
