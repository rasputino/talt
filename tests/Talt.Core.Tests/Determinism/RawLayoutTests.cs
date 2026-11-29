using System.Runtime.InteropServices;
using Talt.Core.Determinism;
using Talt.Core.Simulation;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Determinism;

/// <summary>The raw-layout guard keeps padded structs out of fingerprints and save files (feature 014).</summary>
public class RawLayoutTests
{
    [Theory]
    [InlineData(typeof(int))]
    [InlineData(typeof(ulong))]
    [InlineData(typeof(VehicleState))]
    [InlineData(typeof(RoadVehicleState))]
    [InlineData(typeof(Talt.Core.Intermodal.IntermodalMotion))] // Saved and hashed as raw bytes (feature 021).
    public void Dense_types_are_accepted(Type type) => Assert.True(RawLayout.IsDense(type), type.FullName);

    [Fact]
    public void A_padded_type_is_rejected()
    {
        Assert.False(RawLayout.IsDense(typeof(Padded)));
        Assert.Throws<InvalidOperationException>(() => RawLayout.EnsureNoPadding<Padded>());
    }

    [Fact]
    public void A_dense_type_passes_the_check() => RawLayout.EnsureNoPadding<VehicleState>();

    [Fact]
    public void Explicit_layouts_are_rejected() => Assert.False(RawLayout.IsDense(typeof(Overlapped)));

    /// <summary>An int and a byte need three padding bytes.</summary>
    private readonly record struct Padded(int Value, byte Flag);

    [StructLayout(LayoutKind.Explicit)]
    private readonly struct Overlapped
    {
        [FieldOffset(0)]
        public readonly long Value;

        [FieldOffset(0)]
        public readonly int Other;
    }
}
