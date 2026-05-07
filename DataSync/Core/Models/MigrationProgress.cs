namespace DataSync.Core.Models;

public enum LogLevel { Info, Success, Warning, Error }

public class MigrationProgress
{
    public string CurrentTable { get; set; } = "";
    public double Percentage { get; set; }
    public double SpeedMBps { get; set; }
    public long ProcessedRows { get; set; }
    public long TotalRows { get; set; }
    public string Message { get; set; } = "";
    public LogLevel Level { get; set; } = LogLevel.Info;
}
