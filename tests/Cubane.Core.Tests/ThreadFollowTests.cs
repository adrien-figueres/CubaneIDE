using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public class ThreadFollowTests
{
    [Fact]
    public void ScrollingUpDuringVirtualizedExtentGrowthStopsFollowing()
    {
        var follow = new ThreadFollow();
        Assert.False(follow.OnScrollChanged(0, 554, 174980, -48498, 0, 125928));
        Assert.True(follow.ShowJump);
        Assert.False(follow.OnAppended(1, false));
    }

    [Fact]
    public void AtBottom_FollowsNewMessages()
    {
        var follow = new ThreadFollow();
        follow.OnScrolled(900, 100, 1010);
        Assert.True(follow.Following);
        Assert.True(follow.OnAppended(1, force: false));
        Assert.False(follow.ShowJump);
    }

    [Fact]
    public void ScrolledUp_KeepsPosition_AndCountsNewMessages()
    {
        var follow = new ThreadFollow();
        follow.OnScrolled(200, 100, 1000);
        Assert.True(follow.ShowJump);
        Assert.Equal("Messages récents", follow.JumpText);
        Assert.False(follow.OnAppended(1, force: false));
        Assert.Equal("1 nouveau message", follow.JumpText);
        Assert.False(follow.OnAppended(2, force: false));
        Assert.Equal("3 nouveaux messages", follow.JumpText);

        follow.JumpToLatest();
        Assert.True(follow.Following);
        Assert.Equal(0, follow.NewMessages);
    }

    [Fact]
    public void ForcedAppend_AndReturningToBottom_ResumeFollowing()
    {
        var follow = new ThreadFollow();
        follow.OnScrolled(0, 100, 1000);
        Assert.True(follow.OnAppended(1, force: true));
        Assert.False(follow.ShowJump);

        follow.OnScrolled(0, 100, 1000);
        follow.OnAppended(4, force: false);
        follow.OnScrolled(880, 100, 1000);
        Assert.True(follow.Following);
        Assert.Equal(0, follow.NewMessages);
    }

    [Fact]
    public void LayoutAdjustment_KeepsFollowing_UserScroll_StopsIt()
    {
        var follow = new ThreadFollow();
        // Contenu ajouté et saisie agrandie : la position bouge un peu, on reste en bas.
        Assert.True(follow.OnScrollChanged(941, 775, 1843, offsetDelta: 10, viewportDelta: -10, extentDelta: 127));
        Assert.True(follow.Following);
        // L'utilisateur remonte en haut alors que la mise en page change dans le même passage.
        Assert.False(follow.OnScrollChanged(0, 785, 1900, offsetDelta: -1068, viewportDelta: 10, extentDelta: 57));
        Assert.False(follow.Following);
        // Nouveau contenu pendant la lecture : la position est conservée.
        Assert.False(follow.OnScrollChanged(0, 785, 2300, offsetDelta: 0, viewportDelta: 0, extentDelta: 400));
        Assert.False(follow.Following);
        // Retour en bas à la molette : le suivi reprend.
        Assert.False(follow.OnScrollChanged(1515, 785, 2300, offsetDelta: 1515, viewportDelta: 0, extentDelta: 0));
        Assert.True(follow.Following);
    }

    [Fact]
    public void ShortThread_IsAlwaysAtBottom()
    {
        Assert.True(ThreadFollow.IsAtBottom(0, 500, 300));
    }
}
