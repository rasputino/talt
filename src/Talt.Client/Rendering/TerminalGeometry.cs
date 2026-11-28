using System.Numerics;
using Talt.Core.Intermodal;
using Talt.Core.Maps;

namespace Talt.Client.Rendering;

/// <summary>Builds harbour decks, waterway surfaces and terminal buildings when their registry changes.</summary>
internal static class TerminalGeometry
{
    internal static int BoxCount(TerminalRegistry terminals)
    {
        var count = 0;
        for (var i = 0; i < terminals.Facilities.Count; i++)
        {
            count += terminals.Facilities[i].Kind switch
            {
                TerminalKind.Canal => 1,
                TerminalKind.Dock or TerminalKind.Lock => 3,
                TerminalKind.SmallAirport or TerminalKind.LargeAirport => 5 + 4 * terminals.Facilities[i].Runways,
                _ => 0,
            };
        }
        return count;
    }

    internal static int Build(TerminalRegistry terminals, MapData map, IndustryInstance[] boxes, int index)
    {
        for (var i = 0; i < terminals.Facilities.Count; i++)
        {
            var site = terminals.Facilities[i];
            var x = site.Tile % map.Width;
            var z = site.Tile / map.Width;
            var y = map.SurfaceHeightAt(x, z);
            var width = site.Width;
            var depth = site.Depth;
            void Box(float dx, float dy, float dz, float w, float h, float d, int rgb) =>
                boxes[index++] = new IndustryInstance(new Vector4(x + dx, y + dy, z + dz, 0),
                    new Vector4(w, h, d, 0), new Vector4(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1));

            switch (site.Kind)
            {
                case TerminalKind.Canal:
                    Box(0.5f, 0.02f, 0.5f, 1f, 0.08f, 1f, 0x39869A);
                    break;
                case TerminalKind.Lock:
                    var ex = site.AccessTile % map.Width - x;
                    var ez = site.AccessTile / map.Width - z;
                    Box(0.5f, 0.02f, 0.5f, 1f, 0.1f, 1f, 0x39869A);
                    Box(0.5f + ex, 1.02f, 0.5f + ez, 1f, 0.1f, 1f, 0x39869A);
                    Box(0.5f + ex * 0.5f, 0.02f, 0.5f + ez * 0.5f, ex == 0 ? 1f : 0.12f, 1.22f, ez == 0 ? 1f : 0.12f, 0x806C50);
                    break;
                case TerminalKind.Dock:
                    var sx = site.AccessTile % map.Width - x;
                    var sz = site.AccessTile / map.Width - z;
                    Box(0.5f + sx * 0.25f, 0.04f, 0.5f + sz * 0.25f, 0.96f, 0.22f, 0.96f, 0xA98659);
                    Box(0.5f, 0.26f, 0.5f, 0.55f, 0.5f, 0.45f, 0xC3BD9E);
                    Box(0.5f, 0.76f, 0.5f, 0.65f, 0.12f, 0.55f, 0x376D79);
                    break;
                case TerminalKind.SmallAirport:
                case TerminalKind.LargeAirport:
                    Box(width / 2f, 0.01f, depth / 2f, width, 0.05f, depth, 0x738277);
                    var runways = site.Runways;
                    for (var runway = 0; runway < runways; runway++)
                    {
                        var centre = depth * (runway + 1f) / (runways + 2f);
                        Box(width / 2f, 0.06f, centre, width - 0.15f, 0.04f, 0.64f, 0x49535C);
                        for (var mark = 1; mark <= 3; mark++)
                        {
                            Box(width * mark / 4f, 0.1f, centre, 0.38f, 0.025f, 0.06f, 0xE8E2C4);
                        }
                    }
                    Box(width / 2f, 0.06f, depth - 0.5f, width * 0.55f, 0.46f, 0.68f, 0x9AB5B8);
                    Box(width / 2f, 0.52f, depth - 0.5f, width * 0.58f, 0.12f, 0.78f, 0xDFD7BC);
                    Box(0.48f, 0.06f, depth - 0.5f, 0.24f, 0.9f, 0.24f, 0xADAEA4);
                    Box(0.48f, 0.96f, depth - 0.5f, 0.46f, 0.23f, 0.46f, 0x527C8B);
                    break;
            }
        }
        return index;
    }
}
