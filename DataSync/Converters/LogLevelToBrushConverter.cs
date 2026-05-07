using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using DataSync.Core.Models;

namespace DataSync.Converters;

public sealed class LogLevelToBrushConverter : IValueConverter
{
    public static readonly LogLevelToBrushConverter Instance = new();

    private static readonly ISolidColorBrush Info    = new SolidColorBrush(Color.Parse("#94a3b8"));
    private static readonly ISolidColorBrush Success = new SolidColorBrush(Color.Parse("#10b981"));
    private static readonly ISolidColorBrush Warning = new SolidColorBrush(Color.Parse("#f59e0b"));
    private static readonly ISolidColorBrush Error   = new SolidColorBrush(Color.Parse("#ef4444"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is LogLevel level
            ? level switch
            {
                LogLevel.Success => Success,
                LogLevel.Warning => Warning,
                LogLevel.Error   => Error,
                _                => Info
            }
            : Info;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
