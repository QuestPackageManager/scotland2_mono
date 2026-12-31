using IPA.Logging;
using Scotland2.Mono;

namespace Scotland2.BSIPA;

internal sealed class IpaLog(Logger log) : IScotlandLog
{
    public void Info(string message) => log.Info(message);
    public void Warn(string message) => log.Warn(message);
    public void Error(string message) => log.Error(message);
    public void Debug(string message) => log.Debug(message);
}
