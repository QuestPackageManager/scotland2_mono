using BepInEx;
using BepInEx.Unity.Mono;
using Scotland2.BepInEx.Common;
using Scotland2.Mono.Loader;

namespace Scotland2.BepInEx.Mono;

/// <summary>
/// The BepInEx plugin of a native mod. Scotland2 generates a subclass for each mod.
/// </summary>
/// <remarks>
/// Unity runs every Awake here before any Start, because BepInEx adds all the components in the same frame. So every mod's
/// load runs before any mod's late_load.
/// </remarks>
public abstract class NativeModPlugin : BaseUnityPlugin
{
    private readonly NativeModBinding _binding;

    protected NativeModPlugin()
    {
        _binding = NativeModBinding.Get(MetadataHelper.GetMetadata(this).GUID);
    }

    public NativeMod Mod => _binding.Mod;

    protected void Awake() => _binding.Load();
    protected void Start() => _binding.LateLoad();
}
