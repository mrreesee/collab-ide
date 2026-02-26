using Microsoft.AspNetCore.SignalR;
using CollabIDE.Shared;
using System.IO;
using System.Collections.ObjectModel;

namespace CollabIDE.Server.Hubs;

public class EditorHub : Hub
{
    // Odaların dosyalarının tutulacağı ana dizin
    private static string GetRoomPath(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
            throw new HubException("Oda kodu boş olamaz.");

        var path = Path.Combine(Directory.GetCurrentDirectory(), "Workspaces", roomId);
        if (!Directory.Exists(path)) Directory.CreateDirectory(path);
        return path;
    }

    public async Task JoinRoom(string roomId, string username)
    {
        if (string.IsNullOrWhiteSpace(roomId) || string.IsNullOrWhiteSpace(username))
            return;

        await Groups.AddToGroupAsync(Context.ConnectionId, roomId);
        await Clients.Group(roomId).SendAsync("ReceiveUserMessage", $"{username} odaya katıldı.");
        
        // Odaya katılan kullanıcıya güncel dosya listesini gönder
        var files = GetFileStructure(GetRoomPath(roomId), GetRoomPath(roomId));
        await Clients.Caller.SendAsync("ReceiveFileList", files);
    }

    public async Task SendTextUpdate(string roomId, string textChange)
    {
        await Clients.OthersInGroup(roomId).SendAsync("ReceiveTextUpdate", textChange);
    }

    // Dosya Sistemi İşlemleri
    public async Task CreateFile(string roomId, string fileName, bool isDirectory)
    {
        var path = Path.Combine(GetRoomPath(roomId), fileName);
        if (isDirectory) Directory.CreateDirectory(path);
        else await File.WriteAllTextAsync(path, "");

        await BroadcastFileUpdate(roomId);
    }

    public async Task DeleteFile(string roomId, string relativePath)
    {
        var path = Path.Combine(GetRoomPath(roomId), relativePath);
        if (Directory.Exists(path)) Directory.Delete(path, true);
        else if (File.Exists(path)) File.Delete(path);

        await BroadcastFileUpdate(roomId);
    }

    private async Task BroadcastFileUpdate(string roomId)
    {
        var files = GetFileStructure(GetRoomPath(roomId), GetRoomPath(roomId));
        // Gruptaki herkese (yapan dahil) yeni listeyi gönder
        await Clients.Group(roomId).SendAsync("ReceiveFileList", files);
    }

    private List<FileNode> GetFileStructure(string path, string rootPath)
    {
        var nodes = new List<FileNode>();
        var dirInfo = new DirectoryInfo(path);

        foreach (var dir in dirInfo.GetDirectories())
        {
            nodes.Add(new FileNode 
            { 
                Name = dir.Name, 
                FullPath = Path.GetRelativePath(rootPath, dir.FullName),
                IsDirectory = true, 
                Children = new ObservableCollection<FileNode>(GetFileStructure(dir.FullName, rootPath)) 
            });
        }

        foreach (var file in dirInfo.GetFiles())
        {
            nodes.Add(new FileNode 
            { 
                Name = file.Name, 
                FullPath = Path.GetRelativePath(rootPath, file.FullName),
                IsDirectory = false 
            });
        }

        return nodes;
    }
}
