using System.Numerics;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Silk.NET.Input;

namespace Talt.Client.Tests.Ui;

/// <summary>
/// The scroll bar of the scroll area (playtest 2026-11-29: the wheel worked but dragging the thumb did
/// nothing). The thumb and track maths is GPU-free, and the drag and the track click are driven through
/// the interface context like real input.
/// </summary>
public class ScrollAreaTests
{
    private static readonly RectF Area = new(100, 200, 300, 400);

    [Fact]
    public void Thumb_IsEmptyWhenTheContentFits()
    {
        Assert.Equal(0f, ScrollArea.ThumbIn(Area, 250, 0, 1f).Height);
        Assert.True(ScrollArea.ThumbIn(Area, 500, 0, 1f).Height > 0);
        Assert.Equal(0f, ScrollArea.OffsetForThumbTop(Area, 250, 900, 1f));
    }

    [Fact]
    public void Thumb_StartsAtTheTop_AndEndsAtTheBottom()
    {
        var top = ScrollArea.ThumbIn(Area, 1200, 0, 1f);
        var bottom = ScrollArea.ThumbIn(Area, 1200, 800, 1f);

        Assert.Equal(Area.Y, top.Y);
        Assert.Equal(Area.Bottom, bottom.Bottom, precision: 2);
        Assert.True(top.Height < Area.Height);
        Assert.Equal(Area.Right, top.Right); // Against the right edge.
        Assert.Equal(top.Height, bottom.Height); // The size only depends on how much hangs below.
    }

    [Fact]
    public void Thumb_KeepsAMinimumHeight_ForVeryTallContent()
    {
        var thumb = ScrollArea.ThumbIn(Area, 400_000, 0, 1f);

        Assert.Equal(ScrollArea.MinThumbHeight, thumb.Height);
        Assert.Equal(ScrollArea.ThumbWidth, thumb.Width);
    }

    [Fact]
    public void OffsetForThumbTop_IsTheInverseOfWhereTheThumbIsDrawn()
    {
        const float content = 1200;
        var thumb = ScrollArea.ThumbIn(Area, content, 250, 1f);

        var offset = ScrollArea.OffsetForThumbTop(Area, content, thumb.Y, 1f);

        Assert.Equal(250, offset, precision: 2);
        // A thumb top above or below the track clamps to the ends.
        Assert.Equal(0, ScrollArea.OffsetForThumbTop(Area, content, Area.Y - 50, 1f));
        Assert.Equal(content - Area.Height, ScrollArea.OffsetForThumbTop(Area, content, Area.Bottom + 50, 1f));
    }

    [Fact]
    public void DraggingTheThumb_ScrollsTheContent()
    {
        var (ui, area) = Create();
        var thumb = area.ThumbBounds(ui.Scale);
        var grab = thumb.Center;

        ui.MouseDown(MouseButton.Left, grab);
        ui.MouseMove(grab + new Vector2(0, 120));
        ui.Layout();

        Assert.True(area.Offset > 0);
        var moved = area.ThumbBounds(ui.Scale);
        Assert.Equal(thumb.Y + 120, moved.Y, precision: 1);

        ui.MouseUp(MouseButton.Left, grab + new Vector2(0, 120));
        ui.MouseMove(grab + new Vector2(0, 300));
        Assert.Equal(moved.Y, area.ThumbBounds(ui.Scale).Y, precision: 1); // No more drag after the release.
    }

    [Fact]
    public void ClickingTheTrack_JumpsTowardsThatPoint()
    {
        var (ui, area) = Create();

        ui.MouseDown(MouseButton.Left, new Vector2(area.Bounds.Right - 2, area.Bounds.Y + (area.Bounds.Height * 0.9f)));

        Assert.True(area.Offset > 0);
        Assert.Equal(area.MaxOffset, area.Offset, precision: 1); // Below the thumb end: the bottom.
    }

    /// <summary>A scroll area of 400 tall showing 1600 of content, inside a plain screen.</summary>
    private static (UiContext Ui, ScrollArea Area) Create()
    {
        var ui = UiTestKit.CreateContext();
        var root = new Panel { Style = PanelStyle.None };
        var content = new StackPanel(Orientation.Vertical) { Spacing = 4 };
        for (var i = 0; i < 40; i++)
        {
            content.Add(new Talt.Client.Ui.Widgets.Button(Talt.Client.Ui.TextRef.Of("menu.quit")) { Height = 34 });
        }

        var area = root.Add(new ScrollArea(content) { MaxHeight = 400, Width = 300, HorizontalAlignment = Alignment.Start, VerticalAlignment = Alignment.Start });
        ui.Screen = root;
        ui.Layout();
        Assert.True(area.IsScrollable);
        return (ui, area);
    }
}
