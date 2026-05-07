namespace DataSync.Core.Models;

public class ForeignKeyInfo
{
    public string Name { get; set; } = "";
    public string[] Columns { get; set; } = [];
    public string ReferencedTable { get; set; } = "";
    public string[] ReferencedColumns { get; set; } = [];
    public string OnDelete { get; set; } = "NO ACTION";
    public string OnUpdate { get; set; } = "NO ACTION";
}
