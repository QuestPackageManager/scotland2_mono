# Scotland2 for desktop games

Loads native [scotland2](https://github.com/sc2ad/scotland2) mods in desktop Unity games, through BepInEx 6 or, for Beat Saber,
BSIPA.

| BepInEx on | Mono | IL2CPP |
|---|---|---|
| Windows, Proton | yes | yes |
| Linux | yes | yes |
| macOS, Intel and ARM | yes | not yet, see below |

There is a package for IL2CPP on macOS, but BepInEx 6.0.0-be.794 does not find the game there itself
([BepInEx#1441](https://github.com/BepInEx/BepInEx/issues/1441)). ARM Mono games need be.793 or newer.

## Installing

Take the package for the platform the **game** was built for, like BepInEx itself: `win-x64` for a Windows game under Proton.
32-bit games are not supported.

Copy its contents over the game folder, then put native files here:

```
<game>/Native/Scotland2/
  sl2.dll     the C API that mods link to. libsl2.so on Linux, libsl2.dylib on macOS
  Libs/       libraries that mods share
  Plugins/    mods
```

On BepInEx, every mod also becomes a BepInEx plugin with its own name, version, log and config. Its GUID is
`scotland2.native.<mod id>`, with characters other than letters, digits, `.`, `_` and `-` replaced by `_`.

A C# plugin that depends on a native mod must depend on `scotland2` too. Otherwise BepInEx may check for the mod before it exists:

```csharp
[BepInDependency("scotland2")]
[BepInDependency("scotland2.native.my-mod")]
```

## Writing mods

Export any of `setup`, `load`, `late_load` and `unload`, as described in `scotland2/modloader.h`.

- `load` and `late_load` run on **every** mod. On Quest, `load` only runs on early mods. There is no early mods folder here.
- `setup` runs when a mod is opened, dependencies first. All `load` calls finish before the first `late_load`.
- On IL2CPP, BepInEx starts plugins at the first scene change, so no mod runs earlier than that.
- Compile with clang or MinGW. MSVC cannot compile `modloader.h`.
- On Linux, set the SONAME of a mod to its file name, or mods linking to it may not find it.
- `modloader_add_ld_library_path` only works on Windows. Elsewhere it returns false, because the search path is fixed when the
  game starts.
- A crash in a mod still crashes the game. C# cannot catch it.

## Building

Needs the .NET 10 SDK, [QPM2](https://github.com/QuestPackageManager/QPM.CLI), Meson, Ninja and a C compiler.

```sh
dotnet run build.cs build      # everything
dotnet run build.cs test       # also runs the tests
dotnet run build.cs package    # writes installable folders and zips to artifacts/
```

With Docker, none of those tools are needed:

```sh
docker build --target test .          # runs the tests
docker build --output artifacts .     # writes the BepInEx zips to artifacts/
```

Rider has the same commands as run configurations. `dotnet run build.cs help` lists the rest.

Each package is for one target: `win-x64`, `linux-x64` or `macos-universal` (Intel and ARM). It has only the loader code,
libraries and `sl2` for that target. Name targets to package just those, for example `dotnet run build.cs package linux-x64`.
Each is built on its own platform, except that `win-x64` can also be built on Linux and macOS with MinGW.

In Rider, the solution platform chooses the target, for example `Release | win-x64`. `Any CPU` is the platform of your computer.
In code, `GAME_WINDOWS`, `GAME_LINUX` or `GAME_MACOS` is defined. Tests only run for your own platform.

The tests also run on Mono if it is installed on Linux.

`Scotland2.BSIPA` builds against an installed game. Set `BeatSaberDir` in `Scotland2.BSIPA/Scotland2_BSIPA.csproj.user`. Release
builds for `win-x64` from Rider or `dotnet build` are copied into that game, unless you pass `-p:CopyToGame=false`. `build.cs`
never does that.

| Folder | Contents |
|---|---|
| `Scotland2.Mono` | The loader. Knows nothing about BepInEx, BSIPA or Unity |
| `Scotland2_Native` | `sl2`, which forwards the C API to the loader, and small mods for the tests |
| `Scotland2.BepInEx.Common` | Generates the plugin for each mod |
| `Scotland2.BepInEx.Mono`, `Scotland2.BepInEx.IL2CPP`, `Scotland2.BSIPA` | The plugins to install |

## AI disclosure

I think AI disclosures are important. I (Fern) understand fairly well the concepts behind an Android/Linux modloader (see sc2ad/scotland2). However, I felt it was more convenient and effective to have AI build this rather than research the odd C# methodologies for .NET 10/Mono/.NET Framework's native interop (which I attempted before). Do with that what you will.

Much of this project's code, tests and documentation was written with AI (Claude), directed by the maintainer.

## License

[MIT](LICENSE). Packages also contain [third-party software](THIRD-PARTY-NOTICES.txt).
