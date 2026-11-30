using System.Numerics;
using Talt.Client.Rendering;
using Talt.Client.Tests.Ui;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Core.Meshing.Models;
using Xunit;

namespace Talt.Client.Tests.Rendering;

/// <summary>The vehicle thumbnail pipeline (playtest review E): CPU voxel pictures cached in the interface atlas.</summary>
public class VehicleThumbnailTests
{
    private static readonly UiColor Red = UiColor.FromBytes(200, 0, 0, 255);

    /// <summary>A 1 × 1 × 3 model along Z: red at the front (+Z), white elsewhere; palette index 2 is paint.</summary>
    private static VoxModel Wagon()
    {
        var model = new VoxModel(1, 1, 3);
        model.Palette[1] = VoxModel.Rgba(255, 255, 255);
        model.Palette[2] = VoxModel.Rgba(255, 255, 255);
        model.Palette[3] = VoxModel.Rgba(200, 0, 0);
        model.Set(0, 0, 0, 1);
        model.Set(0, 0, 1, 2);
        model.Set(0, 0, 2, 3);
        return model;
    }

    [Fact]
    public void SideViewPutsTheFrontOnTheLeftWithAnOutline()
    {
        var image = VoxelThumbnail.Render(Wagon(), [], 0, ThumbnailAngle.Side, 4);

        // Length 3 × 4 px plus the outline; height 4 px, a 1 px roof strip (one voxel deep) and the outline.
        Assert.Equal(14, image.Width);
        Assert.Equal(7, image.Height);
        var frontPixel = image.Pixels[(4 * image.Width) + 2];
        Assert.True(frontPixel.R > 150 && frontPixel.G < 40, $"front voxel should be red, was {frontPixel}");
        Assert.Equal(0, image.Pixels[0].A); // The corner stays empty.
        Assert.InRange(image.Pixels[(4 * image.Width) + 0].A, 1, 254); // Outline left of the front.
    }

    [Fact]
    public void PaintVoxelsTakeTheVehicleColour()
    {
        var palette = new uint[256];
        palette[1] = VoxModel.Rgba(255, 255, 255, ModelLibrary.OpaqueAlpha);
        palette[2] = VoxModel.Rgba(255, 255, 255, ModelLibrary.PaintAlpha);
        palette[3] = VoxModel.Rgba(200, 0, 0, ModelLibrary.OpaqueAlpha);
        var image = VoxelThumbnail.Render(Wagon(), palette, 0x0000FF, ThumbnailAngle.ThreeQuarter, 4);
        var middle = image.Pixels[(image.Height - 3) * image.Width + 1 + 4 + 1]; // Front face of the middle voxel.
        Assert.True(middle.B > 200 && middle.R < 20 && middle.G < 20, $"paint voxel should be blue, was {middle}");
        var back = image.Pixels[(image.Height - 3) * image.Width + 1 + 8 + 1];
        Assert.True(back.R > 200 && back.G > 200, $"opaque voxel keeps its colour, was {back}");
    }

    [Fact]
    public void FitScaleKeepsThePictureInsideItsBox()
    {
        var model = new VoxModel(17, 6, 19);
        var s = VehicleThumbnails.FitPixelsPerVoxel(model, ThumbnailAngle.ThreeQuarter, 104, 56);
        var image = VoxelThumbnail.Render(model, [], 0, ThumbnailAngle.ThreeQuarter, s);
        Assert.InRange(image.Width, 1, 104);
        Assert.InRange(image.Height, 1, 56);
        Assert.Equal(VehicleThumbnails.MaxPixelsPerVoxel, VehicleThumbnails.FitPixelsPerVoxel(new VoxModel(1, 1, 1), ThumbnailAngle.Side, 500, 500));
    }

    [Fact]
    public void PicturesAreDrawnOncePerModelAngleAndSize()
    {
        var library = ModelLibrary.LoadShipped();
        var atlas = new UiAtlas(256, 256);
        var thumbnails = VehicleThumbnails.For(atlas);
        var first = thumbnails.Get(library, "train:loco-ironhorse", 0x335577, ThumbnailAngle.Side, 4);
        var version = atlas.Version;
        var again = thumbnails.Get(library, "train:loco-ironhorse", 0x335577, ThumbnailAngle.Side, 4);
        Assert.NotNull(first);
        Assert.Equal(first, again);
        Assert.Equal(version, atlas.Version);
        Assert.Equal(1, thumbnails.Count);
        Assert.Null(thumbnails.Get(library, "train:no-such-model", 0, ThumbnailAngle.Side, 4));
        Assert.Same(thumbnails, VehicleThumbnails.For(atlas));
    }

    [Fact]
    public void AFullAtlasGivesNoPictureInsteadOfFailing()
    {
        var library = ModelLibrary.LoadShipped();
        var atlas = new UiAtlas(16, 16);
        Assert.Null(VehicleThumbnails.For(atlas).Get(library, "intermodal:meridian-airliner", 0, ThumbnailAngle.ThreeQuarter, 8));

        // The widget then draws a plain box without failing.
        var ui = UiTestKit.CreateContext();
        var image = new VehicleImage(null, "train:loco-ironhorse", 0xFF0000, ThumbnailAngle.Side);
        image.Measure(ui, new Vector2(500, 500));
        image.Arrange(ui, new RectF(0, 0, 500, 500));
        image.Draw(ui, new UiDrawList());
    }

    [Fact]
    public void EveryShippedVehicleModelHasAPicture()
    {
        var library = ModelLibrary.LoadShipped();
        var atlas = new UiAtlas(2048, 2048);
        var thumbnails = VehicleThumbnails.For(atlas);
        var keys = library.Keys.Where(k => k.StartsWith("train:", StringComparison.Ordinal) || k.StartsWith("vehicle:", StringComparison.Ordinal)
            || k.StartsWith("intermodal:", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(keys);
        foreach (var key in keys)
        {
            Assert.NotNull(thumbnails.Get(library, key, 0xAA5500, ThumbnailAngle.Side, 4));
            Assert.NotNull(thumbnails.Get(library, key, 0xAA5500, ThumbnailAngle.ThreeQuarter,
                VehicleThumbnails.FitPixelsPerVoxel(VehicleThumbnails.ModelOf(library, key)!, ThumbnailAngle.ThreeQuarter, 104, 56)));
        }
    }

    [Fact]
    public void WrapPanelStartsANewRowWhenTheNextChildDoesNotFit()
    {
        var ui = UiTestKit.CreateContext();
        var panel = new WrapPanel { Spacing = 4, Width = 100 };
        for (var i = 0; i < 5; i++)
        {
            panel.Add(new Spacer { Width = 30, Height = 20 });
        }

        var size = panel.Measure(ui, new Vector2(1000, 1000));
        panel.Arrange(ui, new RectF(0, 0, size.X, size.Y));

        // Three per row (30 + 4 + 30 + 4 + 30 = 98 ≤ 100), then two.
        Assert.Equal(44, size.Y);
        Assert.Equal(68, panel.GetChild(2).Bounds.X);
        Assert.Equal(0, panel.GetChild(3).Bounds.X);
        Assert.Equal(24, panel.GetChild(3).Bounds.Y);
    }
}
