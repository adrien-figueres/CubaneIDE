using Cubane.Core.Appearance;
using Cubane.Core.Settings;

namespace Cubane.Core.Tests;

public class HolidayThemeTests
{
    [Theory]
    [InlineData(2025, 12, 25, true)]
    [InlineData(2026, 12, 19, false)]
    [InlineData(2026, 12, 20, true)]
    [InlineData(2026, 12, 31, true)]
    [InlineData(2027, 1, 1, true)]
    [InlineData(2027, 1, 2, false)]
    [InlineData(2027, 12, 25, true)]
    [InlineData(2028, 2, 29, false)]
    [InlineData(2034, 1, 1, true)]
    [InlineData(2034, 1, 2, false)]
    public void HolidaysRecurEveryYearWithoutChangingThePreference(int year, int month, int day, bool festive)
    {
        var settings = new AppSettings { Theme = ThemeCatalog.SystemId };
        var date = new DateOnly(year, month, day);
        Assert.Equal($"Fêtes {year}", HolidayTheme.DisplayName(date));
        Assert.Equal(festive, HolidayTheme.IsHoliday(date));
        var shown = HolidayTheme.Resolve(settings, date);
        Assert.Equal(festive ? ThemeCatalog.HolidaysId : ThemeCatalog.SystemId, shown);
        Assert.Equal(ThemeCatalog.SystemId, settings.Theme);
    }

    [Fact]
    public void ManualChoiceSurvivesRestartAndReturningToSnowKeepsThatChoice()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);
        var settings = new AppSettings { Theme = ThemeCatalog.LightId };
        var christmas = new DateOnly(2026, 12, 25);
        HolidayTheme.Select(settings, ThemeCatalog.GraphiteId, christmas);
        store.Save(settings);
        var loaded = store.Load();
        Assert.Equal(ThemeCatalog.GraphiteId, HolidayTheme.Resolve(loaded, christmas));
        Assert.Equal(ThemeCatalog.GraphiteId, HolidayTheme.Resolve(loaded, new DateOnly(2027, 1, 1)));
        Assert.Equal(ThemeCatalog.HolidaysId, HolidayTheme.Resolve(loaded, new DateOnly(2027, 12, 20)));
        Assert.Equal(ThemeCatalog.GraphiteId, HolidayTheme.Resolve(loaded, new DateOnly(2028, 1, 2)));
        HolidayTheme.Select(loaded, ThemeCatalog.HolidaysId, christmas);
        store.Save(loaded);
        loaded = store.Load();
        Assert.Equal(ThemeCatalog.HolidaysId, HolidayTheme.Resolve(loaded, christmas));
        Assert.Equal(ThemeCatalog.GraphiteId, HolidayTheme.Resolve(loaded, new DateOnly(2027, 1, 2)));
    }

    [Fact]
    public void NewYearsDayOverrideEndsBeforeNextChristmas()
    {
        var settings = new AppSettings();
        var newYear = new DateOnly(2031, 1, 1);
        HolidayTheme.Select(settings, ThemeCatalog.LightId, newYear);
        Assert.Equal(ThemeCatalog.LightId, HolidayTheme.Resolve(settings, newYear));
        Assert.Equal(ThemeCatalog.HolidaysId, HolidayTheme.Resolve(settings, new DateOnly(2031, 12, 20)));
        Assert.Equal(ThemeCatalog.LightId, HolidayTheme.Resolve(settings, new DateOnly(2032, 1, 2)));
    }

    [Fact]
    public void LegacyOptOutOnlyAppliesToItsOwnSeason()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);
        File.WriteAllText(store.FilePath, """{"Theme":"System","AutomaticHolidayTheme2026":false}""");
        var settings = store.Load();
        store.Save(settings);
        Assert.DoesNotContain("AutomaticHolidayTheme2026", File.ReadAllText(store.FilePath));
        var loaded = store.Load();
        Assert.Equal(ThemeCatalog.SystemId, HolidayTheme.Resolve(loaded, new DateOnly(2027, 1, 1)));
        Assert.Equal(ThemeCatalog.HolidaysId, HolidayTheme.Resolve(loaded, new DateOnly(2027, 12, 20)));
        Assert.Equal(ThemeCatalog.SystemId, HolidayTheme.Resolve(loaded, new DateOnly(2028, 1, 2)));
    }

    [Fact]
    public void LegacyHolidayPreferenceFallsBackToDefaultButNewExplicitChoiceIsPermanent()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);
        File.WriteAllText(store.FilePath, """{"Theme":"Holidays2026"}""");
        var settings = store.Load();
        var after = new DateOnly(2027, 1, 2);
        Assert.Equal(ThemeCatalog.HolidaysId, HolidayTheme.Resolve(settings, new DateOnly(2026, 12, 25)));
        Assert.Equal(ThemeCatalog.DarkId, HolidayTheme.Resolve(settings, after));
        HolidayTheme.Select(settings, ThemeCatalog.HolidaysId, after);
        store.Save(settings);
        Assert.Equal(ThemeCatalog.HolidaysId, HolidayTheme.Resolve(store.Load(), after));
        File.WriteAllText(store.FilePath, """{"Theme":"Holidays2026","AutomaticHolidayTheme2026":true}""");
        Assert.Equal(ThemeCatalog.HolidaysId, store.Load().Theme);
    }
}
