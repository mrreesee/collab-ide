using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace CollabIDE.Shared;

public class FileNode
{
    public string Name { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public ObservableCollection<FileNode> Children { get; set; } = new();

    // Avalonia TreeView simgesi için yardımcı özellik
    public string Icon => IsDirectory ? "📁" : "📄";
}
