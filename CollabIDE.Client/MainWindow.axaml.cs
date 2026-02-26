using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Microsoft.AspNetCore.SignalR.Client;
using CollabIDE.Shared;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Highlighting;

namespace CollabIDE.Client;

public class MyCompletionData : ICompletionData
{
    private readonly string _insertText;

    public MyCompletionData(string text, string insertText, string description = "")
    {
        Text = text;
        _insertText = insertText;
        Description = description;
    }

    public IImage? Image => null;
    public string Text { get; }
    public object Content => Text;
    public object Description { get; }
    public double Priority => 0;

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        // Mevcut kelimeyi (p, div vb.) tamamen sil ve snippet ile değiştir
        textArea.Document.Replace(completionSegment, _insertText);
        
        // İmleci etiketin ortasına al (<p>|</p>)
        if (_insertText.Contains("></"))
        {
            int offset = _insertText.IndexOf(">") + 1;
            textArea.Caret.Offset = completionSegment.Offset + offset;
        }
    }
}

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private HubConnection? _connection;
    private bool _isUpdatingFromServer = false;
    private string? _currentOpenFile;
    private readonly ObservableCollection<string> _notifications = new();
    private CompletionWindow? _completionWindow;

    private readonly Dictionary<string, (string Label, string Snippet)[]> _snippetsByExtension = new()
    {
        { ".html", new[] { 
            ("p", "<p></p>"), ("div", "<div></div>"), ("a", "<a href=\"\"></a>"), 
            ("h1", "<h1></h1>"), ("span", "<span></span>"), ("form", "<form></form>"),
            ("img", "<img src=\"\" alt=\"\" />"), ("br", "<br />"), ("hr", "<hr />")
        }},
        { ".cs", new[] { 
            ("cw", "Console.WriteLine();"), ("prop", "public int MyProperty { get; set; }"), 
            ("if", "if (true) {\n\n}"), ("foreach", "foreach (var item in collection) {\n\n}")
        }}
    };

    private ObservableCollection<FileNode> _fileNodes = new();
    public ObservableCollection<FileNode> FileNodes 
    { 
        get => _fileNodes; 
        set { _fileNodes = value; OnPropertyChanged(nameof(FileNodes)); }
    }

    public new event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        NotificationsListBox.ItemsSource = _notifications;
        
        EditorControl.TextArea.TextEntering += TextArea_TextEntering;
        EditorControl.TextArea.TextEntered += TextArea_TextEntered;
        // Tab tuşunu en erken aşamada yakala
        EditorControl.TextArea.AddHandler(KeyDownEvent, TextArea_KeyDown, RoutingStrategies.Tunnel);
    }

    private void TextArea_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && _completionWindow != null)
        {
            _completionWindow.CompletionList.RequestInsertion(e);
            e.Handled = true;
        }
    }

    private void TextArea_TextEntering(object? sender, TextInputEventArgs e) 
    { 
        if (e.Text?.Length > 0 && _completionWindow != null && !char.IsLetterOrDigit(e.Text[0])) 
            _completionWindow.CompletionList.RequestInsertion(e); 
    }

    private void TextArea_TextEntered(object? sender, TextInputEventArgs e) 
    { 
        if (!_isUpdatingFromServer && (e.Text?.Length > 0 && char.IsLetter(e.Text[0]))) 
            OpenCompletionWindow(); 
    }

    private void OpenCompletionWindow()
    {
        // 1. Yazılan kelimenin başlangıç noktasını (Offset) bul
        int offset = EditorControl.CaretOffset;
        int startOffset = offset;
        while (startOffset > 0)
        {
            char c = EditorControl.Document.GetCharAt(startOffset - 1);
            if (!char.IsLetterOrDigit(c)) break;
            startOffset--;
        }

        // 2. Pencereyi bu offset ile başlat
        _completionWindow = new CompletionWindow(EditorControl.TextArea)
        {
            StartOffset = startOffset, // Burası p<p> hatasını çözen yer
            EndOffset = offset
        };

        var data = _completionWindow.CompletionList.CompletionData;
        string ext = Path.GetExtension(_currentOpenFile ?? ".cs").ToLower();
        
        if (_snippetsByExtension.TryGetValue(ext, out var snippets))
        {
            foreach (var s in snippets)
                data.Add(new MyCompletionData(s.Label, s.Snippet, "Snippet"));
        }

        if (data.Count == 0) { _completionWindow.Close(); return; }

        _completionWindow.Show();
        _completionWindow.Closed += (o, e) => _completionWindow = null;
    }

    // --- Mevcut Fonksiyonlar ---

    private void OpenFile(string path)
    {
        try {
            _currentOpenFile = path;
            _isUpdatingFromServer = true;
            EditorControl.Text = File.ReadAllText(path);
            _isUpdatingFromServer = false;
            if (ActiveFileTextBlock != null) ActiveFileTextBlock.Text = Path.GetFileName(path);
            EditorControl.SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension(Path.GetExtension(path));
        } catch { }
    }

    protected override void OnOpened(EventArgs e) { base.OnOpened(e); InitializeSignalR(); }
    private async void InitializeSignalR() { 
        _connection = new HubConnectionBuilder()
            .WithUrl("http://localhost:5055/editorhub")
            .WithAutomaticReconnect()
            .Build();

        _connection.On<string>("ReceiveTextUpdate", (t) => Dispatcher.UIThread.InvokeAsync(() => { 
            _isUpdatingFromServer = true; 
            EditorControl.Text = t; 
            _isUpdatingFromServer = false; 
        }));

        _connection.On<string>("ReceiveUserMessage", (msg) => Dispatcher.UIThread.InvokeAsync(() => {
            _notifications.Add(msg);
        }));

        _connection.On<List<FileNode>>("ReceiveFileList", (files) => Dispatcher.UIThread.InvokeAsync(() => {
            FileNodes = new ObservableCollection<FileNode>(files);
        }));

        _connection.Reconnecting += (error) => {
            Dispatcher.UIThread.InvokeAsync(() => _notifications.Add("Sunucu bağlantısı kesildi, yeniden bağlanılıyor..."));
            return Task.CompletedTask;
        };

        _connection.Reconnected += (connectionId) => {
            Dispatcher.UIThread.InvokeAsync(() => _notifications.Add("Sunucuya tekrar bağlandı."));
            return Task.CompletedTask;
        };

        _connection.Closed += (error) => {
            Dispatcher.UIThread.InvokeAsync(() => _notifications.Add("Sunucu bağlantısı tamamen kapandı."));
            return Task.CompletedTask;
        };

        try { 
            await _connection.StartAsync(); 
            _notifications.Add("Sunucuya bağlandı.");
        } catch (Exception ex) { 
            _notifications.Add($"Bağlantı hatası: {ex.Message}");
        }
    }

    private async void JoinButton_Click(object? sender, RoutedEventArgs e) {
        if (string.IsNullOrWhiteSpace(RoomIdTextBox.Text) || string.IsNullOrWhiteSpace(UsernameTextBox.Text))
        {
            _notifications.Add("Oda kodu ve kullanıcı adı boş olamaz.");
            return;
        }

        if (_connection?.State == HubConnectionState.Connected)
        {
            try {
                await _connection.InvokeAsync("JoinRoom", RoomIdTextBox.Text, UsernameTextBox.Text);
            } catch (Exception ex) {
                _notifications.Add($"Odaya katılırken hata: {ex.Message}");
            }
        }
        else
        {
            _notifications.Add("Sunucuya bağlı değilsiniz.");
        }
    }

    private async void EditorControl_TextChanged(object? sender, EventArgs e) {
        if (!_isUpdatingFromServer && _connection?.State == HubConnectionState.Connected && !string.IsNullOrEmpty(RoomIdTextBox.Text))
            await _connection.InvokeAsync("SendTextUpdate", RoomIdTextBox.Text, EditorControl.Text);
    }

    private void NewProject_Click(object? sender, RoutedEventArgs e) => _notifications.Add("Yakında!");
    private void NewFile_Click(object? sender, RoutedEventArgs e) { EditorControl.Text = ""; _currentOpenFile = null; if (ActiveFileTextBlock != null) ActiveFileTextBlock.Text = "Adsız Dosya"; }
    private async void OpenFile_Click(object? sender, RoutedEventArgs e) { var f = await GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions()); if (f.Count > 0) OpenFile(f[0].Path.LocalPath); }
    private async void OpenFolder_Click(object? sender, RoutedEventArgs e) { var f = await GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions()); if (f.Count > 0) LoadLocalDirectory(f[0].Path.LocalPath); }
    private void SaveFile_Click(object? sender, RoutedEventArgs e) { if (!string.IsNullOrEmpty(_currentOpenFile)) File.WriteAllText(_currentOpenFile, EditorControl.Text); }
    private void Exit_Click(object? sender, RoutedEventArgs e) => Close();
    private void ToggleSidebar_Click(object? sender, RoutedEventArgs e) => SidebarPanel.IsVisible = !SidebarPanel.IsVisible;
    private void ToggleUserList_Click(object? sender, RoutedEventArgs e) => UserListPanel.IsVisible = !UserListPanel.IsVisible;
    private void ZoomIn_Click(object? sender, RoutedEventArgs e) => EditorControl.FontSize += 2;
    private void ZoomOut_Click(object? sender, RoutedEventArgs e) => EditorControl.FontSize = Math.Max(6, EditorControl.FontSize - 2);
    private void ResetZoom_Click(object? sender, RoutedEventArgs e) => EditorControl.FontSize = 14;
    private void ChangeFont_Click(object? sender, RoutedEventArgs e) { if (sender is MenuItem mi && mi.CommandParameter is string ff) EditorControl.FontFamily = new FontFamily(ff); }
    private void About_Click(object? sender, RoutedEventArgs e) => _notifications.Add("CollabIDE v1.0");
    private void LoadLocalDirectory(string p) { FileNodes = new ObservableCollection<FileNode> { LoadRecursive(p) }; }
    private FileNode LoadRecursive(string p) { var n = new FileNode { Name = Path.GetFileName(p) ?? p, FullPath = p, IsDirectory = true }; try { foreach (var d in Directory.GetDirectories(p)) n.Children.Add(LoadRecursive(d)); foreach (var f in Directory.GetFiles(p)) n.Children.Add(new FileNode { Name = Path.GetFileName(f), FullPath = f, IsDirectory = false }); } catch { } return n; }
    private void FileTreeView_SelectionChanged(object? s, SelectionChangedEventArgs e) { if (FileTreeView.SelectedItem is FileNode n && !n.IsDirectory) OpenFile(n.FullPath); }
}
