using System.Numerics;
using Talt.Client.Rendering;
using Talt.Core.Intermodal;

namespace Talt.Client;

/// <summary>Presentation coordinates shared by the vehicle model and its picking box.</summary>
internal readonly record struct IntermodalPose(int Id, int Model, Vector3 Position, float Yaw, bool Aircraft);

internal sealed partial class GameSession
{
    private IntermodalPose[] _previousIntermodal = [];
    private IntermodalPose[] _drawnIntermodal = [];
    private int _previousIntermodalCount;
    private int _drawnIntermodalCount;
    private int _terminalVersion = -1;
    private Vector3[] _intermodalExtents = [];

    internal Vector3 IntermodalExtents(IntermodalPose pose) =>
        (uint)pose.Model < (uint)_intermodalExtents.Length && _intermodalExtents[pose.Model] != Vector3.Zero
            ? _intermodalExtents[pose.Model]
            : pose.Aircraft ? new Vector3(1, 0.75f, 1.2f) : new Vector3(0.45f, 0.875f, 1.35f);

    private ModelEntry?[] _intermodalModels = [];

    internal ReadOnlySpan<IntermodalPose> IntermodalPoses => _drawnIntermodal.AsSpan(0, _drawnIntermodalCount);

    private Vector3 VehiclePosition(IntermodalVehicle vehicle)
    {
        var position = new Vector3(vehicle.X / 65536f, vehicle.Altitude / 65536f, vehicle.Z / 65536f);
        var terminals = Construction.Terminals;
        if (!terminals.Rules.Models[vehicle.Model].IsAircraft || vehicle.Phase == IntermodalPhase.Cruising)
        {
            return position;
        }
        var arriving = vehicle.Phase is IntermodalPhase.WaitingForLanding or IntermodalPhase.Landing or IntermodalPhase.Taxiing;
        if (!terminals.TryGetStation(arriving ? vehicle.TargetStationId : vehicle.StationId, out var airport))
        {
            return position;
        }

        var start = new Vector3(airport.Tile % Game.Map.Width, position.Y + 0.12f, airport.Tile / Game.Map.Width);
        var apron = start + new Vector3(airport.Width * (Math.Max(0, vehicle.Gate) + 1f) / (airport.Gates + 1f), 0, airport.Depth - 1.3f);
        var threshold = start + new Vector3(0.4f, 0, airport.Depth * (Math.Max(0, vehicle.Runway) + 1f) / (airport.Runways + 2f));
        var end = threshold + new Vector3(airport.Width - 0.8f, 0, 0);
        switch (vehicle.Phase)
        {
            case IntermodalPhase.TakingOff:
                var takeoff = 1f - vehicle.RemainingTicks / (float)terminals.Rules.TakeoffTicks;
                // Leave from the access end, where the straight flight leg starts.
                return Vector3.Lerp(end, threshold, takeoff);
            case IntermodalPhase.WaitingForLanding:
                // Aircraft circle the field until the simulation grants a runway and a gate.
                var angle = (Simulation.CurrentTick % 160 + vehicle.Id * 17L % 160) * (MathF.Tau / 160);
                return start + new Vector3(MathF.Cos(angle) * 1.5f, 0, MathF.Sin(angle) * 1.5f);
            case IntermodalPhase.Landing:
                return Vector3.Lerp(threshold, end, 1f - vehicle.RemainingTicks / (float)terminals.Rules.LandingTicks);
            case IntermodalPhase.Taxiing:
                return Vector3.Lerp(end, apron, 1f - vehicle.RemainingTicks / (float)terminals.Rules.TaxiTicks);
            default:
                return apron;
        }
    }

    private void CaptureIntermodalPoses()
    {
        var fleet = Simulation.Intermodal;
        _previousIntermodalCount = fleet?.Count ?? 0;
        if (_previousIntermodal.Length < _previousIntermodalCount)
        {
            Array.Resize(ref _previousIntermodal, Math.Max(_previousIntermodalCount, _previousIntermodal.Length * 2));
        }

        for (var i = 0; i < _previousIntermodalCount; i++)
        {
            var vehicle = fleet!.At(i);
            var yaw = i < _drawnIntermodalCount && _drawnIntermodal[i].Id == vehicle.Id ? _drawnIntermodal[i].Yaw : 0f;
            _previousIntermodal[i] = new(vehicle.Id, vehicle.Model, VehiclePosition(vehicle), yaw, false);
        }
    }

    private void UpdateIntermodalPoses()
    {
        var fleet = Simulation.Intermodal;
        _drawnIntermodalCount = fleet?.Count ?? 0;
        if (_drawnIntermodal.Length < _drawnIntermodalCount)
        {
            Array.Resize(ref _drawnIntermodal, Math.Max(_drawnIntermodalCount, _drawnIntermodal.Length * 2));
        }

        for (var i = 0; i < _drawnIntermodalCount; i++)
        {
            var vehicle = fleet!.At(i);
            var position = VehiclePosition(vehicle);
            var yaw = 0f;
            if (i < _previousIntermodalCount && _previousIntermodal[i].Id == vehicle.Id)
            {
                var previous = _previousIntermodal[i];
                var delta = position - previous.Position;
                yaw = delta.X == 0f && delta.Z == 0f ? previous.Yaw : MathF.Atan2(delta.X, delta.Z);
                position = Vector3.Lerp(previous.Position, position, Runner.InterpolationFactor);
            }
            _drawnIntermodal[i] = new(vehicle.Id, vehicle.Model, position, yaw, Construction.Terminals.Rules.Models[vehicle.Model].IsAircraft);
        }
    }

    public void AppendIntermodalModels(ModelBatch batch)
    {
        foreach (var pose in IntermodalPoses)
        {
            if ((uint)pose.Model < (uint)_intermodalModels.Length && _intermodalModels[pose.Model] is { } model)
            {
                batch.Add(model.Variant(pose.Id), pose.Position, pose.Yaw,
                    pose.Aircraft ? new Vector3(0.82f, 0.42f, 0.16f) : new Vector3(0.16f, 0.55f, 0.58f), 0f);
            }
        }
    }
}
