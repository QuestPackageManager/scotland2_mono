# Scotland2 for Unity desktop games

Implements a [Scotland2](https://github.com/sc2ad/scotland2) API and loader for Unity games using BepInEx. This does not reimplement Doorstop or similar methods for loading mods, rather just piggybacks an existing modloader made by smart people (specifically BepInEx 6) :).

It also supports BSIPA.

| BepInEx on | Mono | IL2CPP |
|---|---|---|
| Windows, Proton | yes | yes |
| Linux | yes | yes |
| macOS, Intel and ARM | yes | not yet, see below |

There is a package for IL2CPP on macOS, but BepInEx 6.0.0-be.794 does not find the game there itself
([BepInEx#1441](https://github.com/BepInEx/BepInEx/issues/1441)). ARM Mono games need be.793 or newer.

## Installing

1. Install [BepInEx 6](https://docs.bepinex.dev/master/articles/user_guide/installation/index.html) (be.794 or newer, from the
   [bleeding edge builds](https://builds.bepinex.dev/projects/bepinex_be)) and run the game once.
2. Download the zip for your game from the [releases](https://github.com/QuestPackageManager/scotland2_mono/releases).
   Choose the platform the **game** was built for, as you did for BepInEx:

   | Game | Mono | IL2CPP |
   |---|---|---|
   | Windows, also under Proton | `scotland2-bepinex.mono-win-x64` | `scotland2-bepinex.il2cpp-win-x64` |
   | Linux | `scotland2-bepinex.mono-linux-x64` | `scotland2-bepinex.il2cpp-linux-x64` |
   | macOS | `scotland2-bepinex.mono-macos-universal` | not yet, see above |

3. Extract it into the game folder, the one that contains the `BepInEx` folder.
4. Put mods in `Native/Scotland2/Plugins`, and libraries they need in `Native/Scotland2/Libs`.

The game folder then looks like this:

```
<game>/
  BepInEx/plugins/Scotland2/   this loader
  Native/Scotland2/
    sl2.dll                    the C API that mods link to. libsl2.so on Linux, libsl2.dylib on macOS
    Libs/                      libraries that mods share
    Plugins/                   mods
```

To check that it works, look for the names of your mods in `BepInEx/LogOutput.log`. 32-bit games are not supported.

On BepInEx, every mod also becomes a BepInEx plugin with its own name, version, log and config. Its GUID is
`scotland2.native.<mod id>`, with characters other than letters, digits, `.`, `_` and `-` replaced by `_`.

A C# plugin that depends on a native mod must depend on `scotland2` too. Otherwise BepInEx may check for the mod before it exists:

```csharp
[BepInDependency("scotland2")]
[BepInDependency("scotland2.native.my-mod")]
```

## Writing mods

Export any of `setup`, `load`, `late_load` and `unload`, as described in `scotland2/modloader.h`.

- `setup` runs when a mod is opened, dependencies first. Then `Load` is called when Unity is ready. `Start` is called after `Load`, depending on IL2CPP or Mono the context varies.
- On IL2CPP, BepInEx starts plugins at the first scene change, so no mod runs earlier than that.
- Compile with clang or MinGW. MSVC cannot compile `modloader.h`. (TODO FIX)
- `modloader_add_ld_library_path` only works on Windows. Elsewhere it returns false, because the search path is fixed when the game starts.
- A crash in a mod still crashes the game. C# cannot catch it.

For Rust mods on IL2CPP, use [quest-hook-rs](https://github.com/QuestPackageManager/quest-hook-rs).
[darth-maul-bsq-rust](https://github.com/Fernthedev/darth-maul-bsq-rust) is an example mod for Quest.

[scotland2_rs](https://github.com/QuestPackageManager/scotland2_rs) can only link on Android. To link to `sl2` on
Windows, Linux and macOS, add this to the `Cargo.toml` of your workspace, then run `cargo update scotland2_rs`:

```toml
[patch."https://github.com/QuestPackageManager/scotland2_rs.git"]
scotland2_rs = { git = "https://github.com/QuestPackageManager/scotland2_mono.git" }
```

Keep the `link` feature of `scotland2_rs` on, which is the default. The patch always uses scotland2_rs v0.2.7, whichever
tag you ask for.

Use the `x86_64-pc-windows-gnu` target if you can. With MSVC, only the functions link, not variables such as `modloader_jvm`.

### Hooking C# methods

In Mono games, mods can hook C# methods with the MonoMod that BepInEx or BSIPA already has. Hooks work next to Harmony patches
of the same method. On IL2CPP this is not available, use a library for native hooks there.

- **C and C++**: [`mono_hook.h`](Scotland2_Native/src/mono_hook.h) declares and describes the functions. `sl2` exports them.
- **Rust**: `scotland2_rs::mono_hook::MonoHook`, or the C functions in `scotland2_rs::scotland2_raw`, with the patch above.
  These link to `sl2`, so the mod does not load with a version of it that is too old. Linking on Linux needs a C compiler.
- **Rust with quest-hook-rs**: implement its `MethodBackend` trait with those functions, as
  [its documentation shows](https://github.com/QuestPackageManager/quest-hook-rs/blob/master/docs/mono.md#a-backend-for-scotland2_mono).

Hooks are not removed when a mod is unloaded. Uninstall them in `unload`.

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

`dotnet run build.cs help` lists the rest.

Each package is for one target: `win-x64`, `linux-x64` or `macos-universal` (Intel and ARM). It has only the loader code, libraries and `sl2` for that target. Name targets to package just those, for example `dotnet run build.cs package linux-x64`.
Each is built on its own platform, except that `win-x64` can also be built on Linux and macOS with MinGW.

In code, `GAME_WINDOWS`, `GAME_LINUX` or `GAME_MACOS` is defined. Tests only run for your own platform.

The tests also run on Mono if it is installed on Linux.

`Scotland2.BSIPA` builds against an installed game. Set `BeatSaberDir` in `Scotland2.BSIPA/Scotland2_BSIPA.csproj.user`.

| Folder | Contents |
|---|---|
| `Scotland2.Mono` | The loader. Knows nothing about BepInEx, BSIPA or Unity |
| `Scotland2_Native` | `sl2`, which forwards the C API to the loader, and small mods for the tests |
| `Scotland2.Mono.Hooks` | Hooks C# methods for native mods. Embedded in `Scotland2.Mono` |
| `scotland2_rs` | Patch for the Rust bindings, to link to `sl2` on desktop and hook C# methods |
| `Scotland2.BepInEx.Common` | Generates the plugin for each mod |
| `Scotland2.BepInEx.Mono`, `Scotland2.BepInEx.IL2CPP`, `Scotland2.BSIPA` | The plugins to install |

## AI disclosure

I think AI disclosures are important. I (Fern) understand fairly well the concepts behind an Android/Linux modloader (see sc2ad/scotland2). However, I felt it was more convenient and effective to have AI build this rather than research the odd C# methodologies for .NET 10/Mono/.NET Framework's native interop (which I attempted before). Do with that what you will.

Much of this project's code, tests and documentation was written with AI (Claude), directed by the maintainer.

## License

[MIT](LICENSE). Packages also contain [third-party software](THIRD-PARTY-NOTICES.txt).
