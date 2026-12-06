using System.Numerics;
using Talt.Client.Rendering;
using Talt.Client.Screens;
using Talt.Client.Tests.Ui;
using Talt.Client.Ui;
using Talt.Core.Maps;
using Talt.Core.Terrain;
using Talt.Tests.Support;

namespace Talt.Client.Tests.Screens;

/// <summary>Floating money amounts carry a dark outline so they read on any ground, green income on grass included.</summary>
public sealed class MoneyTextsTests
{
    [Fact]
    public void AnAmountIsDrawnWithADarkOutlineUnderItsColour_WithoutAllocating()
    {
        var map = MapGenerator.Generate(new MapSettings(256, 256, Seed: 7));
        var texts = new MoneyTexts(Heightmap.FromMapData(map));
        texts.Add(128, 128, "+1 250 £", positive: true, now: 0f);

        var ui = UiTestKit.CreateContext();
        var viewport = new Vector2(1000, 700);
        var camera = new OrbitCamera { Target = new(128, 20, 128), Distance = 60 };
        texts.Update(camera.ViewProjection(viewport.X / viewport.Y), viewport, camera.Position, 1000f, 0.1f);
        texts.Measure(ui, viewport);
        texts.Arrange(ui, new(0, 0, viewport.X, viewport.Y));
        var draw = new UiDrawList();
        void Frame()
        {
            draw.Begin(viewport.X, viewport.Y);
            texts.Draw(ui, draw);
            draw.End();
        }

        Frame();
        var colours = draw.Vertices.ToArray().Select(v => new UiColor(v.Color)).ToArray();
        var outline = colours.Count(c => c.R == ui.Theme.MapTextOutline.R && c.G == ui.Theme.MapTextOutline.G && c.B == ui.Theme.MapTextOutline.B);
        var text = colours.Count(c => c.R == ui.Theme.Positive.R && c.G == ui.Theme.Positive.G && c.B == ui.Theme.Positive.B);
        Assert.True(text > 0);
        Assert.Equal(8 * text, outline); // Eight outline copies of every glyph.
        var firstText = Array.FindIndex(colours, c => c.R == ui.Theme.Positive.R && c.G == ui.Theme.Positive.G && c.B == ui.Theme.Positive.B);
        Assert.True(firstText >= outline, "the outline must be drawn before the text");
        AllocationAssert.NoSteadyStateAllocations(Frame, 12, "money texts");
    }
}
