using System;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using DataSync.ViewModels;

namespace DataSync;

public class ViewLocator : IDataTemplate
{
    public Control? Build(object? data)
    {
        if (data is null) return null;
        var name = data.GetType().FullName!.Replace("ViewModel", "View", StringComparison.Ordinal);
        var type = Type.GetType(name);
        return type is not null
            ? (Control)Activator.CreateInstance(type)!
            : new TextBlock { Text = $"View não encontrada: {name}" };
    }

    public bool Match(object? data) => data is ViewModelBase;
}
