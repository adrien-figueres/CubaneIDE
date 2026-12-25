using Cubane.Core.Cloud;
using Cubane.Core.Remote;

namespace Cubane.Core.Tests;

public sealed class CloudStoreTests : IDisposable
{
    private const string Password = "un mot de passe long";
    private readonly string _root = Directory.CreateTempSubdirectory("cubane-cloud-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void First_admin_is_created_once_and_survives_a_restart()
    {
        var store = new CloudStore(_root);
        Assert.True(store.NeedsFirstAdmin);
        store.CreateFirstAdmin(" Admin ", Password);
        Assert.Throws<CloudException>(() => store.CreateFirstAdmin("intrus", Password));

        var reopened = new CloudStore(_root);
        Assert.False(reopened.NeedsFirstAdmin);
        Assert.True(reopened.SignIn("admin", Password)!.IsAdmin);
        Assert.Null(reopened.SignIn("admin", "un mauvais mot de passe"));
        Assert.Null(reopened.SignIn("inconnu", Password));
        Assert.DoesNotContain(Password, File.ReadAllText(Path.Combine(_root, CloudStore.FileName)));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Version\":2,\"Users\":[],\"Devices\":[]}")]
    public void Unreadable_file_never_reopens_the_first_admin_creation(string content)
    {
        File.WriteAllText(Path.Combine(_root, CloudStore.FileName), content);
        Assert.Throws<InvalidDataException>(() => new CloudStore(_root));
    }

    [Fact]
    public void Names_are_unique_and_short_passwords_are_refused()
    {
        var store = new CloudStore(_root);
        store.CreateFirstAdmin("admin", Password);
        Assert.Throws<CloudException>(() => store.CreateUser("ADMIN", Password, false));
        Assert.Throws<CloudException>(() => store.CreateUser("lea", "court", false));
        Assert.Throws<CloudException>(() => store.CreateUser(" ", Password, false));
        Assert.Single(store.Users);
    }

    [Fact]
    public void Last_active_admin_is_kept()
    {
        var store = new CloudStore(_root);
        var admin = store.CreateFirstAdmin("admin", Password);
        var other = store.CreateUser("lea", Password, true);
        store.SetSuspended(other.Id, true);
        Assert.Throws<CloudException>(() => store.SetSuspended(admin.Id, true));
        Assert.Throws<CloudException>(() => store.SetAdmin(admin.Id, false));
        Assert.Throws<CloudException>(() => store.DeleteUser(admin.Id));
        store.SetSuspended(other.Id, false);
        store.DeleteUser(admin.Id);
        Assert.Equal(other.Id, Assert.Single(store.Users).Id);
    }

    [Fact]
    public void Device_token_stops_working_when_suspended_or_revoked()
    {
        var store = new CloudStore(_root);
        store.CreateFirstAdmin("admin", Password);
        var user = store.CreateUser("lea", Password, false);
        var (device, token) = store.AddDevice(user.Id, "Portable");

        Assert.Equal(device.Id, new CloudStore(_root).FindByToken(token)!.Id);
        Assert.Null(store.FindByToken(device.Id + ".00"));
        Assert.Null(store.FindByToken("n'importe quoi"));
        Assert.DoesNotContain(token.Split('.')[1], File.ReadAllText(Path.Combine(_root, CloudStore.FileName)));

        store.SetSuspended(user.Id, true);
        Assert.Null(store.FindByToken(token));
        Assert.Null(store.SignIn("lea", Password));
        store.SetSuspended(user.Id, false);
        Assert.NotNull(store.FindByToken(token));
        store.RemoveDevice(device.Id);
        Assert.Null(store.FindByToken(token));
    }

    [Fact]
    public void Password_change_renews_the_stamp_and_deletion_removes_devices()
    {
        var store = new CloudStore(_root);
        store.CreateFirstAdmin("admin", Password);
        var user = store.CreateUser("lea", Password, false);
        store.AddDevice(user.Id, "Portable");
        store.SetPassword(user.Id, "un autre mot de passe");
        Assert.NotEqual(user.Stamp, store.FindUser(user.Id)!.Stamp);
        Assert.Null(store.SignIn("lea", Password));
        Assert.NotNull(store.SignIn("lea", "un autre mot de passe"));
        store.DeleteUser(user.Id);
        Assert.Empty(store.Devices);
    }

    [Fact]
    public void Installer_password_is_applied_once()
    {
        var store = new CloudStore(_root);
        var hash = RemotePassword.Hash(Password);
        store.ApplyInstalledAdmin("admin", hash);
        var admin = store.SignIn("admin", Password)!;
        store.SetPassword(admin.Id, "changé dans le backoffice");
        store.ApplyInstalledAdmin("admin", hash);
        Assert.Null(store.SignIn("admin", Password));
        store.ApplyInstalledAdmin("admin", RemotePassword.Hash("retrouvé par installeur"));
        Assert.Equal(admin.Id, store.SignIn("admin", "retrouvé par installeur")!.Id);
        Assert.Single(store.Users);
    }
}
