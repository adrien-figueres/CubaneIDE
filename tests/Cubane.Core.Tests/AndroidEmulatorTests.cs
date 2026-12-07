using Cubane.Core.Devices;

namespace Cubane.Core.Tests;

public class AndroidEmulatorTests
{
    [Fact]
    public void ParseAvdList_IgnoresInfoLines()
    {
        var avds = AndroidEmulators.ParseAvdList("INFO    | Storing crashdata in: C:\\x\r\nPixel_8_API_35\r\nTablette\r\n\r\n");
        Assert.Equal(["Pixel_8_API_35", "Tablette"], avds);
    }

    [Fact]
    public void ParseDevices_ReadsSerialStateAndModel()
    {
        var output = """
            * daemon not running; starting now at tcp:5037
            * daemon started successfully
            List of devices attached
            emulator-5554          device product:sdk_gphone64_x86_64 model:sdk_gphone64_x86_64 device:emu64xa transport_id:1
            R58M123ABC             unauthorized usb:1-1 transport_id:2

            """;
        var devices = AndroidEmulators.ParseDevices(output);

        Assert.Equal(2, devices.Count);
        Assert.True(devices[0].IsEmulator);
        Assert.True(devices[0].IsOnline);
        Assert.Equal("sdk_gphone64_x86_64", devices[0].Model);
        Assert.False(devices[1].IsEmulator);
        Assert.False(devices[1].IsOnline);
    }

    [Fact]
    public void ParseAvdName_SkipsOk()
    {
        Assert.Equal("Pixel_8_API_35", AndroidEmulators.ParseAvdName("Pixel_8_API_35\r\nOK\r\n"));
    }

    [Fact]
    public async Task MissingSdk_IsReportedWithGuidance()
    {
        using var dir = new TempDirectory();
        var configured = Path.Combine(dir.Path, "absent");
        // Le chemin configuré n'existe pas : la recherche continue sur les emplacements suivants.
        Assert.Equal(configured, AndroidEmulators.CandidateSdkPaths(configured).First());

        var emptySdk = Path.Combine(dir.Path, "sdk");
        Directory.CreateDirectory(emptySdk);
        var status = await AndroidEmulators.GetStatusAsync(emptySdk);
        Assert.Equal(emptySdk, status.SdkPath);
        Assert.Null(status.EmulatorPath);
        Assert.Contains(status.Problems, p => p.Contains("Android Emulator"));
        Assert.Contains(status.Problems, p => p.Contains("Platform-Tools"));
    }
}
