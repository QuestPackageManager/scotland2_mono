using System.Collections.Generic;

namespace Scotland2.Mono.Tests.Support;

internal sealed class TestLog : IScotlandLog
{
    public List<string> Warnings { get; } = [];
    public List<string> Errors { get; } = [];

    public void Info(string message) => NUnit.Framework.TestContext.Out.WriteLine(message);
    public void Debug(string message) => Info(message);

    public void Warn(string message)
    {
        Warnings.Add(message);
        Info("WARN " + message);
    }

    public void Error(string message)
    {
        Errors.Add(message);
        Info("ERROR " + message);
    }
}
