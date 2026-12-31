using BepInEx.Logging;
using Scotland2.Mono;

namespace Scotland2.BepInEx.Common;

public sealed class BepInExLog(ManualLogSource log) : IScotlandLog
{
    public void Info(string message) => log.LogInfo(message);
    public void Warn(string message) => log.LogWarning(message);
    public void Error(string message) => log.LogError(message);
    public void Debug(string message) => log.LogDebug(message);
}
