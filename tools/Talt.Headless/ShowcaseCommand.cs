using System.Diagnostics;
using System.Globalization;
using Talt.Core.Construction;
using Talt.Core.Finance;
using Talt.Core.Maps;
using Talt.Core.Scenarios;
using Talt.Core.Simulation;

namespace Talt.Headless;

/// <summary>Options of the <c>showcase</c> command.</summary>
internal sealed record ShowcaseOptions(MapSettings Map, int StartYear, int Days, string SavePath, string Name);

/// <summary>
/// <c>showcase</c>: generates a map and builds a dense, mature-looking transport network on it (buses in every town,
/// intercity roads and coaches, trucks, passenger and freight trains, ferries, freighters, fishing boats and aircraft),
/// all through ordinary player commands, then runs the game for a while and saves it. A testing and demo aid.
/// </summary>
internal static class ShowcaseCommand
{
    public const string Usage = """
          Talt.Headless showcase --save <file.talt> [--name <save name>] [--start-year <int>] [--days <int>]
                                 [--map <N|WxD>] [--seed <long>] [--roughness <0-100>] [--max-height <8-127>]
                                 [--water <0-90>] [--sea-level <2..>]
        """;

    public static bool TryParse(string[] args, out ShowcaseOptions? options, out string? error)
    {
        options = null;
        error = null;
        var builder = new MapSettingsBuilder(new MapSettings(Width: 4096, Depth: 4096, Seed: 2026, WaterAmount: 30));
        var startYear = 1985;
        var days = 240;
        string? save = null;
        string? name = null;
        for (var i = 1; i < args.Length; i++)
        {
            var option = args[i];
            if (i + 1 >= args.Length)
            {
                error = $"Missing value after {option}.";
                return false;
            }

            var value = args[++i];
            switch (option)
            {
                case "--save": save = value; break;
                case "--name": name = value; break;
                case "--start-year" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var year):
                    startYear = year;
                    break;
                case "--days" when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) && d >= 0:
                    days = d;
                    break;
                default:
                    if (!MapSettingsBuilder.IsMapOption(option))
                    {
                        error = $"Unknown or invalid argument '{option} {value}'.";
                        return false;
                    }

                    if (!builder.TryApply(option, value, out error))
                    {
                        return false;
                    }

                    break;
            }
        }

        if (save is null)
        {
            error = "--save is required.";
            return false;
        }

        try
        {
            builder.Current.Validate();
        }
        catch (ArgumentException exception)
        {
            error = exception.Message;
            return false;
        }

        name ??= Path.GetFileNameWithoutExtension(save);
        if (name.Length > Talt.Core.Saves.SaveDetailsInput.MaxNameLength)
        {
            name = name[..Talt.Core.Saves.SaveDetailsInput.MaxNameLength];
        }

        options = new ShowcaseOptions(builder.Current, startYear, days, save, name);
        return true;
    }

    /// <summary>Prints how the fleets are doing: vehicles without a route or stuck, and the cargo delivered so far.</summary>
    private static void Report(GameSimulation simulation)
    {
        var road = simulation.RoadVehicles!;
        int roadNoRoute = 0, roadStuck = 0, roadDepot = 0;
        for (var i = 0; i < road.Count; i++)
        {
            var state = road.StateAt(i);
            roadNoRoute += state.Has(Talt.Core.Vehicles.RoadVehicleBits.NoRoute) ? 1 : 0;
            roadStuck += state.Has(Talt.Core.Vehicles.RoadVehicleBits.Stuck) ? 1 : 0;
            roadDepot += state.Has(Talt.Core.Vehicles.RoadVehicleBits.InDepot) ? 1 : 0;
        }

        Console.WriteLine($"road vehicles: {road.Count} (no route {roadNoRoute}, stuck {roadStuck}, in depot {roadDepot})");
        var trains = simulation.Trains!;
        var byStatus = new Dictionary<Talt.Core.Rails.TrainStatus, int>();
        for (var i = 0; i < trains.Count; i++)
        {
            var status = Talt.Core.Rails.TrainSystem.StatusOf(trains.TrainAt(i));
            byStatus[status] = byStatus.GetValueOrDefault(status) + 1;
        }

        Console.WriteLine($"trains: {trains.Count} ({string.Join(", ", byStatus.OrderBy(p => p.Key).Select(p => $"{p.Key} {p.Value}"))})");
        var air = simulation.Intermodal!;
        var byPhase = new Dictionary<Talt.Core.Intermodal.IntermodalPhase, int>();
        for (var i = 0; i < air.Count; i++)
        {
            byPhase[air.At(i).Phase] = byPhase.GetValueOrDefault(air.At(i).Phase) + 1;
        }

        Console.WriteLine($"ships and aircraft: {air.Count} ({string.Join(", ", byPhase.OrderBy(p => p.Key).Select(p => $"{p.Key} {p.Value}"))})");
        Console.WriteLine($"cargo delivered: {simulation.Stations!.TotalDelivered}, income: {simulation.Finance?.TotalPaid}");
    }

    public static int Run(ShowcaseOptions options)
    {
        var total = Stopwatch.StartNew();
        var map = options.Map;
        Console.WriteLine($"Map: {map.ToText()}, start year {options.StartYear}");
        var settings = new ScenarioSettings(
            Seed: (int)(map.Seed & int.MaxValue),
            StartYear: options.StartYear,
            MapSizeTiles: Math.Min(map.Width, map.Depth),
            VehicleCount: 0,
            Map: map,
            Towns: new Talt.Core.Towns.TownSettings(Size: Talt.Core.Towns.TownSize.Large),
            Finance: new FinanceSettings(Sandbox: true, InfiniteMoney: true));
        var simulation = GameSimulation.Create(settings);
        Console.WriteLine($"Generated in {total.Elapsed.TotalSeconds:F1} s: {simulation.Towns?.Count ?? 0} towns, {simulation.Industries.Count} industries");

        var stopwatch = Stopwatch.StartNew();
        new ShowcaseBuilder(simulation, Console.WriteLine).Build();
        Console.WriteLine($"Built in {stopwatch.Elapsed.TotalSeconds:F1} s");

        stopwatch.Restart();
        var ticks = (long)options.Days * GameClock.TicksPerDay;
        for (long t = 0; t < ticks; t++)
        {
            simulation.Tick();
            if (simulation.CurrentTick % (GameClock.TicksPerDay * 30) == 0)
            {
                Console.WriteLine($"  {simulation.Date} ({stopwatch.Elapsed.TotalSeconds:F0} s)");
            }
        }

        Console.WriteLine($"Simulated {options.Days} days in {stopwatch.Elapsed.TotalSeconds:F1} s; now {simulation.Date}");
        Report(simulation);
        var details = new Talt.Core.Saves.SaveDetailsInput(options.Name, Talt.Core.Saves.SaveKind.Manual, DateTimeOffset.UtcNow,
            typeof(GameSimulation).Assembly.GetName().Version?.ToString() ?? "0", IncludeFingerprint: true);
        var directory = Path.GetDirectoryName(Path.GetFullPath(options.SavePath));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }

        var result = Talt.Core.Saves.SaveGame.Save(simulation, options.SavePath, details);
        if (!result.Succeeded)
        {
            Console.Error.WriteLine($"Cannot save {options.SavePath}: {result.Problem}");
            return 2;
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"saved: {result.Path} ({result.Bytes / 1024.0 / 1024.0:F1} MB); total {total.Elapsed.TotalSeconds:F0} s"));
        return 0;
    }
}
