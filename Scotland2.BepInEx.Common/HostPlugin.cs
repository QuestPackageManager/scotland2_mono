namespace Scotland2.BepInEx.Common;

/// <summary>Metadata of the plugin that loads native mods. Shared by the Mono and IL2CPP builds.</summary>
public static class HostPlugin
{
    public const string Guid = "scotland2";
    public const string Name = "Scotland2";

    /// <summary>Must equal Version in Directory.Build.props, which attributes cannot read. A test checks this.</summary>
    public const string Version = "0.1.0";
}
