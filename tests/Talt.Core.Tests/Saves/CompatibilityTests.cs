using Talt.Core.Saves;

namespace Talt.Core.Tests.Saves;

public class CompatibilityTests
{
    [Fact]
    public void Older_section_migrates_and_absent_section_uses_defaults()
    {
        var game = SaveTestGames.Rich(ticks: 0);
        var id = SaveSectionId.Of("TEST");
        var value = 0;
        var options = new SaveLoadOptions
        {
            AdditionalSections = [new SaveSection(id, 2, _ => true, (_, _) => { },
                (_, reader, version) => value = version == 1 ? reader.ReadByte() : reader.ReadInt())],
        };
        var bytes = RoundTrip.SaveBytes(game);
        Assert.True(SaveGame.Load(new MemoryStream(bytes), options).Succeeded);
        Assert.Equal(0, value);
        using var snapshot = SaveGame.Capture(game, RoundTrip.Details, [new ExtraSection(id, 1, new byte[] { 42 })]);
        using var stream = new MemoryStream();
        SaveFile.Write(stream, snapshot.Details!.ToJson(), snapshot.Thumbnail, snapshot.Sections);
        stream.Position = 0;
        Assert.Equal(SaveLoadStatus.TooNew, SaveGame.Load(stream).Status);
        stream.Position = 0;
        Assert.True(SaveGame.Load(stream, options).Succeeded);
        Assert.Equal(42, value);

        stream.SetLength(0);
        var newer = snapshot.Sections.Select(section => section.Id == id ? section with { Version = 3 } : section).ToArray();
        SaveFile.Write(stream, snapshot.Details.ToJson(), snapshot.Thumbnail, newer);
        stream.Position = 0;
        Assert.Equal(SaveLoadStatus.TooNew, SaveGame.Load(stream, options).Status);
    }

    [Fact]
    public void Legacy_fixture_migrates_without_catalog_policies()
    {
        var result = SaveGame.Load(Fixture("rich-v1.talt"));
        Assert.Equal(SaveLoadStatus.LoadedWithChangedData, result.Status);
        Assert.Equal(0x57A77DB781A03625UL, result.Details!.Fingerprint);
        // The town section is version 2 since the town street playtest review: the migration adds the street lattice;
        // the state (and so the fingerprint) of an older save therefore changes on load.
        Assert.Equal(0x121796EEFB81A4DEUL, result.Simulation!.ComputeFingerprint());
        Assert.Empty(result.Simulation.Construction!.Player.RailReplacements.Rules);
        for (var i = 0; i < 1000; i++)
        {
            result.Simulation.Tick();
        }

        Assert.Equal(0x6B8AD79757AF78BFUL, result.Simulation.ComputeFingerprint());
    }

    [Fact]
    public void Statistics_fixture_loads_with_empty_news_and_no_invented_ratings()
    {
        var result = SaveGame.Load(Fixture("rich-statistics.talt"));
        Assert.True(result.Succeeded, result.Problem);
        var simulation = result.Simulation!;
        Assert.Equal(0, simulation.News!.Count);
        Assert.Equal(0, simulation.Goals!.RatingCount);
        Assert.Null(simulation.Goals.Scenario);
        Assert.True(simulation.Construction!.Player.HasInfiniteMoney);
        RoundTrip.AssertContinuesIdentically(simulation, RoundTrip.SaveAndLoad(simulation), 1000);
    }

    [Fact]
    public void Modes_fixture_loads_without_water_or_air_and_continues()
    {
        var result = SaveGame.Load(Fixture("rich-modes.talt"));
        // The 020 fixture predates the intermodal model and terminal tables.
        Assert.True(result.Status == SaveLoadStatus.LoadedWithChangedData, result.Problem);
        var simulation = result.Simulation!;
        // The file predates the town street lattice (TOWN version 1), so the migrated state differs from the stored
        // fingerprint: the fingerprint of the migrated state is pinned here instead.
        Assert.Equal(0xE1E438CF74D55F0AUL, simulation.ComputeFingerprint());
        Assert.Empty(simulation.Construction!.Terminals.Facilities);
        Assert.Equal(0, simulation.Intermodal!.Count);
        RoundTrip.AssertContinuesIdentically(simulation, RoundTrip.SaveAndLoad(simulation), 1000);
    }

    [Fact]
    public void Current_fixture_matches_its_original_and_continues()
    {
        var original = SaveTestGames.Rich();
        var path = Fixture("rich-intermodal.talt");
        if (Environment.GetEnvironmentVariable("TALT_GENERATE_SAVE_FIXTURE") is { Length: > 0 } destination)
        {
            Assert.True(SaveGame.Save(original, destination, RoundTrip.Details with { IncludeFingerprint = true }).Succeeded);
            path = destination;
        }

        var result = SaveGame.Load(path);
        Assert.True(result.Status == SaveLoadStatus.Loaded, result.Problem);
        Assert.Equal(result.Details!.Fingerprint, result.Simulation!.ComputeFingerprint());
        Assert.NotEmpty(result.Simulation.Construction!.Player.RoadReplacements.Rules);
        Assert.Equal(4, result.Simulation.Intermodal!.Count);
        var phases = Enumerable.Range(0, 4).Select(i => result.Simulation.Intermodal.At(i).Phase).ToArray();
        Assert.Contains(phases, p => p is Talt.Core.Intermodal.IntermodalPhase.Sailing);
        Assert.Contains(phases, p => p is not (Talt.Core.Intermodal.IntermodalPhase.Parked or Talt.Core.Intermodal.IntermodalPhase.Sailing));
        Assert.Equal(6, result.Simulation.Construction.Terminals.Facilities.Count);
        RoundTrip.AssertContinuesIdentically(original, result.Simulation, 1000);
    }

    [Fact]
    public void First_stop_hold_restores_road_and_rail_release_ticks()
    {
        var game = SaveTestGames.Rich(ticks: 1800);
        var lines = game.RoadVehicles!.Lines;
        var id = lines.IdAt(0);
        var stop = lines.StopAt(id, 0).StationId;
        lines.SetIntervalDays(id, 5);
        Assert.True(lines.TryDispatch(id, stop, game.CurrentTick - 25, rail: true));
        Assert.True(lines.TryDispatch(id, stop, game.CurrentTick, rail: false));
        var restored = RoundTrip.SaveAndLoad(game);
        var copy = restored.RoadVehicles!.Lines;
        Assert.False(copy.TryDispatch(id, stop, game.CurrentTick, rail: true));
        Assert.False(copy.TryDispatch(id, stop, game.CurrentTick, rail: false));
        RoundTrip.AssertContinuesIdentically(game, restored, 400, every: 1);
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Saves", "Fixtures", name);
}
