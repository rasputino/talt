using System.Globalization;
using Talt.Client.Localization;
using Talt.Core.Rails;
using Talt.Core.Towns;
using Talt.Core.Vehicles;

namespace Talt.Client.Screens;

/// <summary>
/// Display names of road and rail depots: "Millbrook Rail Depot", after the nearest town. They are derived from the
/// depot's tile and never stored, so they are not simulation state. When a company has several depots of the same
/// kind near one town, each name also carries the depot's stable id, which no demolition changes.
/// </summary>
internal static class DepotNames
{
    /// <summary>A road depot's name, or the generic title when it is gone.</summary>
    public static string Road(Strings s, DepotRegistry depots, TownRegistry? towns, int mapWidth, int depotId)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(depots);
        var slot = depots.SlotOf(depotId);
        if (slot < 0)
        {
            return s.Get("depot.title");
        }

        var town = NearestTown(towns, mapWidth, depots.TileAt(slot));
        var shared = false;
        for (var other = 0; other < depots.Count && !shared; other++)
        {
            shared = other != slot && depots.OwnerAt(other) == depots.OwnerAt(slot)
                && NearestTown(towns, mapWidth, depots.TileAt(other)) == town;
        }

        return Format(s, rail: false, towns, town, depotId, shared);
    }

    /// <summary>A rail depot's name, or the generic title when it is gone.</summary>
    public static string Rail(Strings s, RailDepotRegistry depots, TownRegistry? towns, int mapWidth, int depotId)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(depots);
        var index = depots.IndexOf(depotId);
        if (index < 0)
        {
            return s.Get("railDepot.title");
        }

        var town = NearestTown(towns, mapWidth, depots.TileAt(index));
        var shared = false;
        for (var other = 0; other < depots.Count && !shared; other++)
        {
            shared = other != index && depots.OwnerAt(other) == depots.OwnerAt(index)
                && NearestTown(towns, mapWidth, depots.TileAt(other)) == town;
        }

        return Format(s, rail: true, towns, town, depotId, shared);
    }

    /// <summary>The town whose centre is nearest to a tile (the first of equals), or −1 on a map without towns.</summary>
    private static int NearestTown(TownRegistry? towns, int mapWidth, int tile)
    {
        var best = -1;
        var bestDistance = long.MaxValue;
        for (var town = 0; town < (towns?.Count ?? 0); town++)
        {
            var (cx, cz) = towns!.CentreOf(town);
            long dx = (tile % mapWidth) - cx;
            long dz = (tile / mapWidth) - cz;
            var distance = (dx * dx) + (dz * dz);
            if (distance < bestDistance)
            {
                best = town;
                bestDistance = distance;
            }
        }

        return best;
    }

    private static string Format(Strings s, bool rail, TownRegistry? towns, int town, int depotId, bool numbered)
    {
        var name = s.Format(rail ? "railDepot.name" : "depot.name",
            ("town", town >= 0 ? towns!.NameOf(town) : s.Get("station.name.noTown")));
        return numbered
            ? s.Format("station.name.numbered", ("name", name), ("number", depotId.ToString(CultureInfo.InvariantCulture)))
            : name;
    }
}
