using CommunityToolkit.Mvvm.ComponentModel;

namespace DataSync.Core.Models;

public partial class TableInfo : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected = true;

    public string TableName { get; set; } = "";
    public long RowCount { get; set; }
    public string EstimatedSize { get; set; } = "—";
}
