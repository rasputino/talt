using System.Numerics;
using Talt.Client.Rendering;

namespace Talt.Client.Audio;

/// <summary>
/// Everything the audio layer needs to know about one frame (data-model.md AudioScene). Spans point
/// at the session's existing arrays, so building the scene allocates nothing.
/// </summary>
internal readonly ref struct AudioScene
{
    public bool InGame { get; init; }

    public bool Paused { get; init; }

    public Vector3 CameraPosition { get; init; }

    public Vector3 CameraTarget { get; init; }

    public Vector3 CameraForward { get; init; }

    public Vector3 CameraRight { get; init; }

    public float CameraDistance { get; init; }

    public ReadOnlySpan<VehicleInstance> Vehicles { get; init; }

    public Talt.Core.Vehicles.RoadVehicleSystem? RoadVehicles { get; init; }

    public ReadOnlySpan<int> VehicleIds { get; init; }

    /// <summary>One entry per train on track, at its leading part that has an engine sound.</summary>
    public ReadOnlySpan<TrainAudioSource> Trains { get; init; }

    public int SelectedVehicleId { get; init; }

    public int HoveredVehicleId { get; init; }

    public AmbientMap? Ambients { get; init; }

    public float DeltaSeconds { get; init; }
}

/// <summary>
/// Where a train is heard from and which engine loop it plays: the leading part (in travel order)
/// whose rolling-stock <c>soundId</c> is not <see cref="AudioDefinition.NoSound"/>.
/// <c>Speed</c> is the train's simulation speed, or <see cref="VehicleSoundTriggers.UnknownSpeed"/>.
/// </summary>
internal readonly record struct TrainAudioSource(int TrainId, Vector3 Position, string SoundId, int Speed = VehicleSoundTriggers.UnknownSpeed);
