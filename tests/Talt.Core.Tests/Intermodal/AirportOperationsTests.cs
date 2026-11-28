using Talt.Core.Intermodal;
using Talt.Tests.Support;

namespace Talt.Core.Tests.Intermodal;

public sealed class AirportOperationsTests
{
    [Fact]
    public void EachRunwayAlternatesIndependentQueuesAndHonorsArrivalOrder()
    {
        var airport = new AirportOperations(2, 4);
        airport.Request(9, 4, true);
        airport.Request(2, 4, true);
        airport.Request(8, 2, false);
        airport.Request(3, 2, false);
        Assert.True(airport.TryGrant(0, out var first));
        Assert.True(airport.TryGrant(1, out var second));
        Assert.Equal(new RunwayGrant(2, true, 0), first);
        Assert.Equal(new RunwayGrant(3, false, -1), second);
        Assert.False(airport.TryGrant(0, out _));
        airport.ReleaseRunway(0, 2);
        airport.ReleaseRunway(1, 3);
        Assert.True(airport.TryGrant(0, out var third));
        Assert.True(airport.TryGrant(1, out var fourth));
        Assert.Equal(8, third.Vehicle);
        Assert.Equal(9, fourth.Vehicle);
        Assert.NotEqual(first.Gate, fourth.Gate);
    }

    [Fact]
    public void FullGateLetsDepartureThroughAndRepeatedOperationsAllocateNothing()
    {
        var airport = new AirportOperations(1, 1);
        Assert.Equal(0, airport.TryOccupyGate(1));
        airport.Request(2, 1, true);
        airport.Request(1, 2, false);
        Assert.True(airport.TryGrant(0, out var grant));
        Assert.Equal(1, grant.Vehicle);
        airport.ReleaseRunway(0, 1);
        airport.ReleaseGate(0, 1);
        Assert.True(airport.TryGrant(0, out grant));
        Assert.Equal(2, grant.Vehicle);
        airport.ReleaseRunway(0, 2);
        airport.ReleaseGate(0, 2);
        AllocationAssert.NoSteadyStateAllocations(() =>
        {
            airport.Request(2, 3, true);
            airport.TryGrant(0, out var arrival);
            airport.ReleaseRunway(0, 2);
            airport.ReleaseGate(arrival.Gate, 2);
        }, 100, "airport arrival, landing and gate release");
    }
}
