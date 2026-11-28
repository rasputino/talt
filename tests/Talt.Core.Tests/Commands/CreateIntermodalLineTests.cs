using System.Text.Json;
using Talt.Core.Commands;
using Talt.Core.Vehicles;

namespace Talt.Core.Tests.Commands;

public class CreateIntermodalLineTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(37)]
    public void PendingLineCommandRoundTripsWithOptionalIntermodalIdentity(int vehicle)
    {
        var original = new CreateLineCommand(1, [11, 17], IntermodalVehicleId: vehicle);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            CommandSerializer.Write(writer, original);
        }

        stream.Position = 0;
        using var document = JsonDocument.Parse(stream);
        Assert.Equal(vehicle >= 0, document.RootElement.TryGetProperty("intermodalVehicleId", out _));
        Assert.Equal(original, CommandSerializer.Read(document.RootElement));
    }
}
