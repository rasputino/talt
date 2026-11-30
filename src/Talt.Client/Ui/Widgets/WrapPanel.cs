using System.Numerics;

namespace Talt.Client.Ui.Widgets;

/// <summary>
/// Lays out its children left to right and starts a new row when the next one would not fit the width (a grid when the
/// children have the same size, as catalog tiles do). Give it a <see cref="Widget.Width"/> inside scroll areas.
/// </summary>
internal sealed class WrapPanel : Panel
{
    public WrapPanel()
    {
        Style = PanelStyle.None;
    }

    /// <summary>Space between children, both ways, in logical pixels.</summary>
    public float Spacing { get; set; } = 4f;

    protected override Vector2 MeasureCore(UiContext ui, Vector2 available)
    {
        var padding = ScaledPadding(ui);
        var width = MathF.Max(0, available.X - padding.Horizontal);
        var spacing = Spacing * ui.Scale;
        float x = 0, y = 0, row = 0, widest = 0;
        for (var i = 0; i < ChildCount; i++)
        {
            var child = GetChild(i);
            var size = child.Measure(ui, new Vector2(width, float.PositiveInfinity));
            if (!child.Visible)
            {
                continue;
            }

            if (x > 0 && x + size.X > width)
            {
                y += row + spacing;
                x = 0;
                row = 0;
            }

            x += size.X + spacing;
            row = MathF.Max(row, size.Y);
            widest = MathF.Max(widest, x - spacing);
        }

        return new Vector2(widest + padding.Horizontal, y + row + padding.Vertical);
    }

    protected override void ArrangeCore(UiContext ui, RectF area)
    {
        area = area.Deflate(ScaledPadding(ui));
        var spacing = Spacing * ui.Scale;
        var y = 0f;
        var start = 0;
        while (start < ChildCount)
        {
            // One row: the children that fit, then arranged with the row's height (so bottom-aligned ones line up).
            float x = 0, row = 0;
            var end = start;
            for (; end < ChildCount; end++)
            {
                var child = GetChild(end);
                if (!child.Visible)
                {
                    continue;
                }

                if (x > 0 && x + child.DesiredSize.X > area.Width)
                {
                    break;
                }

                x += child.DesiredSize.X + spacing;
                row = MathF.Max(row, child.DesiredSize.Y);
            }

            x = 0;
            for (var i = start; i < end; i++)
            {
                var child = GetChild(i);
                if (child.Visible)
                {
                    child.Arrange(ui, new RectF(area.X + x, area.Y + y, child.DesiredSize.X, row));
                    x += child.DesiredSize.X + spacing;
                }
                else
                {
                    child.Arrange(ui, new RectF(area.X + x, area.Y + y, 0, 0));
                }
            }

            y += row + spacing;
            start = Math.Max(end, start + 1);
        }
    }
}
