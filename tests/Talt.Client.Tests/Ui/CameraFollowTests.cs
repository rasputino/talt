using System.Numerics;
using Talt.Client.Ui;
using Talt.Client.Ui.Windows;

namespace Talt.Client.Tests.Ui;

/// <summary>The camera follows the object of one window at a time, chosen with the window's title-bar button.</summary>
public sealed class CameraFollowTests
{
    private static UiWindow Window(string key) => new("vehicle", TextRef.Dynamic(() => 0, _ => key)) { Key = key };

    [Fact]
    public void TheFollowButtonShowsOnlyWhenTheWindowHasATarget()
    {
        var window = Window("a");
        Assert.False(window.FollowButton.Visible);
        new CameraFollow().Attach(window, () => Vector3.One);
        Assert.True(window.FollowButton.Visible);
    }

    [Fact]
    public void FollowingOneWindowStopsTheOtherAndPressingAgainStops()
    {
        var follow = new CameraFollow();
        var a = Window("a");
        var b = Window("b");
        follow.Attach(a, () => new Vector3(1, 0, 1));
        follow.Attach(b, () => new Vector3(2, 0, 2));
        Assert.Null(follow.Target());

        a.FollowButton.OnClick!();
        Assert.True(a.Following);
        Assert.Equal(new Vector3(1, 0, 1), follow.Target());

        b.FollowButton.OnClick!();
        Assert.False(a.Following);
        Assert.True(b.Following);
        Assert.Equal(new Vector3(2, 0, 2), follow.Target());

        b.FollowButton.OnClick!();
        Assert.False(b.Following);
        Assert.Null(follow.Active);
    }

    [Fact]
    public void ClosingTheWindowOrLosingTheObjectStops()
    {
        var ui = UiTestKit.CreateContext();
        var follow = new CameraFollow();
        var window = ui.Windows.Open(Window("a"));
        follow.Attach(window, () => Vector3.Zero);
        follow.Toggle(window);
        ui.Windows.Close(window);
        Assert.Null(follow.Active);

        var gone = false;
        var other = Window("b");
        follow.Attach(other, () => gone ? null : Vector3.Zero);
        follow.Toggle(other);
        gone = true; // The vehicle was sold.
        Assert.Null(follow.Target());
        Assert.False(other.Following);
    }
}
