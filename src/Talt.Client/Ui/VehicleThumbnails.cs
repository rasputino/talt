using System.Runtime.CompilerServices;
using Talt.Client.Rendering;
using Talt.Core.Meshing.Models;

namespace Talt.Client.Ui;

/// <summary>A vehicle picture in the interface atlas and its size in texels.</summary>
internal readonly record struct VehicleThumbnail(IconImage Image, int Width, int Height);

/// <summary>
/// Vehicle pictures for the depot and catalog windows (thumbnail pipeline, ARCHITECTURE.md): the first time a model is
/// shown at an angle and voxel size, <see cref="VoxelThumbnail"/> draws its voxel model on the CPU and the picture is
/// copied into an area of the interface atlas reserved for it, so drawing it afterwards is one icon quad and allocates
/// nothing. Pictures stay for the run (a few dozen models, each a few kilobytes); when the atlas is full the caller
/// draws a plain box instead.
/// </summary>
internal sealed class VehicleThumbnails
{
    /// <summary>Largest voxel size a picture is drawn at, in texels.</summary>
    public const int MaxPixelsPerVoxel = 10;

    private static readonly ConditionalWeakTable<UiAtlas, VehicleThumbnails> PerAtlas = new();

    private readonly UiAtlas _atlas;
    private readonly Dictionary<(string Key, uint Paint, ThumbnailAngle Angle, int PixelsPerVoxel), VehicleThumbnail?> _pictures = [];

    private VehicleThumbnails(UiAtlas atlas)
    {
        _atlas = atlas;
    }

    /// <summary>The pictures stored in <paramref name="atlas"/>.</summary>
    public static VehicleThumbnails For(UiAtlas atlas)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        return PerAtlas.GetValue(atlas, a => new VehicleThumbnails(a));
    }

    /// <summary>Pictures drawn so far (tests and statistics).</summary>
    public int Count => _pictures.Count;

    /// <summary>
    /// The picture of model <paramref name="key"/> (a <c>models.json</c> key such as <c>train:loco-ironhorse</c>), or
    /// null when the library has no such model or the atlas is full.
    /// </summary>
    public VehicleThumbnail? Get(ModelLibrary library, string key, uint paintRgb, ThumbnailAngle angle, int pixelsPerVoxel)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(key);
        pixelsPerVoxel = Math.Clamp(pixelsPerVoxel, 2, MaxPixelsPerVoxel);
        var id = (key, paintRgb, angle, pixelsPerVoxel);
        if (_pictures.TryGetValue(id, out var picture))
        {
            return picture;
        }

        picture = null;
        if (library.TryGet(key, out var entry) && entry.Preview is { } model)
        {
            var row = entry.Variants[0].Id * 256;
            var image = VoxelThumbnail.Render(model, library.Palettes.AsSpan(row, 256), paintRgb, angle, pixelsPerVoxel);
            picture = Store(image);
        }

        _pictures[id] = picture;
        return picture;
    }

    /// <summary>The model behind <paramref name="key"/>, or null.</summary>
    public static VoxModel? ModelOf(ModelLibrary? library, string key) =>
        library is not null && library.TryGet(key, out var entry) ? entry.Preview : null;

    /// <summary>The largest voxel size at which the picture of <paramref name="model"/> fits a box of that many texels.</summary>
    public static int FitPixelsPerVoxel(VoxModel model, ThumbnailAngle angle, float boxWidth, float boxHeight)
    {
        ArgumentNullException.ThrowIfNull(model);
        var length = Math.Max(model.SizeX, model.SizeZ);
        var depth = Math.Min(model.SizeX, model.SizeZ);
        var (dx, dy) = angle == ThumbnailAngle.Side ? (0f, 1f / 3f) : (0.5f, 0.5f);
        var across = (boxWidth - 2) / (length + (depth * dx));
        var up = (boxHeight - 2) / (model.SizeY + (depth * dy));
        return Math.Clamp((int)MathF.Floor(MathF.Min(across, up)), 2, MaxPixelsPerVoxel);
    }

    private VehicleThumbnail? Store(VoxelImage image)
    {
        int x, y;
        try
        {
            (x, y) = _atlas.Allocate(image.Width, image.Height);
        }
        catch (InvalidOperationException)
        {
            return null; // The atlas is full: the widget draws its placeholder.
        }

        for (var row = 0; row < image.Height; row++)
        {
            for (var column = 0; column < image.Width; column++)
            {
                _atlas.WritePixel(x + column, y + row, image.Pixels[(row * image.Width) + column]);
            }
        }

        _atlas.MarkChanged();
        float w = _atlas.Width, h = _atlas.Height;
        return new VehicleThumbnail(new IconImage(x / w, y / h, (x + image.Width) / w, (y + image.Height) / h), image.Width, image.Height);
    }
}
