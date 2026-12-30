using System.Drawing.Drawing2D;
using ZaloWebView.Services;

namespace ZaloWebView.Forms;

public sealed class CaptureOverlayForm : Form
{
    private enum CaptureStage { Selecting, Editing }
    private enum AnnotationTool { Rect, Arrow, Blur }

    private sealed record AnnotationItem(AnnotationTool Tool, Point Start, Point End);

    private readonly Bitmap _screenBitmap;
    private readonly Rectangle _virtualBounds;
    private readonly List<AnnotationItem> _annotations = new();

    private CaptureStage _stage = CaptureStage.Selecting;
    private AnnotationTool _activeTool = AnnotationTool.Rect;
    private Point _dragStart;
    private Point _dragCurrent;
    private Rectangle _selection;
    private bool _isDragging;

    private readonly Panel _toolbar;
    private readonly Button _btnRect;
    private readonly Button _btnArrow;
    private readonly Button _btnBlur;
    private readonly Button _btnUndo;
    private readonly Button _btnOcr;
    private readonly Button _btnCopyOnly;
    private readonly Button _btnDone;
    private readonly Button _btnCancel;

    public Bitmap? CapturedRegion { get; private set; }
    public string? OcrText { get; private set; }
    public bool IsOcrMode { get; private set; }
    public bool CopyOnly { get; private set; }

    public CaptureOverlayForm()
    {
        _virtualBounds = SystemInformation.VirtualScreen;
        _screenBitmap = new Bitmap(_virtualBounds.Width, _virtualBounds.Height);
        using (var g = Graphics.FromImage(_screenBitmap))
        {
            g.CopyFromScreen(_virtualBounds.Location, Point.Empty, _virtualBounds.Size);
        }

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = _virtualBounds;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        KeyPreview = true;

        _toolbar = new Panel
        {
            Visible = false,
            Height = 36,
            Width = 532,
            BackColor = Color.FromArgb(30, 32, 38),
            Padding = new Padding(4)
        };

        _btnRect = MakeToolButton("Khung", 4, () => SetTool(AnnotationTool.Rect));
        _btnArrow = MakeToolButton("Mũi tên", 68, () => SetTool(AnnotationTool.Arrow));
        _btnBlur = MakeToolButton("Che mờ", 138, () => SetTool(AnnotationTool.Blur));
        _btnUndo = MakeToolButton("Hoàn tác", 208, UndoLast);
        _btnOcr = MakeToolButton("Copy chữ", 278, () => _ = FinishOcrAsync());
        _btnCopyOnly = MakeToolButton("Chép ảnh", 352, () => FinishCapture(copyOnly: true));
        _btnDone = MakeToolButton("✓ Dán", 428, () => FinishCapture(copyOnly: false));
        _btnCancel = MakeToolButton("✕", 498, CancelCapture);

        _btnOcr.Width = 70;
        _btnOcr.BackColor = Color.FromArgb(46, 125, 50);
        _btnCopyOnly.Width = 72;
        _btnCopyOnly.BackColor = Color.FromArgb(71, 85, 105);
        _btnDone.Width = 66;
        _btnDone.BackColor = Color.FromArgb(0, 104, 255);
        _btnCancel.Width = 28;

        _toolbar.Controls.AddRange(new Control[] { _btnRect, _btnArrow, _btnBlur, _btnUndo, _btnOcr, _btnCopyOnly, _btnDone, _btnCancel });
        Controls.Add(_toolbar);
        UpdateToolButtonStyles();
    }

    private Button MakeToolButton(string text, int left, Action onClick)
    {
        var btn = new Button
        {
            Text = text,
            Left = left,
            Top = 4,
            Width = 60,
            Height = 28,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Color.FromArgb(52, 55, 66),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            TabStop = false
        };
        btn.FlatAppearance.BorderSize = 0;
        if (text is "Mũi tên" or "Che mờ" or "Hoàn tác") btn.Width = 66;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void SetTool(AnnotationTool tool)
    {
        _activeTool = tool;
        UpdateToolButtonStyles();
    }

    private void UpdateToolButtonStyles()
    {
        Color active = Color.FromArgb(229, 57, 53);
        Color idle = Color.FromArgb(52, 55, 66);
        _btnRect.BackColor = _activeTool == AnnotationTool.Rect ? active : idle;
        _btnArrow.BackColor = _activeTool == AnnotationTool.Arrow ? active : idle;
        _btnBlur.BackColor = _activeTool == AnnotationTool.Blur ? active : idle;
        _btnUndo.Enabled = _annotations.Count > 0;
    }

    private void UndoLast()
    {
        if (_annotations.Count == 0) return;
        _annotations.RemoveAt(_annotations.Count - 1);
        UpdateToolButtonStyles();
        Invalidate();
    }

    private void CancelCapture()
    {
        FeatureLogger.Info("screenshot", "Screen capture cancelled by user.");
        DialogResult = DialogResult.Cancel;
        Close();
    }

    private void FinishCapture(bool copyOnly = false)
    {
        if (_selection.Width < 8 || _selection.Height < 8)
        {
            CancelCapture();
            return;
        }

        CopyOnly = copyOnly;
        using var composed = new Bitmap(_screenBitmap);
        using (var g = Graphics.FromImage(composed))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var item in _annotations)
            {
                DrawAnnotation(g, composed, item);
            }
        }

        CapturedRegion = composed.Clone(_selection, composed.PixelFormat);
        FeatureLogger.Info("screenshot", "Captured screen region.",
            $"Width={_selection.Width}, Height={_selection.Height}\nAnnotations={_annotations.Count}");
        DialogResult = DialogResult.OK;
        Close();
    }

    private async Task FinishOcrAsync()
    {
        if (_selection.Width < 8 || _selection.Height < 8)
        {
            CancelCapture();
            return;
        }

        _btnOcr.Enabled = false;
        _btnDone.Enabled = false;
        try
        {
            using var regionBmp = _screenBitmap.Clone(_selection, _screenBitmap.PixelFormat);
            OcrText = await OcrService.ExtractTextAsync(regionBmp);
            IsOcrMode = true;
            FeatureLogger.Info("screenshot", "OCR completed on captured region.", $"Length={OcrText.Length}");
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            FeatureLogger.Error("screenshot", "OCR failed on captured region.", ex);
            MessageBox.Show(this, $"Không thể nhận diện chữ (OCR): {ex.Message}", "ZaloWebView", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _btnOcr.Enabled = true;
            _btnDone.Enabled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            CancelCapture();
            return;
        }

        if (_stage == CaptureStage.Editing)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                FinishCapture(copyOnly: false);
                return;
            }
            if (e.Control && e.KeyCode == Keys.Z)
            {
                e.SuppressKeyPress = true;
                UndoLast();
                return;
            }
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            CancelCapture();
            return;
        }

        if (e.Button != MouseButtons.Left)
        {
            base.OnMouseDown(e);
            return;
        }

        if (_stage == CaptureStage.Selecting)
        {
            _isDragging = true;
            _dragStart = e.Location;
            _selection = new Rectangle(e.Location, Size.Empty);
            Invalidate();
        }
        else if (_stage == CaptureStage.Editing && _selection.Contains(e.Location))
        {
            _isDragging = true;
            _dragStart = e.Location;
            _dragCurrent = e.Location;
        }

        base.OnMouseDown(e);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (_stage == CaptureStage.Editing && e.Button == MouseButtons.Left && _selection.Contains(e.Location))
        {
            FinishCapture(copyOnly: false);
            return;
        }
        base.OnMouseDoubleClick(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_isDragging)
        {
            if (_stage == CaptureStage.Selecting)
            {
                int x = Math.Min(_dragStart.X, e.X);
                int y = Math.Min(_dragStart.Y, e.Y);
                int w = Math.Abs(e.X - _dragStart.X);
                int h = Math.Abs(e.Y - _dragStart.Y);
                _selection = new Rectangle(x, y, w, h);
                Invalidate();
            }
            else if (_stage == CaptureStage.Editing)
            {
                _dragCurrent = ClampToSelection(e.Location);
                Invalidate();
            }
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!_isDragging || e.Button != MouseButtons.Left)
        {
            base.OnMouseUp(e);
            return;
        }

        _isDragging = false;

        if (_stage == CaptureStage.Selecting)
        {
            if (_selection.Width >= 8 && _selection.Height >= 8)
            {
                _stage = CaptureStage.Editing;
                PositionToolbar();
                _toolbar.Visible = true;
                UpdateToolButtonStyles();
                Invalidate();
            }
            else
            {
                FeatureLogger.Info("screenshot", "Ignored tiny screen selection.");
                DialogResult = DialogResult.Cancel;
                Close();
            }
        }
        else if (_stage == CaptureStage.Editing)
        {
            Point endPt = ClampToSelection(e.Location);
            if (Math.Abs(endPt.X - _dragStart.X) >= 4 || Math.Abs(endPt.Y - _dragStart.Y) >= 4)
            {
                _annotations.Add(new AnnotationItem(_activeTool, _dragStart, endPt));
                UpdateToolButtonStyles();
            }
            Invalidate();
        }

        base.OnMouseUp(e);
    }

    private Point ClampToSelection(Point pt)
        => new(Math.Clamp(pt.X, _selection.Left, _selection.Right),
               Math.Clamp(pt.Y, _selection.Top, _selection.Bottom));

    private void PositionToolbar()
    {
        int x = Math.Clamp(_selection.Right - _toolbar.Width, 4, Math.Max(4, Width - _toolbar.Width - 4));
        int y = _selection.Bottom + 8 + _toolbar.Height <= Height
            ? _selection.Bottom + 8
            : Math.Max(4, _selection.Top - _toolbar.Height - 8);
        _toolbar.Location = new Point(x, y);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.DrawImageUnscaled(_screenBitmap, 0, 0);

        using var dimBrush = new SolidBrush(Color.FromArgb(110, 0, 0, 0));
        using var region = new Region(new Rectangle(0, 0, Width, Height));
        if (_selection.Width > 0 && _selection.Height > 0)
        {
            region.Exclude(_selection);
        }
        e.Graphics.FillRegion(dimBrush, region);

        if (_selection.Width > 0 && _selection.Height > 0)
        {
            e.Graphics.SetClip(_selection);
            foreach (var item in _annotations)
            {
                DrawAnnotation(e.Graphics, _screenBitmap, item);
            }
            if (_stage == CaptureStage.Editing && _isDragging)
            {
                DrawAnnotation(e.Graphics, _screenBitmap, new AnnotationItem(_activeTool, _dragStart, _dragCurrent));
            }
            e.Graphics.ResetClip();

            using var pen = new Pen(Color.FromArgb(0, 145, 255), 2f);
            e.Graphics.DrawRectangle(pen, _selection);

            string sizeLabel = _stage == CaptureStage.Editing
                ? $"{_selection.Width} x {_selection.Height}  (Enter: Dán | Esc: Hủy)"
                : $"{_selection.Width} x {_selection.Height}";
            using var font = new Font("Segoe UI", 9f, FontStyle.Bold);
            SizeF textSize = e.Graphics.MeasureString(sizeLabel, font);
            float labelY = _selection.Top >= textSize.Height + 8 ? _selection.Top - textSize.Height - 4 : _selection.Bottom + 4;
            var labelRect = new RectangleF(_selection.Left, labelY, textSize.Width + 8, textSize.Height + 2);
            using var bgBrush = new SolidBrush(Color.FromArgb(200, 20, 20, 20));
            e.Graphics.FillRectangle(bgBrush, labelRect);
            e.Graphics.DrawString(sizeLabel, font, Brushes.White, labelRect.X + 4, labelRect.Y + 1);
        }
    }

    private static void DrawAnnotation(Graphics g, Bitmap sourceBitmap, AnnotationItem item)
    {
        Rectangle rect = Rectangle.FromLTRB(
            Math.Min(item.Start.X, item.End.X),
            Math.Min(item.Start.Y, item.End.Y),
            Math.Max(item.Start.X, item.End.X),
            Math.Max(item.Start.Y, item.End.Y));

        switch (item.Tool)
        {
            case AnnotationTool.Rect:
                if (rect.Width < 2 || rect.Height < 2) return;
                using (var pen = new Pen(Color.FromArgb(229, 57, 53), 3f))
                {
                    g.DrawRectangle(pen, rect);
                }
                break;

            case AnnotationTool.Arrow:
                using (var pen = new Pen(Color.FromArgb(229, 57, 53), 3.5f))
                {
                    pen.CustomEndCap = new AdjustableArrowCap(5, 5, true);
                    g.DrawLine(pen, item.Start, item.End);
                }
                break;

            case AnnotationTool.Blur:
                if (rect.Width < 4 || rect.Height < 4) return;
                ApplyPixelate(g, sourceBitmap, rect, blockSize: 10);
                break;
        }
    }

    private static void ApplyPixelate(Graphics g, Bitmap source, Rectangle rect, int blockSize)
    {
        Rectangle safe = Rectangle.Intersect(rect, new Rectangle(0, 0, source.Width, source.Height));
        if (safe.Width <= 0 || safe.Height <= 0) return;

        for (int y = safe.Top; y < safe.Bottom; y += blockSize)
        {
            int bh = Math.Min(blockSize, safe.Bottom - y);
            for (int x = safe.Left; x < safe.Right; x += blockSize)
            {
                int bw = Math.Min(blockSize, safe.Right - x);
                Color sample = source.GetPixel(x + bw / 2, y + bh / 2);
                using var brush = new SolidBrush(sample);
                g.FillRectangle(brush, x, y, bw, bh);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _screenBitmap.Dispose();
        }
        base.Dispose(disposing);
    }
}
