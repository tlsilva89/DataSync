namespace DataSync.Core.Models;

public class LogEntry
{
    public string Message { get; set; } = "";
    public LogLevel Level { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string FormattedMessage => $"[{Timestamp:HH:mm:ss}] {Message}";
}
