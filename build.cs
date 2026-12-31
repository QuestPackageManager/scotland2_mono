#!/usr/bin/env dotnet
// Builds, tests and packages everything. See Usage below, or run: dotnet run build.cs help

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

const string Usage = """
    Usage: dotnet run build.cs <command>

      native              Build the sl2 library that mods link to, and the mods used by the tests.
      build               native, then all C# projects.
      test [arguments]    build, then run the tests on every runtime this computer has.
                          Arguments go to dotnet test, not to Mono: dotnet run build.cs -- test --filter Name~Sorter
      package [targets]   build, then write installable packages to artifacts/.
      package --prebuilt [targets]
                          The same, with the sl2 libraries that are already in Scotland2_Native/build*/.

    Targets are win-x64, linux-x64 and macos-universal, for the platform the game was built for. A Windows game under Proton is
    win-x64. By default, packages every target this computer can build: its own, and win-x64 if MinGW is installed.

    Nothing is installed into a game.
    """;

var sl2Names = new Dictionary<string, string>
{
    ["win-x64"] = "sl2.dll",
    ["linux-x64"] = "libsl2.so",
    ["macos-universal"] = "libsl2.dylib",
};
string ownTarget = OperatingSystem.IsWindows() ? "win-x64" : OperatingSystem.IsMacOS() ? "macos-universal" : "linux-x64";

string root = Root();
string native = Path.Combine(root, "Scotland2_Native");
string artifacts = Path.Combine(root, "artifacts");

// Needs an installed copy of Beat Saber.
bool hasBeatSaber = File.Exists(Path.Combine(root, "Scotland2.BSIPA", "Scotland2_BSIPA.csproj.user"));

try
{
    switch (args)
    {
        case ["native"]:
            BuildNative();
            break;
        case ["build"]:
            BuildNative();
            BuildManaged();
            break;
        case ["test", .. var arguments]:
            BuildNative();
            Test(arguments);
            break;
        case ["package", "--prebuilt", .. var targets] when targets.All(sl2Names.ContainsKey):
            Package(targets);
            break;
        case ["package", .. var targets] when targets.All(sl2Names.ContainsKey):
            BuildNative(targets);
            Package(targets);
            break;
        case ["help" or "--help" or "-h"]:
            Console.WriteLine(Usage);
            break;
        default:
            Console.Error.WriteLine(Usage);
            return 2;
    }

    return 0;
}
catch (BuildException ex)
{
    Console.Error.WriteLine($"\nFAILED: {ex.Message}");
    return 1;
}

// Without targets, builds all that this computer can.
void BuildNative(params string[] targets)
{
    const string mingw = "x86_64-w64-mingw32-gcc";
    foreach (string target in targets.Where(target => target != ownTarget))
    {
        if (target != "win-x64")
            throw new BuildException($"sl2 for {target} can only be built on that platform");
        Require(mingw, "https://www.mingw-w64.org/downloads");
    }

    // macOS builds are universal, the others are for the processor of this computer.
    if (!OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture != Architecture.X64)
        throw new BuildException($"{ownTarget} can only be built on an x64 computer. Use Docker instead, see README.md");

    Require("qpm2", "https://github.com/QuestPackageManager/QPM.CLI");
    Require("meson", "https://mesonbuild.com/Getting-meson.html");
    Run(native, "qpm2", "restore");

    // Meson prefers MSVC on Windows, which cannot compile modloader.h.
    if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("CC") is null or "")
        Environment.SetEnvironmentVariable("CC", IsInstalled("gcc") ? "gcc" : "clang");

    Meson("build");
    if (OperatingSystem.IsWindows())
        return;

    if (IsInstalled(mingw))
        Meson("build-windows", "--cross-file", "mingw-w64.ini");
    else
        Console.WriteLine("MinGW is not installed, so sl2 for win-x64 is not built.");
}

void Meson(string directory, params string[] setupArguments)
{
    if (!File.Exists(Path.Combine(native, directory, "build.ninja")))
        Run(native, "meson", ["setup", directory, .. setupArguments]);
    Run(native, "meson", "compile", "-C", directory);
}

void BuildManaged()
{
    Dotnet("build", "Tests"); // Includes everything except BSIPA.
    if (hasBeatSaber)
        Dotnet("build", "Scotland2.BSIPA");
    else
        Console.WriteLine("Skipping Scotland2.BSIPA. It needs Beat Saber, see README.md.");
}

void Test(string[] arguments)
{
    Dotnet("test", ["Tests", "-f", "net10.0", .. arguments]);

    // Runs on .NET Framework on Windows, and on Mono elsewhere.
    if (OperatingSystem.IsWindows())
    {
        Dotnet("test", ["Tests", "-f", "net48", .. arguments]);
    }
    else if (OperatingSystem.IsLinux() && IsInstalled("mono"))
    {
        // dotnet test does not support Mono, so the arguments do not apply here.
        Dotnet("build", "Tests", "-f", "net48");
        Run(root, "mono", Path.Combine("Tests", "bin", "Debug", "net48", "Scotland2.Mono.Tests.exe"), "--noresult");
    }
    else
        Console.WriteLine("Skipping the net48 tests. They need Windows, or Linux with Mono.");
}

// Without targets, packages all whose sl2 is built.
void Package(string[] targets)
{
    if (targets.Length == 0)
        targets = sl2Names.Keys.Where(IsNativeBuilt).ToArray();
    if (targets.Length == 0)
        throw new BuildException("sl2 is not built");
    if (targets.FirstOrDefault(target => !IsNativeBuilt(target)) is { } missing)
        throw new BuildException($"sl2 is not built for {missing}");

    Dotnet("tool", "restore");

    List<string> zips = [];
    foreach (string target in targets.Distinct())
    {
        List<string> projects = ["Scotland2.BepInEx.Mono", "Scotland2.BepInEx.IL2CPP"];
        if (target == "win-x64" && hasBeatSaber)
            projects.Add("Scotland2.BSIPA");
        else if (target == "win-x64")
            Console.WriteLine("Skipping Scotland2.BSIPA. It needs Beat Saber, see README.md.");

        foreach (string project in projects)
        {
            // Directory.Build.targets writes the folder.
            Dotnet("build", project, "-c", "Release", $"-p:Platform={target}", "-p:CopyToGame=false");

            string folder = Path.Combine(artifacts, $"{project.Replace("Scotland2.", "scotland2-").ToLowerInvariant()}-{target}");
            string zip = folder + ".zip";
            File.Delete(zip);
            ZipFile.CreateFromDirectory(folder, zip);
            zips.Add(zip);
        }
    }

    Console.WriteLine();
    zips.ForEach(Console.WriteLine);
}

bool IsNativeBuilt(string target) =>
    Directory.GetDirectories(native, "build*").Any(directory => File.Exists(Path.Combine(directory, sl2Names[target])));

void Dotnet(string command, params string[] arguments) => Run(root, "dotnet", [command, .. arguments]);

static void Run(string directory, string program, params string[] arguments)
{
    Console.WriteLine($"\n> {program} {string.Join(' ', arguments)}");
    var start = new ProcessStartInfo(program, arguments) { WorkingDirectory = directory };
    using Process process = Process.Start(start)!;
    process.WaitForExit();
    if (process.ExitCode != 0)
        throw new BuildException($"{program} {string.Join(' ', arguments)} exited with {process.ExitCode}");
}

static void Require(string program, string url)
{
    if (!IsInstalled(program))
        throw new BuildException($"{program} is not installed. See {url}");
}

static bool IsInstalled(string program)
{
    string file = OperatingSystem.IsWindows() ? program + ".exe" : program;
    return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Any(directory => File.Exists(Path.Combine(directory, file)));
}

// The script can be run from any folder.
static string Root([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

internal sealed class BuildException(string message) : Exception(message);
