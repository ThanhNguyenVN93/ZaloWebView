using System.Text.Json;
using ZaloWebView.Services;

namespace ZaloWebView.Forms;

public sealed class QuickNotesForm : Form
{
    public sealed class NoteItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Text { get; set; } = string.Empty;
        public DateTime? RemindAt { get; set; }
        public bool Reminded { get; set; }

        public override string ToString()
        {
            string timeTag = RemindAt.HasValue
                ? (Reminded ? $"[Đã nhắc {RemindAt:HH:mm}] " : $"[Hẹn {RemindAt:dd/MM HH:mm}] ")
                : "";
            return $"{timeTag}{Text.Replace("\r", " ").Replace("\n", " ")}";
        }
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private readonly string _storagePath;
    private readonly ListBox _list;
    private readonly TextBox _txtNote;
    private readonly CheckBox _chkRemind;
    private readonly DateTimePicker _dtRemind;
    private List<NoteItem> _items;

    public QuickNotesForm(string profileName)
    {
        string safe = string.IsNullOrWhiteSpace(profileName) || string.Equals(profileName, "default", StringComparison.OrdinalIgnoreCase)
            ? "notes.json"
            : $"notes.{string.Concat(profileName.Select(c => char.IsLetterOrDigit(c) ? c : '_'))}.json";
        _storagePath = Path.Combine(FeatureLogger.HiddenRootDir, safe);
        _items = LoadNotes(_storagePath);

        Text = "ZaloWebView - Ghi chú & Nhắc việc (Ctrl+N)";
        Size = new Size(520, 410);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Segoe UI", 9.2f);

        _list = new ListBox
        {
            Left = 14, Top = 14, Width = 476, Height = 175,
            IntegralHeight = false
        };

        var lbl = new Label { Text = "Nội dung ghi chú / việc cần làm:", Left = 14, Top = 198, AutoSize = true };
        _txtNote = new TextBox
        {
            Left = 14, Top = 218, Width = 476, Height = 58,
            Multiline = true, ScrollBars = ScrollBars.Vertical,
            PlaceholderText = "Vd: Gửi báo cáo cho sếp, kiểm tra hợp đồng..."
        };

        _chkRemind = new CheckBox { Text = "Hẹn giờ nhắc:", Left = 14, Top = 286, Width = 112 };
        _dtRemind = new DateTimePicker
        {
            Left = 132, Top = 284, Width = 175,
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "dd/MM/yyyy HH:mm",
            Value = DateTime.Now.AddMinutes(15),
            Enabled = false
        };
        _chkRemind.CheckedChanged += (_, _) => _dtRemind.Enabled = _chkRemind.Checked;

        var btnAdd = new Button { Text = "Thêm ghi chú", Left = 318, Top = 282, Width = 104, Height = 28 };
        btnAdd.Click += (_, _) => AddNote();

        var btnDel = new Button { Text = "Xóa", Left = 428, Top = 282, Width = 62, Height = 28 };
        btnDel.Click += (_, _) => DeleteSelected();

        var btnClose = new Button { Text = "Đóng", Left = 416, Top = 330, Width = 74, Height = 30, DialogResult = DialogResult.Cancel };

        Controls.AddRange(new Control[]
        {
            _list, lbl, _txtNote, _chkRemind, _dtRemind, btnAdd, btnDel, btnClose
        });

        CancelButton = btnClose;
        RefreshList();
    }

    private void AddNote()
    {
        string text = _txtNote.Text.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;

        _items.Add(new NoteItem
        {
            Text = text,
            RemindAt = _chkRemind.Checked ? _dtRemind.Value : null,
            Reminded = false
        });
        SaveNotes(_storagePath, _items);
        _txtNote.Clear();
        RefreshList();
    }

    private void DeleteSelected()
    {
        if (_list.SelectedItem is not NoteItem item) return;
        _items.Remove(item);
        SaveNotes(_storagePath, _items);
        RefreshList();
    }

    private void RefreshList()
    {
        _list.Items.Clear();
        foreach (var item in _items)
        {
            _list.Items.Add(item);
        }
    }

    public static List<NoteItem> CheckDueReminders(string profileName)
    {
        string safe = string.IsNullOrWhiteSpace(profileName) || string.Equals(profileName, "default", StringComparison.OrdinalIgnoreCase)
            ? "notes.json"
            : $"notes.{string.Concat(profileName.Select(c => char.IsLetterOrDigit(c) ? c : '_'))}.json";
        string path = Path.Combine(FeatureLogger.HiddenRootDir, safe);
        var notes = LoadNotes(path);
        var due = new List<NoteItem>();
        DateTime now = DateTime.Now;
        bool changed = false;

        foreach (var n in notes)
        {
            if (n.RemindAt.HasValue && !n.Reminded && n.RemindAt.Value <= now)
            {
                n.Reminded = true;
                due.Add(n);
                changed = true;
            }
        }

        if (changed) SaveNotes(path, notes);
        return due;
    }

    private static List<NoteItem> LoadNotes(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<List<NoteItem>>(File.ReadAllText(path), JsonOpts) ?? new List<NoteItem>();
            }
        }
        catch { }
        return new List<NoteItem>();
    }

    private static void SaveNotes(string path, List<NoteItem> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(items, JsonOpts));
        }
        catch { }
    }
}
