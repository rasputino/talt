using System.Numerics;
using Silk.NET.Input;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;

namespace Talt.Client.Tests.Ui;

/// <summary>On-screen messages that lead somewhere (a vehicle notice opens the vehicle) are clickable panels.</summary>
public sealed class ClickablePanelTests
{
    [Fact]
    public void ALeftClickRunsTheActionAndHitTestingFindsThePanelOverItsLabel()
    {
        var ui = UiTestKit.CreateContext();
        var clicks = 0;
        var panel = new ClickablePanel(() => clicks++) { Padding = new Thickness(10, 4) };
        panel.Add(new Label(TextRef.Dynamic(() => 0, _ => "Bus 1 is stuck")));
        panel.Measure(ui, new Vector2(400, 100));
        panel.Arrange(ui, new RectF(0, 0, 400, 40));

        Assert.Same(panel, panel.HitTest(new Vector2(200, 20)));
        Assert.True(panel.OnMouseDown(ui, MouseButton.Left, default));
        panel.OnMouseUp(ui, MouseButton.Left, default, inside: true);
        Assert.Equal(1, clicks);

        panel.OnMouseUp(ui, MouseButton.Left, default, inside: false); // Released outside: no click.
        Assert.False(panel.OnMouseDown(ui, MouseButton.Right, default));
        panel.OnMouseUp(ui, MouseButton.Right, default, inside: true);
        Assert.Equal(1, clicks);
    }
}
