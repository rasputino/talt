using Talt.Core.Stations;
using Talt.Core.Vehicles;

namespace Talt.Core.Intermodal;

/// <summary>The current step of a water or air service.</summary>
public enum IntermodalPhase
{
    Parked, Servicing, WaitingForDeparture, TakingOff, Cruising, WaitingForLanding,
    Landing, Taxiing, Sailing, WaitingForLock, NoRoute,
}

/// <summary>Integer motion and order state, kept in fleet slot order. All fields have the same width for the save layout.</summary>
internal struct IntermodalMotion
{
    public int X;
    public int Z;
    public int Altitude;
    public IntermodalPhase Phase;
    public int Station;
    public int Target;
    public int List; // Destination list id (feature 023), −1 none.
    public int StopIndex;
    public int Timer;
    public int Gate;
    public int Runway;
    public int Tile;
    public int RoutePos;
    public int RouteVersion;
    public int OrderVersion;
    public int SegmentProgress;
    public int LegLength;
    public int LegProgress;
    public int ServiceStarted;
    public int CostRemainder;
    public int PurchaseDay;
}

/// <summary>A vehicle's stable identity, cargo and reusable route storage. Coordinates use fixed-point world units.</summary>
public sealed class IntermodalVehicle
{
    private readonly IntermodalSystem _fleet;
    internal IntermodalVehicle(IntermodalSystem fleet, int slot, int id, int owner, int model, int cargo, long purchasePrice)
    {
        _fleet = fleet;
        Slot = slot;
        Id = id;
        Owner = owner;
        Model = model;
        Cargo = cargo;
        PurchasePrice = purchasePrice;
    }

    public int Id { get; }
    public int Owner { get; }
    public int Model { get; }
    public int Cargo { get; }
    public long PurchasePrice { get; }
    public int AgeDays => _fleet.AgeDays(this);
    public long CurrentValue => _fleet.CurrentValue(this);
    public long ProfitThisYear { get; internal set; }
    public long ProfitLastYear { get; internal set; }

    /// <summary>Traffic carried this year (feature 023 FR-016).</summary>
    public VehicleTraffic Traffic { get; internal set; }

    public VehicleTraffic TrafficLastYear { get; internal set; }

    /// <summary>Whether a full previous year of statistics exists.</summary>
    public bool HasLastYear { get; internal set; }

    /// <summary>Tick of its last departure from its first destination, −1 none (spacing round trip).</summary>
    internal long LastLoopStart { get; set; } = -1;
    public CargoHold Hold { get; } = new();
    public int X => Motion.X;
    public int Z => Motion.Z;
    public int Altitude => Motion.Altitude;
    public int StationId => Motion.Station;
    public int TargetStationId => Motion.Target;
    /// <summary>The vehicle's destination list id (shared with identical lists), −1 none.</summary>
    public int ListId => Motion.List;
    public int StopIndex => Motion.StopIndex;
    public int Gate => Motion.Gate;
    public int Runway => Motion.Runway;
    public int RemainingTicks => Motion.Timer;
    public IntermodalPhase Phase => Motion.Phase;
    internal int Slot { get; set; }
    internal int RunningHandle { get; set; }
    internal int GateStation => Phase switch
    {
        IntermodalPhase.Servicing or IntermodalPhase.WaitingForDeparture => StationId,
        IntermodalPhase.Landing or IntermodalPhase.Taxiing => TargetStationId,
        _ => -1,
    };
    internal long RequestTick { get; set; }
    internal List<int> Route { get; } = [];
    internal ref IntermodalMotion Motion => ref _fleet.MotionAt(Slot);
}
