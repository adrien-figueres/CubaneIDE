using Cubane.Core.Files;
using Cubane.Core.Workspace;
using System.Diagnostics;

var root = Directory.CreateTempSubdirectory("CubanePerf-");
try
{
    var data = string.Concat(Enumerable.Repeat("ligne de test 0123456789\r\n", 18_000));
    for (int i = 0; i < 32; i++)
        File.WriteAllText(Path.Combine(root.FullName, i + ".txt"), data);

    await Measure("Recherche sans résultat", () => ProjectTextSearch.SearchAsync(root.FullName, "absent"));
    var snapshot = ProjectSnapshot.Capture(root.FullName);
    await Measure("Empreinte x100", () =>
    {
        for (int i = 0; i < 100; i++) snapshot.GetDigest();
        return Task.CompletedTask;
    });
    var big = string.Concat(Enumerable.Repeat(data.Replace("\r", ""), 10));
    await Measure("Enregistrement UTF-8", () => TextFileService.SaveAsync(
        Path.Combine(root.FullName, "save"), big, new TextFileFormat(TextEncodingKind.Utf8, LineEnding.Lf)));
}
finally
{
    root.Delete(recursive: true);
}

static async Task Measure(string name, Func<Task> run)
{
    await run();
    var times = new double[7];
    var before = GC.GetTotalAllocatedBytes(true);
    for (int i = 0; i < times.Length; i++)
    {
        var start = Stopwatch.GetTimestamp();
        await run();
        times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
    var allocated = (GC.GetTotalAllocatedBytes(true) - before) / times.Length;
    Array.Sort(times);
    Console.WriteLine($"{name} · médiane {times[times.Length / 2]:F2} ms · moyenne {allocated / 1024} Kio alloués");
}
