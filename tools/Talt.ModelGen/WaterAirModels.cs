namespace Talt.ModelGen;

/// <summary>Original transport silhouettes, in game axes with the bow or nose facing +Z.</summary>
internal static class WaterAirModels
{
    internal static void AddAll(ModelCatalog catalog)
    {
        Ship(catalog, "estuary-ferry", ferry: true);
        Ship(catalog, "basin-freighter", ferry: false);
        Aircraft(catalog, "swift-courier", jet: false);
        Aircraft(catalog, "meridian-airliner", jet: true);
    }

    private static void Ship(ModelCatalog catalog, string id, bool ferry)
    {
        var length = ferry ? 15 : 21;
        var c = new VoxelCanvas(7, 7, length);
        var paint = c.Reserve(0x257B82);
        var deck = c.Color(0xCFB68B);
        var glass = c.Color(0x528AA5);
        var ivory = c.Color(0xEEE6CD);
        for (var z = 0; z < length; z++)
        {
            var inset = Math.Clamp(3 - (length - z), 0, 2);
            c.Box(1 + inset, 0, z, 6 - inset, 2, z + 1, paint);
            c.Box(inset, 2, z, 7 - inset, 3, z + 1, deck);
        }

        var bridge = ferry ? 10 : 5;
        c.Box(1, 3, 2, 6, 4, bridge, ivory);
        c.Box(1, 4, 2, 6, 5, bridge, glass);
        c.Box(1, 5, 2, 6, 6, bridge, ivory);
        if (!ferry)
        {
            for (var z = 7; z < length - 3; z += 4)
            {
                c.Box(1, 3, z, 6, 4, z + 3, c.Color(0x795549));
                c.Box(2, 4, z, 5, 5, z + 3, c.Color(0x4C4D52));
            }
        }
        else
        {
            c.Box(2, 6, 4, 4, 7, 6, paint);
        }

        catalog.Add("intermodal:" + id, id + ".vox", c, [paint]);
    }

    private static void Aircraft(ModelCatalog catalog, string id, bool jet)
    {
        var span = jet ? 17 : 13;
        var length = jet ? 19 : 13;
        var mid = span / 2;
        var c = new VoxelCanvas(span, 6, length);
        var paint = c.Reserve(0xAA552E);
        var skin = c.Color(0xE5E9E4);
        var glass = c.Color(0x536F83);
        c.Box(mid - 1, 1, 1, mid + 2, 4, length - 2, skin);
        c.Box(mid, 1, 0, mid + 1, 3, length, skin);
        c.Box(mid - 1, 3, length - 4, mid + 2, 4, length - 2, glass);
        c.Box(mid, 3, 0, mid + 1, 6, 4, paint);
        c.Box(mid - 4, 2, 1, mid + 5, 3, 3, paint);
        for (var x = 0; x < span; x++)
        {
            var z = length / 2 - (jet ? Math.Abs(x - mid) / 2 : 0);
            c.Box(x, 2, z - 1, x + 1, 3, z + 2, skin);
        }

        for (var side = -1; side <= 1; side += 2)
        {
            var x = mid + 4 * side;
            c.Box(x, 1, length / 2 - 2, x + 1, 2, length / 2 + 2, paint);
            if (!jet)
            {
                c.Box(x - 1, 1, length / 2 + 2, x + 2, 2, length / 2 + 3, glass);
            }
        }
        catalog.Add("intermodal:" + id, id + ".vox", c, [paint]);
    }
}
