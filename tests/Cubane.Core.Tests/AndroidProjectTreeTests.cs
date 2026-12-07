using Cubane.Core.Projects;

namespace Cubane.Core.Tests;

public class AndroidProjectTreeTests
{
    [Fact]
    public void GroupsModulesSourcesManifestsAndGradleWithoutGeneratedFiles()
    {
        using var dir = new TempDirectory();
        void Write(string relative)
        {
            var file = Path.Combine(dir.Path, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "");
        }
        Write("settings.gradle.kts");
        Write("app/build.gradle.kts");
        Write("app/src/main/AndroidManifest.xml");
        Write("app/src/main/kotlin/com/example/app/Main.kt");
        Write("app/src/test/java/com/example/Test.java");
        Write("app/src/main/res/layout/main.xml");
        Write("app/build/generated/Noise.kt");
        Write("feature/login/build.gradle");
        Write("feature/login/src/main/java/Login.java");
        Write("gradle/libs.versions.toml");
        var root = AndroidProjectTree.Root(dir.Path);
        var children = AndroidProjectTree.Children(root);
        Assert.Equal(2, children.Count(e => e.Kind == AndroidTreeKind.Module));
        var module = Assert.Single(children, e => e.Name == "app");
        var groups = AndroidProjectTree.Children(module);
        Assert.Contains(groups, e => e.Name == "res");
        Assert.DoesNotContain(groups, e => e.Name == "build");
        var main = Assert.Single(groups, e => e.Name == "kotlin + java");
        var package = Assert.Single(AndroidProjectTree.Children(main));
        Assert.Equal("com.example.app", package.Name);
        Assert.False(package.IsVirtual);
        Assert.EndsWith("Main.kt", Assert.Single(AndroidProjectTree.Children(package)).Path);
        Assert.Contains(groups, e => e.Name == "kotlin + java (test)");
        var manifest = Assert.Single(AndroidProjectTree.Children(Assert.Single(groups, e => e.Kind == AndroidTreeKind.Manifests)));
        Assert.True(File.Exists(manifest.Path));
        var scripts = AndroidProjectTree.Children(Assert.Single(children, e => e.Kind == AndroidTreeKind.Gradle));
        Assert.Equal(4, scripts.Count);
        Assert.All(scripts, e => Assert.True(File.Exists(e.Path)));
        Assert.All(groups.Where(e => e.Kind is AndroidTreeKind.Sources or AndroidTreeKind.Manifests), e => Assert.True(e.IsVirtual));
    }

    [Fact]
    public void PackageCompactionStopsAtFilesAndBranches()
    {
        using var dir = new TempDirectory();
        var source = Path.Combine(dir.Path, "java");
        Directory.CreateDirectory(Path.Combine(source, "com", "example", "one"));
        Directory.CreateDirectory(Path.Combine(source, "com", "example", "two"));
        File.WriteAllText(Path.Combine(source, "com", "Root.java"), "");
        var package = Assert.Single(AndroidProjectTree.Children(new("sources", dir.Path, AndroidTreeKind.Sources)));
        Assert.Equal("com", package.Name);
        var contents = AndroidProjectTree.Children(package);
        Assert.Contains(contents, e => e.Name == "Root.java");
        var example = Assert.Single(contents, e => e.IsDirectory);
        Assert.Equal("example", example.Name);
        Assert.Equal(2, AndroidProjectTree.Children(example).Count);
    }

    [Fact]
    public void ModuleOpenedDirectlyKeepsItsScriptsAndSources()
    {
        using var dir = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(dir.Path, "src", "main"));
        File.WriteAllText(Path.Combine(dir.Path, "build.gradle"), "");
        var entries = AndroidProjectTree.Children(AndroidProjectTree.Root(dir.Path));
        Assert.Equal(2, entries.Count);
        Assert.Single(entries, e => e.Kind == AndroidTreeKind.Module);
        Assert.Single(AndroidProjectTree.Children(Assert.Single(entries, e => e.Kind == AndroidTreeKind.Gradle)));
    }

    [Fact]
    public void SamePackageInJavaAndKotlinKeepsBothPhysicalTargetsIdentifiable()
    {
        using var dir = new TempDirectory();
        foreach (var language in new[] { "java", "kotlin" })
        {
            var package = Path.Combine(dir.Path, language, "com", "example");
            Directory.CreateDirectory(package);
            File.WriteAllText(Path.Combine(package, language == "java" ? "A.java" : "B.kt"), "");
        }
        var packages = AndroidProjectTree.Children(new("sources", dir.Path, AndroidTreeKind.Sources));
        Assert.Equal(2, packages.Count);
        Assert.Contains(packages, e => e.Name == "com.example (java)");
        Assert.Contains(packages, e => e.Name == "com.example (kotlin)");
        Assert.All(packages, e => Assert.Single(AndroidProjectTree.Children(e)));
    }
}
