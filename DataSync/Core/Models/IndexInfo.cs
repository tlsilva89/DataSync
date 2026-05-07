namespace DataSync.Core.Models;

public class IndexInfo
{
    public string Name { get; set; } = "";
    public string[] Columns { get; set; } = [];
    public bool IsUnique { get; set; }
    public bool IsPrimary { get; set; }
}
