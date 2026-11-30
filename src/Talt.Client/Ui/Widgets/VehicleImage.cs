using System.Numerics;
using Silk.NET.Input;
using Talt.Client.Rendering;

namespace Talt.Client.Ui.Widgets;

/// <summary>
/// One vehicle drawn from its voxel model (<see cref="VehicleThumbnails"/>). With <see cref="BoxWidth"/> and
/// <see cref="BoxHeight"/> set the picture is fitted into that box (catalog tiles); otherwise it is drawn at
/// <see cref="VoxelSize"/> logical pixels per voxel, so vehicles side by side keep their true lengths (depot train
/// strips). Without a model it shows a box in the vehicle colour. Clickable when <see cref="OnClick"/> is set.
/// </summary>
internal sealed class VehicleImage : Widget
{
    private VehicleThumbnail? _picture;
    private float _resolvedScale = -1f;

    public VehicleImage(ModelLibrary? library, string modelKey, uint paintRgb, ThumbnailAngle angle)
    {
        Library = library;
        ModelKey = modelKey;
        PaintRgb = paintRgb;
        Angle = angle;
        HorizontalAlignment = Alignment.Start;
        VerticalAlignment = Alignment.End;
    }

    public ModelLibrary? Library { get; }

    public string ModelKey { get; }

    public uint PaintRgb { get; }

    public ThumbnailAngle Angle { get; }

    /// <summary>Logical pixels per voxel when not fitted into a box.</summary>
    public float VoxelSize { get; init; } = 4f;

    /// <summary>Box the picture is fitted into, logical pixels (both or neither).</summary>
    public float? BoxWidth { get; init; }

    public float? BoxHeight { get; init; }

    public Action? OnClick { get; init; }

    /// <summary>Draws a highlight behind the picture (for example the selected wagon).</summary>
    public Func<bool>? IsSelected { get; init; }

    public override bool IsHitTestVisible => OnClick is not null || Tooltip is not null;

    public override bool OnMouseDown(UiContext ui, MouseButton button, Vector2 position) => OnClick is not null && button == MouseButton.Left;

    public override void OnMouseUp(UiContext ui, MouseButton button, Vector2 position, bool inside)
    {
        if (button == MouseButton.Left && inside && OnClick is not null && IsEnabledInTree)
        {
            ui.Activated?.Invoke();
            OnClick();
        }
    }

    protected override Vector2 MeasureCore(UiContext ui, Vector2 available)
    {
        if (BoxWidth is { } boxWidth && BoxHeight is { } boxHeight)
        {
            return new Vector2(boxWidth, boxHeight) * ui.Scale;
        }

        Resolve(ui);
        return _picture is { } picture
            ? new Vector2(picture.Width, picture.Height)
            : new Vector2(8 * VoxelSize, 5 * VoxelSize) * ui.Scale;
    }

    protected override void DrawSelf(UiContext ui, UiDrawList list)
    {
        Resolve(ui);
        var hovered = OnClick is not null && IsEnabledInTree && ui.Hovered == this;
        if (IsSelected?.Invoke() == true)
        {
            list.AddRect(Bounds, ui.Theme.ButtonSelected, 3 * ui.Scale);
        }
        else if (hovered)
        {
            list.AddRect(Bounds, ui.Theme.ButtonHover, 3 * ui.Scale);
        }

        var tint = IsEnabledInTree ? UiColor.White : UiColor.White.WithAlpha(0.45f);
        if (_picture is not { } picture)
        {
            var inset = 3 * ui.Scale;
            list.AddRect(new RectF(Bounds.X + inset, Bounds.Y + inset, Bounds.Width - (2 * inset), Bounds.Height - (2 * inset)),
                MeterColors.FromRgb(PaintRgb), 2 * ui.Scale);
            return;
        }

        // Whole texels, centred: nearest sampling keeps the voxels crisp.
        var x = Bounds.X + MathF.Floor((Bounds.Width - picture.Width) / 2f);
        var y = Bounds.Y + MathF.Floor((Bounds.Height - picture.Height) / 2f);
        list.AddIcon(picture.Image, new RectF(x, y, picture.Width, picture.Height), tint);
    }

    /// <summary>Finds the picture for the current interface scale (once per scale; afterwards a field read).</summary>
    private void Resolve(UiContext ui)
    {
        if (_resolvedScale == ui.Scale || Library is null)
        {
            return;
        }

        _resolvedScale = ui.Scale;
        if (VehicleThumbnails.ModelOf(Library, ModelKey) is not { } model)
        {
            return;
        }

        var pixelsPerVoxel = BoxWidth is { } boxWidth && BoxHeight is { } boxHeight
            ? VehicleThumbnails.FitPixelsPerVoxel(model, Angle, boxWidth * ui.Scale, boxHeight * ui.Scale)
            : Math.Max(2, (int)MathF.Round(VoxelSize * ui.Scale));
        _picture = VehicleThumbnails.For(ui.Atlas).Get(Library, ModelKey, PaintRgb, Angle, pixelsPerVoxel);
    }
}
