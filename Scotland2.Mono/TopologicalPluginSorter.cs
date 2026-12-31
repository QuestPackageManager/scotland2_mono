using System.Collections.Generic;
using System.Linq;
using Scotland2.Mono.Loader;

namespace Scotland2.Mono;

/// <summary>Orders native libraries so that each comes after the libraries it links to.</summary>
public static class TopologicalPluginSorter
{
    /// <summary>
    /// Sorts dependencies first. Libraries that do not depend on each other keep their input order.
    /// </summary>
    /// <param name="binaries">The libraries to sort.</param>
    /// <param name="unordered">
    /// Libraries in a dependency cycle, or depending on one. They have no valid order, and come last in input order.
    /// </param>
    public static IReadOnlyList<NativeBinary> Sort(IEnumerable<NativeBinary> binaries,
        out IReadOnlyList<NativeBinary> unordered)
    {
        var remaining = binaries.ToList();
        var sorted = new List<NativeBinary>(remaining.Count);

        // Quadratic, but always picking the first ready library keeps the order stable, and there are only ever dozens.
        while (remaining.Find(candidate => IsReady(candidate, remaining)) is { } next)
        {
            remaining.Remove(next);
            sorted.Add(next);
        }

        unordered = remaining;
        sorted.AddRange(remaining);
        return sorted;
    }

    private static bool IsReady(NativeBinary candidate, List<NativeBinary> remaining) =>
        !remaining.Any(other => !ReferenceEquals(other, candidate) && candidate.DependsOn(other));
}
