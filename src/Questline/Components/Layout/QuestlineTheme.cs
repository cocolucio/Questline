using MudBlazor;

namespace Questline.Components.Layout;

public static class QuestlineTheme
{
    public static readonly MudTheme Theme = new()
    {
        PaletteDark = new PaletteDark
        {
            Primary = "#8B5CF6",
            Secondary = "#FBBF24",
            Tertiary = "#22D3EE",
            Success = "#34D399",
            Background = "#0F0B1E",
            Surface = "#1A1433",
            AppbarBackground = "#160F2E",
            AppbarText = "#F5F3FF",
            DrawerBackground = "#160F2E",
            TextPrimary = "#EDE9FE",
            TextSecondary = "#A78BFA",
            LinesDefault = "#2E2552",
        },
    };
}
