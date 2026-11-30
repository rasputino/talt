using System.Numerics;

namespace Talt.Client.Ui.Widgets;

/// <summary>A thin horizontal line across its parent (between list entries).</summary>
internal sealed class Separator : Widget
{
    protected override Vector2 MeasureCore(UiContext ui, Vector2 available) => new(0, 5 * ui.Scale);

    protected override void DrawSelf(UiContext ui, UiDrawList list) =>
        list.AddRect(new RectF(Bounds.X, Bounds.Y + MathF.Floor(Bounds.Height / 2f), Bounds.Width, MathF.Max(1, ui.Scale)), ui.Theme.PanelBorder);
}
