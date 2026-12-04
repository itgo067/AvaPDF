using MudBlazor;

namespace AvaPDF.Web.Theme;

/// <summary>
/// Neutral blue instead of MudBlazor's default violet, chosen to sit closer to the desktop app's
/// Semi palette. Change the few colour values here to re-skin the whole host.
/// </summary>
public static class AvaPdfTheme
{
    public const string Accent = "#2B6CF6";

    public static MudTheme Create() => new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = Accent,
            PrimaryContrastText = "#FFFFFF",
            Secondary = "#5B7391",
            AppbarBackground = "#FFFFFF",
            AppbarText = "#1F2329",
            Background = "#F4F6F9",
            Surface = "#FFFFFF",
            DrawerBackground = "#FFFFFF",
            DrawerText = "#1F2329",
            TextPrimary = "#1F2329",
            TextSecondary = "#646A73",
            TextDisabled = "#A6ADB8",
            Divider = "#E3E7ED",
            LinesDefault = "#E3E7ED",
            LinesInputs = "#CFD6DF",
            ActionDefault = "#646A73",
            TableStriped = "#F7F9FC",
            Info = "#2B6CF6",
            Success = "#1F8A54",
            Warning = "#B8791B",
            Error = "#C6403A",
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#7FA5FF",
            PrimaryContrastText = "#0F1217",
            Secondary = "#9DB2CC",
            AppbarBackground = "#1B1E24",
            AppbarText = "#E7E9ED",
            Background = "#14171B",
            Surface = "#1B1E24",
            DrawerBackground = "#1B1E24",
            DrawerText = "#E7E9ED",
            TextPrimary = "#E7E9ED",
            TextSecondary = "#9AA3AD",
            TextDisabled = "#6A737E",
            Divider = "#2A2F37",
            LinesDefault = "#2A2F37",
            LinesInputs = "#3A414B",
            ActionDefault = "#9AA3AD",
            TableStriped = "#20242B",
            Info = "#7FA5FF",
            Success = "#4CC48A",
            Warning = "#E0A947",
            Error = "#F0786E",
        },
        LayoutProperties = new LayoutProperties
        {
            DefaultBorderRadius = "10px",
        },
    };
}
