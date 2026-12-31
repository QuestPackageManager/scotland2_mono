using System;
using Scotland2.Mono.Interop;

namespace Scotland2.Mono.Loader;

/// <summary>What to look for when finding a mod. Which fields count depends on the <see cref="MatchType"/>.</summary>
public readonly struct ModQuery
{
    public ModQuery(string? id, string? version = null, ulong versionLong = 0)
    {
        Id = id ?? string.Empty;
        Version = version ?? string.Empty;
        VersionLong = versionLong;
    }

    public string Id { get; }
    public string Version { get; }
    public ulong VersionLong { get; }

    public bool Matches(NativeMod mod, MatchType matchType) => matchType switch
    {
        MatchType.IdOnly => mod.Id == Id,
        MatchType.IdVersion => mod.Id == Id && mod.VersionText == Version,
        MatchType.IdVersionLong => mod.Id == Id && mod.VersionLong == VersionLong,
        MatchType.ObjectName => string.Equals(mod.Binary.Name, Id, StringComparison.OrdinalIgnoreCase),
        // Like upstream, unknown values are strict.
        _ => mod.Id == Id && mod.VersionText == Version && mod.VersionLong == VersionLong,
    };
}
