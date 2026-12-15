using System.Text;

namespace ZofflineCompanionPatcher.Core;

public enum LogLevel
{
    Info,
    Detail,
    Command,
    Success,
    Warning,
    Error
}

public sealed class LogEntry
{
    public LogEntry(LogLevel level, string message)
    {
        Time = DateTime.Now;
        Level = level;
        Message = message;
    }

    public DateTime Time { get; }
    public LogLevel Level { get; }
    public string Message { get; }
    public string TimeText => Time.ToString("HH:mm:ss");
}

/// <summary>线程安全的日志总线，UI 层订阅 Written 事件。</summary>
public sealed class Logger
{
    private readonly object _gate = new();
    private readonly StringBuilder _buffer = new();
    private readonly string? _filePath;

    public Logger(string? filePath = null)
    {
        _filePath = filePath;
        if (!string.IsNullOrEmpty(_filePath))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            }
            catch
            {
                // 日志落盘失败不影响主流程
            }
        }
    }

    public event Action<LogEntry>? Written;

    public void Write(LogLevel level, string message)
    {
        var entry = new LogEntry(level, message);
        lock (_gate)
        {
            _buffer.Append('[').Append(entry.TimeText).Append("] ").Append(level).Append(": ").AppendLine(message);
            if (_buffer.Length > 400_000)
            {
                _buffer.Remove(0, _buffer.Length - 200_000);
            }
        }

        Written?.Invoke(entry);

        if (!string.IsNullOrEmpty(_filePath))
        {
            try
            {
                File.AppendAllText(_filePath, $"[{entry.Time:yyyy-MM-dd HH:mm:ss}] {level}: {message}{Environment.NewLine}");
            }
            catch
            {
                // ignore
            }
        }
    }

    public void Info(string message) => Write(LogLevel.Info, message);
    public void Detail(string message) => Write(LogLevel.Detail, message);
    public void Command(string message) => Write(LogLevel.Command, message);
    public void Success(string message) => Write(LogLevel.Success, message);
    public void Warning(string message) => Write(LogLevel.Warning, message);
    public void Error(string message) => Write(LogLevel.Error, message);
    public void Blank() => Write(LogLevel.Info, string.Empty);

    public string Dump()
    {
        lock (_gate)
        {
            return _buffer.ToString();
        }
    }
}
