using System.Text;
using Talt.Core.Simulation;

namespace Talt.Core.Tests.Demand;

/// <summary>
/// A canonical text of the cargo network the router builds from the current vehicles (links as edges between station
/// groups, with time and capacity) and of the routes it solves on it, sorted so collection order does not matter.
/// </summary>
internal static class RouteDump
{
    public static string Of(GameSimulation simulation)
    {
        var router = simulation.Router!;
        var count = router.BuildProblemsNow();
        router.SolveNow();
        var problems = new List<string>(count);
        for (var p = 0; p < count; p++)
        {
            var problem = router.ProblemAt(p);
            var lines = new List<string>();
            for (var n = 0; n < problem.NodeCount; n++)
            {
                for (var e = problem.EdgeStart[n]; e < problem.EdgeStart[n + 1]; e++)
                {
                    lines.Add($"edge {problem.Key[n]} {problem.Key[problem.EdgeTo[e]]} {problem.EdgeTicks[e]} {problem.EdgeCapacity[e]}");
                }
            }

            var table = router.SolvedAt(p);
            for (var i = 0; i < table.Count; i++)
            {
                lines.Add($"route {table.GroupAt(i)} {table.TownAt(i)} {table.Hop1At(i)} {table.Hop2At(i)} {table.Share2At(i)}");
            }

            lines.Sort(StringComparer.Ordinal);
            var text = new StringBuilder();
            text.Append("problem ").Append(problem.Company).Append(' ').Append(problem.Cargo).Append(" nodes ").Append(problem.NodeCount);
            foreach (var line in lines)
            {
                text.Append('\n').Append(line);
            }

            problems.Add(text.ToString());
        }

        problems.Sort(StringComparer.Ordinal);
        return string.Join('\n', problems);
    }
}
