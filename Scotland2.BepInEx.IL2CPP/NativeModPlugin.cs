using BepInEx;
using BepInEx.Unity.IL2CPP;
using Scotland2.BepInEx.Common;
using Scotland2.Mono.Loader;

namespace Scotland2.BepInEx.IL2CPP;

/// <summary>
/// The BepInEx plugin of a native mod. Scotland2 generates a subclass for each mod.
/// </summary>
/// <remarks>late_load runs from <see cref="Plugin"/>, once BepInEx has started every plugin.</remarks>
public abstract class NativeModPlugin : BasePlugin
{
    private readonly NativeModBinding _binding;

    protected NativeModPlugin()
    {
        _binding = NativeModBinding.Get(MetadataHelper.GetMetadata(this).GUID);
    }

    public NativeMod Mod => _binding.Mod;

    public override void Load() => _binding.Load();
}
