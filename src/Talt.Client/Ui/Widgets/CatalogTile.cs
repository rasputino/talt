using System.Numerics;
using Silk.NET.Input;
using Talt.Client.Rendering;
using Talt.Client.Ui.Font;

namespace Talt.Client.Ui.Widgets;

/// <summary>
/// A purchase catalog tile: the model's three-quarter picture (<see cref="VehicleImage"/>), its name and a short
/// caption (price), with the full figures in the tooltip. Clicking selects it; a retired model is drawn dimmed.
/// </summary>
internal sealed class CatalogTile : Widget
{
    public const float TileWidth = 112f;
    public const float TileHeight = 100f;
    private const float PictureHeight = 56f;

    private readonly VehicleImage _picture;

    public CatalogTile(ModelLibrary? library, string modelKey, uint paintRgb, TextRef name, TextRef caption, Action onClick)
    {
        Name = name;
        Caption = caption;
        OnClick = onClick;
        _picture = Add(new VehicleImage(library, modelKey, paintRgb, ThumbnailAngle.ThreeQuarter)
        {
            BoxWidth = TileWidth - 8,
            BoxHeight = PictureHeight,
        });
    }

    public TextRef Name { get; }

    public TextRef Caption { get; }

    public Action OnClick { get; }

    public Func<bool>? IsSelected { get; init; }

    /// <summary>Shown dimmed (a retired model kept for its replacement rule).</summary>
    public bool Dimmed { get; init; }

    public override bool IsHitTestVisible => true;

    // The picture is decoration: clicks and the tooltip belong to the tile.
    public override Widget? HitTest(Vector2 point) => Visible && Bounds.Contains(point) ? this : null;

    public override bool OnMouseDown(UiContext ui, MouseButton button, Vector2 position) => button == MouseButton.Left;

    public override void OnMouseUp(UiContext ui, MouseButton button, Vector2 position, bool inside)
    {
        if (button == MouseButton.Left && inside && IsEnabledInTree)
        {
            ui.Activated?.Invoke();
            OnClick();
        }
    }

    protected override Vector2 MeasureCore(UiContext ui, Vector2 available)
    {
        _picture.Measure(ui, available);
        return new Vector2(TileWidth, TileHeight) * ui.Scale;
    }

    protected override void ArrangeCore(UiContext ui, RectF area) =>
        _picture.Arrange(ui, new RectF(area.X + (4 * ui.Scale), area.Y + (4 * ui.Scale), area.Width - (8 * ui.Scale), PictureHeight * ui.Scale));

    protected override void DrawSelf(UiContext ui, UiDrawList list)
    {
        var theme = ui.Theme;
        var hovered = ui.Hovered == this;
        var pressed = ui.IsPressed(this);
        var selected = IsSelected?.Invoke() ?? false;
        var fill = pressed ? theme.ButtonPressed : selected ? theme.ButtonSelected : hovered ? theme.ButtonHover : theme.Button;
        list.AddPanel(Bounds, fill, selected ? theme.Accent : theme.PanelBorder, MathF.Max(1, theme.BorderWidth * ui.Scale) * (selected ? 2 : 1),
            theme.CornerRadius * ui.Scale);
    }

    protected override void DrawChildren(UiContext ui, UiDrawList list)
    {
        base.DrawChildren(ui, list);
        var theme = ui.Theme;
        var pad = 6 * ui.Scale;
        var y = Bounds.Y + ((PictureHeight + 6) * ui.Scale);
        var body = ui.FontSize(TextSize.Body);
        var small = ui.FontSize(TextSize.Small);
        var name = theme.Text;
        var muted = theme.TextMuted;
        if (Dimmed)
        {
            name = name.WithAlpha(0.55f);
            muted = muted.WithAlpha(0.55f);
        }

        list.AddTextClipped(ui.Font, Name.Resolve(ui), new Vector2(Bounds.X + pad, y), body, name, Bounds.Width - (2 * pad));
        y += TextLayout.LineHeight(ui.Font, body);
        list.AddTextClipped(ui.Font, Caption.Resolve(ui), new Vector2(Bounds.X + pad, y), small, muted, Bounds.Width - (2 * pad));
    }
}
