using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Poe2Helper.Buffs;

// Zeigt beim Charakter, wie lange der Buff noch läuft.
internal sealed class BuffOverlay : OverlayForm
{
    private const int TickMs = 100;
    private const int SampleSeconds = 8;
    private const int IconSize = 56;
    private const int NumberWidth = 60;
    private const int Edge = 6;

    private readonly Bitmap _icon;
    private readonly AppSettings _settings;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = TickMs };
    private Rectangle _game;
    private DateTime _endsAt;
    private int _seconds;
    private bool _isInGame;
    private bool _isMoving;
    private Point? _grip;
    private Font? _font;

    public BuffOverlay(Bitmap icon, AppSettings settings)
    {
        _icon = icon;
        _settings = settings;
        _timer.Tick += (_, _) => UpdateTime();
    }

    public void Start(Rectangle game, DateTime endsAt)
    {
        _game = game;
        _endsAt = endsAt;
        Place();
        _timer.Start();
        UpdateTime();
    }

    public void Stop()
    {
        _endsAt = default;
        UpdateTime();
    }

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        UpdateTime();
    }

    public void StartMoving(Rectangle game)
    {
        _game = game;
        _isMoving = true;
        SetClickThrough(false);
        Cursor = Cursors.SizeAll;
        Place();
        UpdateTime();
    }

    public void StopMoving()
    {
        _isMoving = false;
        _grip = null;
        SetClickThrough(true);
        UpdateTime();
    }

    private void UpdateTime()
    {
        var left = (int)Math.Ceiling((_endsAt - DateTime.UtcNow).TotalSeconds);
        if (left <= 0)
            _timer.Stop();

        var seconds = _isMoving ? SampleSeconds : left;
        if (seconds <= 0 || !_isInGame && !_isMoving)
        {
            Hide();
            return;
        }
        if (_seconds != seconds)
        {
            _seconds = seconds;
            Invalidate();
        }
        if (!Visible)
            Show();
    }

    private void Place()
    {
        // Erst auf den richtigen Monitor, damit DeviceDpi stimmt
        Location = _game.Location;
        _font?.Dispose();
        _font = new Font("Bahnschrift", Scaled(44), FontStyle.Bold, GraphicsUnit.Pixel);
        Size = new Size(Scaled(IconSize + NumberWidth + 2 * Edge), Scaled(IconSize + 2 * Edge));

        // Ohne eigene Position knapp über dem Lebensbalken des Charakters
        var offset = _settings.BuffPosition
            ?? new WindowOffset((_game.Width - Width) / 2, (int)(_game.Height * 0.31) - Height);
        Location = new Point(
            _game.X + Math.Clamp(offset.X, 0, Math.Max(0, _game.Width - Width)),
            _game.Y + Math.Clamp(offset.Y, 0, Math.Max(0, _game.Height - Height)));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_isMoving && e.Button == MouseButtons.Left)
            _grip = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_grip is { } grip)
            Location = new Point(Left + e.X - grip.X, Top + e.Y - grip.Y);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_grip is null)
            return;
        _grip = null;
        _settings.BuffPosition = new WindowOffset(Left - _game.X, Top - _game.Y);
        _settings.Save();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var edge = Scaled(Edge);
        var icon = new Rectangle(edge, edge, Scaled(IconSize), Scaled(IconSize));
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(_icon, icon);

        var number = Rectangle.FromLTRB(icon.Right, 0, ClientSize.Width, ClientSize.Height);
        TextRenderer.DrawText(e.Graphics, _seconds.ToString(), _font, number, Theme.Text,
            TextFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, _isMoving ? Theme.Accent : Theme.Line, ButtonBorderStyle.Solid);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _font?.Dispose();
        }
        base.Dispose(disposing);
    }
}
