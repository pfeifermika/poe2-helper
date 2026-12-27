using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using Keys = System.Windows.Forms.Keys;

namespace Poe2Helper.Temple;

// Hilft beim Bauen in der Tempel-Konsole: liest sie nach der Taste zum Prüfen und zeichnet den besten Zug auf die Felder.
internal sealed class TempleCheck : IDisposable
{
    private const string StateFile = "tempel.json";
    // So heißen im Log die Vaal Ruins und der Tempel
    private const string TempleAreas = "Incursion";
    private const int HideMs = 50;
    // Damit schließt sich auch die Konsole
    private static readonly HashSet<Keys> LeaveKeys = [Keys.Escape, Keys.W, Keys.A, Keys.S, Keys.D];
    // Schnelles Lesen soll keine Meldung aufblitzen lassen
    private const int ShowReadingMs = 300;

    private readonly AppSettings _settings;
    private readonly CheckKey _key;
    private readonly RawKeyboard _keyboard;
    private readonly GameLog _log = new();
    private readonly TempleSolver _solver = new();
    private readonly TempleMarks _marks = new();
    private readonly TempleBar _bar;
    private readonly TempleRoomChoice _choice = new();
    private readonly ResultPopup _note = new();
    private readonly HashSet<int> _done = [];
    private readonly Dictionary<int, string?> _fixes = [];
    private TemplePlan? _plan;
    private Rectangle _game;
    private bool _isOpen;
    private bool _isInGame;
    private bool _isReading;

    public OnOffSetting OnOff { get; }
    public OnOffSetting Progress { get; }
    public OnOffSetting AllPoints { get; }

    public TempleCheck(AppSettings settings, CheckKey key, RawKeyboard keyboard)
    {
        _settings = settings;
        _key = key;
        _keyboard = keyboard;
        _bar = new TempleBar(settings);
        OnOff = new OnOffSetting(settings.IsTempleOn, isOn => settings.Change(() => settings.IsTempleOn = isOn));
        Progress = new OnOffSetting(settings.HasTempleProgress, isOn => settings.Change(() => settings.HasTempleProgress = isOn));
        AllPoints = new OnOffSetting(settings.HasAllTemplePoints, isOn => settings.Change(() => settings.HasAllTemplePoints = isOn));

        key.Use(OnOff);
        key.Copied += text =>
        {
            if (text is null)
                Scan();
        };
        OnOff.Changed += () =>
        {
            if (OnOff.IsOn)
            {
                FollowLog();
                return;
            }
            _log.Forget();
            Close();
            _solver.Stop();
        };
        _log.AreaChanged += () =>
        {
            Close();
            UpdateSolver();
        };
        _bar.CloseRequested += Close;
        _bar.GoalChanged += Replan;
        _bar.PasteRequested += PasteLayout;
        _marks.TileClicked += OnTileClicked;
        _marks.ConsoleLeft += Close;
        _choice.Chosen += (tile, room) =>
        {
            _fixes[tile] = room;
            Replan();
        };
    }

    private bool IsInTemple => _log.Area?.StartsWith(TempleAreas, StringComparison.Ordinal) == true;

    public bool IsWindow(IntPtr window) => _bar.IsHandle(window) || _marks.IsHandle(window) || _choice.IsHandle(window);

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        if (OnOff.IsOn)
            FollowLog();
        ShowWindows();
    }

    private void FollowLog()
    {
        _log.SetInGame(_isInGame);
        if (_isInGame)
            UpdateSolver();
    }

    // Der Browser läuft nur dort, wo es eine Konsole gibt
    private void UpdateSolver()
    {
        if (IsInTemple)
            _solver.Prepare();
        else
            _solver.Stop();
    }

    private async void Scan()
    {
        // Wer hier den Bildschirm nimmt, hält auch Expedition vom Lesen ab
        if (!OnOff.IsOn || !IsInTemple || GameWindow.FindActive() is not { } game || !_key.TryUseScreen() || _isReading)
            return;

        await RunAsync(async () =>
        {
            using var image = await TakeAsync(game);
            _fixes.Clear();
            var reading = _solver.ReadAsync(image, CreateRequest());
            if (await Task.WhenAny(reading, Task.Delay(ShowReadingMs)) != reading && GameWindow.FindActive() == game)
            {
                _bar.ShowStatus("Tempel wird gelesen");
                _bar.ShowOver(game);
            }
            var plan = await reading;
            // Schon losgelaufen, die Konsole ist zu
            if (LeaveKeys.Any(KeyState.IsDown))
            {
                Close();
                return;
            }
            if (!plan.IsFound)
            {
                Close();
                _note.ShowWarning("Tempel nicht erkannt");
                return;
            }
            _game = game;
            Open(plan);
        });
    }

    // Eigene Fenster dürfen nicht mit aufs Bild
    private async Task<Bitmap> TakeAsync(Rectangle game)
    {
        var isCovered = _marks.IsVisible || _choice.IsVisible || _note.Visible;
        _marks.Hide();
        _choice.Hide();
        _note.HidePopup();
        var covering = SideWindow.HideOver(game);
        try
        {
            if (isCovered || covering.Count > 0)
                await Task.Delay(HideMs);
            return ScreenCapture.Take(game);
        }
        finally
        {
            SideWindow.ShowAgain(covering);
        }
    }

    // Rechnet mit dem letzten Bild weiter, der Bildschirm bleibt ungelesen
    private async void Replan()
    {
        if (_plan is null || _isReading)
            return;
        if (_done.Count > 0)
        {
            // Inzwischen liegen Karten, die auf dem Bild noch fehlen
            _plan = null;
            _marks.Hide();
            _bar.ShowStatus("Tempel neu prüfen");
            return;
        }
        await RunAsync(async () => Open(await _solver.PlanAsync(CreateRequest())));
    }

    private async void PasteLayout()
    {
        var isFound = false;
        await RunAsync(async () =>
        {
            if (await _solver.FindLayoutAsync(ReadClipboard()) is not { } layout)
            {
                _bar.ShowStatus("Kein Layout-Code kopiert", isWarning: true);
                return;
            }
            _settings.Change(() =>
            {
                _settings.TempleLayout = layout;
                _settings.TempleGoal = TempleBar.LayoutGoal;
            });
            _bar.ShowGoal();
            isFound = true;
        });
        if (isFound)
            Replan();
    }

    private static string ReadClipboard()
    {
        try
        {
            return System.Windows.Forms.Clipboard.GetText();
        }
        catch (ExternalException)
        {
            return "";
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_isReading)
            return;
        _isReading = true;
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            // Der Charakter hat den Tempel inzwischen verlassen
        }
        catch (TempleException e)
        {
            Close();
            _note.ShowWarning(e.Message);
        }
        catch (Win32Exception)
        {
            _note.ShowWarning("Bildschirm nicht lesbar");
        }
        finally
        {
            _isReading = false;
        }
    }

    private TempleRequest CreateRequest() => new("")
    {
        Goal = _settings.TempleGoal,
        Layout = _settings.TempleLayout,
        Saved = Storage.Load<string>(StateFile),
        HasProgress = Progress.IsOn,
        HasAllPoints = AllPoints.IsOn,
        Fixes = _fixes,
    };

    private void Open(TemplePlan plan)
    {
        if (!plan.IsFound || !IsInTemple)
            return;
        if (plan.Saved is { } saved)
            Storage.Save(StateFile, saved);
        _plan = plan;
        _done.Clear();
        var (status, isWarning) = Describe(plan);
        _bar.ShowStatus(status, isWarning);
        if (!_isOpen)
        {
            _isOpen = true;
            _keyboard.Pressed += OnKey;
        }
        ShowWindows();
    }

    private static (string? Text, bool IsWarning) Describe(TemplePlan plan)
    {
        if (plan.IsCovered)
            return ("Maus vom Tempel nehmen und neu prüfen", true);
        if (plan.Steps.Count == 0 && plan.Unclear.Count > 0)
            return ("Feld mit ? anklicken und Raum wählen", true);
        if (plan.NeedsSlots)
            return ("Belohnung anklicken, Maus weg und neu prüfen", true);
        if (plan.IsRoyalAtRisk)
            return ("Royal Access geht verloren, der Weg zu Atziri fehlt", true);
        if (plan.Reroll is not null)
            return ("Nach dem Legen Puhuarte, dann neu prüfen", false);
        if (plan.Steps.Count > 0)
            return (null, false);
        if (plan.HasRewards)
            return ("Keine Belohnung nötig, Plätze frei lassen", false);
        return (plan.HasCards ? "Keine Karte passt" : "Keine Karten mehr", false);
    }

    private void OnKey(Keys key)
    {
        if (LeaveKeys.Contains(key) && _isInGame)
            Close();
    }

    private void OnTileClicked(int tile, bool isDown)
    {
        if (_plan is not { } plan)
            return;
        if (plan.Steps.Any(step => step.Tile == tile) && _done.Add(tile))
        {
            _marks.ShowPlan(plan, _done, _game);
        }
        else if (isDown && plan.Medallions.Any(medallion => medallion.Tile == tile))
        {
            // Eingesetzt. Wie die übrigen Medaillons nachrücken, ist nicht bekannt, sie verlieren deshalb ihren Rahmen
            _plan = plan with
            {
                Medallions = plan.Medallions.Where(medallion => medallion.Tile != tile).Select(medallion => medallion with { From = null }).ToList(),
                Reroll = null,
            };
            _marks.ShowPlan(_plan, _done, _game);
        }
        // Erst beim Loslassen, sonst trifft das den ersten Raum der Auswahl
        else if (!isDown && plan.Unclear.Contains(tile))
        {
            _choice.Ask(tile, _marks.FindTile(tile), _solver.Rooms, _game);
        }
    }

    private void Close()
    {
        if (_isOpen)
            _keyboard.Pressed -= OnKey;
        _isOpen = false;
        _plan = null;
        ShowWindows();
    }

    private void ShowWindows()
    {
        if (_isOpen && _isInGame && GameWindow.FindActive() is { } game)
        {
            _bar.ShowOver(game);
            // Hat das Spiel eine andere Größe, passen die Felder nicht mehr
            if (_plan is { } plan && game == _game)
                _marks.ShowPlan(plan, _done, game);
            return;
        }
        _marks.Hide();
        _choice.Hide();
        _bar.Hide();
    }

    public void Dispose()
    {
        if (_isOpen)
            _keyboard.Pressed -= OnKey;
        _log.Dispose();
        _solver.Dispose();
        _note.Dispose();
    }
}
