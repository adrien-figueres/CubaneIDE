using Cubane.Core.Files;

namespace Cubane.Core.Tests;

public class WindowsFileAssociationsTests
{
    [Fact]
    public void NormalizesExtensionsAndRemovesDuplicates() =>
        Assert.Equal([".txt", ".ini", ".json"], WindowsFileAssociations.ParseExtensions("TXT; .ini, .JSON\n.txt"));

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData(".txt\\shell")]
    [InlineData("*.txt")]
    [InlineData(".txt/command")]
    public void RejectsInvalidExtensions(string value) =>
        Assert.Throws<ArgumentException>(() => WindowsFileAssociations.ParseExtensions(value));

    [Fact]
    public void RegistersQuotedCommandAndCapabilitiesWithoutTakingOverDefaults()
    {
        var executable = Path.Combine(Path.GetTempPath(), "Cubane avec espaces", "Cubane.exe");
        var values = WindowsFileAssociations.CreateRegistration(executable, ".txt .ini .json");
        Assert.Contains(values, v => v.Key == @"Software\Classes\Cubane.TextFile\shell\open\command"
            && v.Value == $"\"{executable}\" \"%1\"");
        Assert.Contains(values, v => v.Key == @"Software\RegisteredApplications" && v.Name == "Cubane");
        foreach (var extension in new[] { ".txt", ".ini", ".json" })
        {
            Assert.Contains(values, v => v.Key == WindowsFileAssociations.CapabilitiesPath + @"\FileAssociations"
                && v.Name == extension && v.Value == WindowsFileAssociations.ProgId);
            Assert.Contains(values, v => v.Key == $@"Software\Classes\{extension}\OpenWithProgids");
        }
        Assert.All(values, v =>
        {
            Assert.StartsWith(@"Software\", v.Key);
            Assert.DoesNotContain("UserChoice", v.Key);
            Assert.DoesNotContain(v.Key, new[] { @"Software\Classes\.txt", @"Software\Classes\.ini", @"Software\Classes\.json" });
        });
    }

    [Fact]
    public void AllSuggestedExtensionsAreValid() =>
        Assert.Contains(".json", WindowsFileAssociations.ParseExtensions(WindowsFileAssociations.SuggestedExtensions));

    [Theory]
    [InlineData("Cubane.exe")]
    [InlineData("/tmp/Cubane.dll")]
    [InlineData("/tmp/Cubane\".exe")]
    public void RejectsInvalidExecutable(string executable) =>
        Assert.Throws<ArgumentException>(() => WindowsFileAssociations.CreateRegistration(executable, ".txt"));
}
