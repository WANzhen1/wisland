using System.Drawing.Drawing2D;
using System.Windows.Forms;
using WislandSharp.Native;

namespace WislandSharp.UI;

/// <summary>
/// 无边框内联输入浮层。只负责输入法和文本编辑，视觉上嵌入刘海翻译卡片，
/// 不是独立的翻译窗口。
/// </summary>
internal sealed class TranslationInputOverlay : Form
{
    private readonly TextBox _input;
    private readonly Action<string> _onSubmit;
    private Color _back = Color.FromArgb(28, 30, 40);
    private Color _fore = Color.White;
    private string _placeholder = "";
    private bool _showingPlaceholder;
    private Rectangle _lastBounds;

    public event Action<bool>? FocusChanged;

    public bool IsPointerOver => Visible && Bounds.Contains(Cursor.Position);

    public TranslationInputOverlay(Action<string> onSubmit)
    {
        _onSubmit = onSubmit;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        BackColor = _back;
        ForeColor = _fore;
        Padding = new Padding(10, 7, 10, 7);

        _input = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = true,
            AcceptsTab = false,
            WordWrap = true,
            ScrollBars = ScrollBars.None,
            BorderStyle = BorderStyle.None,
            TabStop = false,
            BackColor = _back,
            ForeColor = _fore,
            Font = new Font("Microsoft YaHei UI", 11f),
            PlaceholderText = ""
        };
        _input.Enter += (_, _) =>
        {
            ClearPlaceholder();
            FocusChanged?.Invoke(true);
        };
        _input.Leave += (_, _) =>
        {
            if (_input.TextLength == 0) ShowPlaceholder();
            FocusChanged?.Invoke(false);
        };
        _input.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _onSubmit(GetText());
            }
        };
        Controls.Add(_input);
        ApplyRegion();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ActiveControl = null;
    }

    public void SetTheme(Color back, Color fore, string placeholder)
    {
        bool colorChanged = back != _back || fore != _fore;
        _back = back;
        _fore = fore;
        if (colorChanged)
        {
            BackColor = back;
            _input.BackColor = back;
            _input.ForeColor = fore;
            ApplyRegion();
        }
        if (!string.Equals(_placeholder, placeholder, StringComparison.Ordinal))
        {
            _placeholder = placeholder;
            if (_input.TextLength == 0 || _showingPlaceholder)
                ShowPlaceholder();
        }
    }

    public void SetScreenBounds(Rectangle bounds)
    {
        if (bounds == _lastBounds) return;
        bool resized = bounds.Size != _lastBounds.Size;
        _lastBounds = bounds;
        Bounds = bounds;
        if (resized) ApplyRegion();
    }

    public void ShowOverlay()
    {
        if (!Visible) Show();
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    public void HideOverlay()
    {
        if (Visible) Hide();
    }

    public void FocusEditor()
    {
        ShowOverlay();
        Activate();
        _input.Focus();
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    public void SetText(string text)
    {
        ClearPlaceholder();
        _input.Text = text ?? "";
        if (_input.TextLength == 0 && !_input.Focused) ShowPlaceholder();
        _input.SelectionStart = _input.TextLength;
    }

    public string GetText() => _showingPlaceholder ? "" : _input.Text.Trim();

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
    }

    private void ApplyRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        using var path = new GraphicsPath();
        const float radius = 10f;
        var rect = new RectangleF(0, 0, Width, Height);
        path.AddArc(rect.Left, rect.Top, radius * 2, radius * 2, 180, 90);
        path.AddArc(rect.Right - radius * 2, rect.Top, radius * 2, radius * 2, 270, 90);
        path.AddArc(rect.Right - radius * 2, rect.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
        path.CloseFigure();
        Region = new Region(path);
    }

    private void ShowPlaceholder()
    {
        if (string.IsNullOrEmpty(_placeholder)) return;
        _showingPlaceholder = true;
        _input.ForeColor = Blend(_fore, _back, 0.45f);
        _input.Text = _placeholder;
        _input.SelectionStart = 0;
        _input.SelectionLength = 0;
    }

    private void ClearPlaceholder()
    {
        if (!_showingPlaceholder) return;
        _showingPlaceholder = false;
        _input.Text = "";
        _input.ForeColor = _fore;
    }

    private static Color Blend(Color fore, Color back, float amount)
        => Color.FromArgb(
            (int)(fore.R * amount + back.R * (1 - amount)),
            (int)(fore.G * amount + back.G * (1 - amount)),
            (int)(fore.B * amount + back.B * (1 - amount)));
}
