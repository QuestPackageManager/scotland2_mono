#if !NET
using System.Reflection;
using NUnitLite;

namespace Scotland2.Mono.Tests;

/// <summary>Runs the tests without <c>dotnet test</c>, which does not support Mono.</summary>
internal static class MonoProgram
{
    private static int Main(string[] args) => new AutoRun(Assembly.GetExecutingAssembly()).Execute(args);
}
#endif
