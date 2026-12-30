using System.Text.Json;
using ZaloWebView.Services;

namespace ZaloWebView.Forms;

public sealed class QuickSnippetsForm : Form
{
    public sealed class SnippetItem
    {
        public string Title { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public override string ToString() => $"{Title}  —  {Content.Replace("\r", " ").Replace("\n", " ")}";
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly ListBox _list;
    private readonly TextBox _txtTitle;
    private readonly TextBox _txtContent;
    private readonly List<SnippetItem> _items;
    private readonly string _storagePath;

    public string? SelectedTextToPaste { get; private set; }

    public QuickSnippetsForm(string profileName)
    {
        string safe = string.IsNullOrWhiteSpace(profileName) || string.Equals(profileName, "default", StringComparison.OrdinalIgnoreCase)
            ? "snippets.json"
            : $"snippets.{string.Concat(profileName.Select(c => char.IsLetterOrDigit(c) ? c : '_'))}.json";
        _storagePath = Path.Combine(FeatureLogger.HiddenRootDir, safe);
        _items = LoadItems();

        Text = "ZaloWebView - Tin nhắn mẫu (Ctrl+Q)";
        Size = new Size(520, 420);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.2f);
        KeyPreview = true;

        _list = new ListBox
        {
            Left = 14, Top = 14, Width = 476, Height = 175,
            IntegralHeight = false
        };
        _list.DoubleClick += (_, _) => SelectAndClose();
        _list.SelectedIndexChanged += (_, _) =>
        {
            if (_list.SelectedItem is SnippetItem item)
            {
                _txtTitle.Text = item.Title;
                _txtContent.Text = item.Content;
            }
        };

        var lblTitle = new Label { Text = "Tiêu đề ngắn:", Left = 14, Top = 198, AutoSize = true };
        _txtTitle = new TextBox { Left = 14, Top = 218, Width = 180, PlaceholderText = "Vd: STK, Địa chỉ..." };

        var lblContent = new Label { Text = "Nội dung tin nhắn:", Left = 204, Top = 198, AutoSize = true };
        _txtContent = new TextBox
        {
            Left = 204, Top = 218, Width = 286, Height = 68,
            Multiline = true, ScrollBars = ScrollBars.Vertical,
            PlaceholderText = "Nhập nội dung mẫu..."
        };

        var btnAdd = new Button { Text = "Thêm / Cập nhật", Left = 14, Top = 298, Width = 126, Height = 30 };
        btnAdd.Click += (_, _) => AddOrUpdate();

        var btnDel = new Button { Text = "Xóa mẫu", Left = 148, Top = 298, Width = 86, Height = 30 };
        btnDel.Click += (_, _) => DeleteSelected();

        var btnPaste = new Button { Text = "Dán vào chat (Enter)", Left = 284, Top = 338, Width = 132, Height = 32 };
        btnPaste.Click += (_, _) => SelectAndClose();

        var btnClose = new Button { Text = "Đóng", Left = 422, Top = 338, Width = 68, Height = 32, DialogResult = DialogResult.Cancel };

        Controls.AddRange(new Control[]
        {
            _list, lblTitle, _txtTitle, lblContent, _txtContent,
            btnAdd, btnDel, btnPaste, btnClose
        });

        CancelButton = btnClose;
        RefreshList();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter && ActiveControl == _list)
        {
            e.SuppressKeyPress = true;
            SelectAndClose();
            return;
        }
        base.OnKeyDown(e);
    }

    private void SelectAndClose()
    {
        if (_list.SelectedItem is SnippetItem item && !string.IsNullOrEmpty(item.Content))
        {
            SelectedTextToPaste = item.Content;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    private void AddOrUpdate()
    {
        string title = _txtTitle.Text.Trim();
        string content = _txtContent.Text.Trim();
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(content)) return;

        var existing = _items.FirstOrDefault(x => string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Content = content;
        }
        else
        {
            _items.Add(new SnippetItem { Title = title, Content = content });
        }

        SaveItems();
        RefreshList();
    }

    private void DeleteSelected()
    {
        if (_list.SelectedItem is not SnippetItem item) return;
        _items.Remove(item);
        SaveItems();
        RefreshList();
    }

    private void RefreshList()
    {
        _list.Items.Clear();
        foreach (var item in _items)
        {
            _list.Items.Add(item);
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private List<SnippetItem> LoadItems()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                var loaded = JsonSerializer.Deserialize<List<SnippetItem>>(File.ReadAllText(_storagePath), JsonOpts);
                if (loaded != null) return loaded;
            }
        }
        catch { }

        return new List<SnippetItem>
        {
            new() { Title = "Chào hỏi", Content = "Chào bạn, mình hỗ trợ được gì cho bạn ạ?" },
            new() { Title = "Đang bận", Content = "Mình đang họp, lát nữa mình nhắn lại ngay nhé." }
        };
    }

    private void SaveItems()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_storagePath)!);
            File.WriteAllText(_storagePath, JsonSerializer.Serialize(_items, JsonOpts));
        }
        catch { }
    }
}
