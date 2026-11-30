using Talt.Client.Ui;
using Talt.Core.Meshing.Models;

namespace Talt.Client.Rendering;

/// <summary>How a vehicle thumbnail looks at its model.</summary>
internal enum ThumbnailAngle : byte
{
    /// <summary>From the side with a sliver of roof, front to the left: the depot's train strips.</summary>
    Side,

    /// <summary>Three-quarter view from the front right and above: the purchase grid tiles.</summary>
    ThreeQuarter,
}

/// <summary>A small RGBA image (sRGB, straight alpha), row major.</summary>
internal sealed record VoxelImage(int Width, int Height, UiColor[] Pixels);

/// <summary>
/// Draws a voxel model into a small picture on the CPU (thumbnail pipeline, see ARCHITECTURE.md): an oblique projection
/// with the model's long axis across the picture, every voxel painted back to front as a front square, a roof strip and
/// a right-hand side, shaded like the world's sun from above, then outlined so it reads on any panel. Paint colours (the
/// role alpha of the library palette) are multiplied by the vehicle colour as the model shader does. Runs once per model
/// and angle; the result is copied into the interface atlas by <see cref="Ui.VehicleThumbnails"/>.
/// </summary>
internal static class VoxelThumbnail
{
    private static readonly UiColor Outline = UiColor.FromBytes(14, 16, 20, 210);

    /// <summary>Renders <paramref name="model"/>; <paramref name="palette"/> is its 256-colour library row (role alpha), or empty to use the file's colours.</summary>
    public static VoxelImage Render(VoxModel model, ReadOnlySpan<uint> palette, uint paintRgb, ThumbnailAngle angle, int pixelsPerVoxel)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelsPerVoxel, 2);
        var s = pixelsPerVoxel;
        var alongZ = model.SizeZ >= model.SizeX;
        var length = alongZ ? model.SizeZ : model.SizeX;
        var depth = alongZ ? model.SizeX : model.SizeZ;
        var height = model.SizeY;

        // Offset in pixels per voxel of depth: the far side moves right and up.
        var (ox, oy) = angle == ThumbnailAngle.Side ? (0, Math.Max(1, s / 3)) : (Math.Max(1, s / 2), Math.Max(1, s / 2));
        var width = (length * s) + (depth * ox) + 2;
        var pictureHeight = (height * s) + (depth * oy) + 2;
        var pixels = new UiColor[width * pictureHeight];
        var steps = Math.Max(ox, oy);

        for (var w = depth - 1; w >= 0; w--)
        {
            for (var y = 0; y < height; y++)
            {
                for (var u = 0; u < length; u++)
                {
                    // The model's front (+Z, or +X) is drawn on the left; depth 0 is the side nearest the viewer.
                    var along = length - 1 - u;
                    var index = alongZ ? model.Get(w, y, along) : model.Get(along, y, depth - 1 - w);
                    if (index == 0)
                    {
                        continue;
                    }

                    var color = ColorOf(model, palette, paintRgb, index);
                    var top = Shade(color, 1.22f);
                    var side = Shade(color, 0.68f);
                    var front = angle == ThumbnailAngle.Side ? Shade(color, 0.95f) : color;
                    var px = 1 + (u * s) + (w * ox);
                    var py = 1 + ((height - 1 - y) * s) + ((depth - w) * oy);
                    for (var k = steps; k >= 1; k--)
                    {
                        var dx = k * ox / steps;
                        var dy = k * oy / steps;
                        if (ox > 0)
                        {
                            FillRect(pixels, width, px + s - 1 + dx, py - dy, 1, s, side);
                        }

                        FillRect(pixels, width, px + dx, py - dy, s, 1, top);
                    }

                    FillRect(pixels, width, px, py, s, s, front);
                }
            }
        }

        AddOutline(pixels, width, pictureHeight);
        return new VoxelImage(width, pictureHeight, pixels);
    }

    private static UiColor ColorOf(VoxModel model, ReadOnlySpan<uint> palette, uint paintRgb, int index)
    {
        var entry = palette.Length == 256 ? palette[index] : model.Palette[index] | 0xff000000u;
        var color = new UiColor(entry | 0xff000000u);
        if ((byte)(entry >> 24) == ModelLibrary.PaintAlpha)
        {
            color = UiColor.FromBytes((byte)(color.R * ((paintRgb >> 16) & 0xFF) / 255), (byte)(color.G * ((paintRgb >> 8) & 0xFF) / 255),
                (byte)(color.B * (paintRgb & 0xFF) / 255), 255);
        }

        return color;
    }

    private static UiColor Shade(UiColor color, float factor) => UiColor.FromBytes(
        (byte)Math.Min(255f, color.R * factor), (byte)Math.Min(255f, color.G * factor), (byte)Math.Min(255f, color.B * factor), 255);

    private static void FillRect(UiColor[] pixels, int stride, int x, int y, int width, int height, UiColor color)
    {
        for (var row = y; row < y + height; row++)
        {
            for (var column = x; column < x + width; column++)
            {
                pixels[(row * stride) + column] = color;
            }
        }
    }

    /// <summary>Darkens the empty pixels touching the picture so it stands out on dark and light panels.</summary>
    private static void AddOutline(UiColor[] pixels, int width, int height)
    {
        var solid = new bool[pixels.Length];
        for (var i = 0; i < pixels.Length; i++)
        {
            solid[i] = pixels[i].A == 255;
        }

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width) + x;
                if (!solid[i] && ((x > 0 && solid[i - 1]) || (x + 1 < width && solid[i + 1]) || (y > 0 && solid[i - width]) || (y + 1 < height && solid[i + width])))
                {
                    pixels[i] = Outline;
                }
            }
        }
    }
}
