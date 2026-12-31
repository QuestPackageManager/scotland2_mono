namespace Scotland2.Mono;

public interface IScotlandLog
{
    void Info(string message);
    void Warn(string message);
    void Error(string message);
    void Debug(string message);
}
