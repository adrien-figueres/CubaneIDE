using Cubane.Core.Settings;

namespace Cubane.Core.Appearance;

/// <summary>Le calendrier change le thème affiché sans écraser la préférence habituelle.</summary>
public static class HolidayTheme
{
    public static string DisplayName(DateOnly day) => $"{ThemeCatalog.Holidays.Name} {day.Year}";

    // Le 1er janvier porte le nouveau millésime mais prolonge la saison de décembre.
    private static int? Season(DateOnly day) => (day.Month, day.Day) switch
    {
        (12, >= 20) => day.Year,
        (1, 1) => day.Year - 1,
        _ => null
    };

    public static bool IsHoliday(DateOnly day) => Season(day).HasValue;

    public static string Resolve(AppSettings settings, DateOnly day)
    {
        if (Season(day) is int season && settings.SkippedHolidaySeason != season)
            return ThemeCatalog.HolidaysId;
        return ThemeCatalog.Normalize(settings.Theme);
    }

    public static void Select(AppSettings settings, string theme, DateOnly day)
    {
        var id = ThemeCatalog.Normalize(theme);
        var season = Season(day);
        settings.SkippedHolidaySeason = id == ThemeCatalog.HolidaysId ? null : season;
        if (season is null || id != ThemeCatalog.HolidaysId)
            settings.Theme = id;
    }
}
