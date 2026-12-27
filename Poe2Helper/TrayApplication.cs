using System.Drawing;
using System.Windows.Forms;
using Poe2Helper.Affixes;
using Poe2Helper.Buffs;
using Poe2Helper.Expedition;
using Poe2Helper.Genesis;
using Poe2Helper.Hideout;
using Poe2Helper.ItemCheck;
using Poe2Helper.Kurse;
using Poe2Helper.WellOfSouls;

namespace Poe2Helper;

internal sealed class TrayApplication : IDisposable
{
    // So lange ist der Mirror noch am Verschwinden, das Vorbereiten würde ihn anhalten
    private static readonly TimeSpan PrepareDelay = TimeSpan.FromSeconds(0.6);

    private readonly ExchangeRates _exchangeRates;
    private readonly CheckKey _checkKey;
    private readonly ItemChecker _itemChecker;
    private readonly WellCheck _well;
    private readonly AffixCheck _affixes;
    private readonly ExpeditionCheck _expedition;
    private readonly HideoutCommand _hideout;
    private readonly GenesisTree _genesis;
    private readonly BuffTimer _buffs;
    private readonly StartOverlay _start;
    private readonly AppUpdates _updates;
    private readonly RawKeyboard _keyboard = new();
    private readonly ForegroundWatcher _foreground = new();
    private readonly ContextMenuStrip _menu = new();
    private readonly NotifyIcon _icon;
    private readonly HotkeySetting[] _hotkeys;
    private readonly AppSettings _settings;
    private SettingsWindow? _settingsWindow;
    private (bool IsInGame, bool KeepWindows)? _state;

    public TrayApplication(Action exit)
    {
        var settings = _settings = AppSettings.Load();
        _exchangeRates = new ExchangeRates(settings);
        _checkKey = new CheckKey(settings.CheckHotkey, _keyboard, combo => settings.Change(() => settings.CheckHotkey = combo));
        _itemChecker = new ItemChecker(_exchangeRates.Prices, settings, _checkKey);
        _well = new WellCheck(settings, _checkKey);
        _affixes = new AffixCheck(_exchangeRates.Prices, settings, _checkKey, _well.IsMeant);
        _expedition = new ExpeditionCheck(_exchangeRates.Prices, settings, _checkKey);
        _hideout = new HideoutCommand(settings);
        _genesis = new GenesisTree(settings);
        _buffs = new BuffTimer(settings, _keyboard);
        _updates = new AppUpdates(exit);
        _hotkeys = [_exchangeRates.Hotkey, _affixes.Hotkey, _hideout.Hotkey, _genesis.Hotkey];
        _start = new StartOverlay(settings, FindMainKeys, () => _hotkeys.Where(hotkey => hotkey.IsTaken).Select(hotkey => hotkey.Combo).ToList());

        _exchangeRates.SettingsRequested += ShowSettings;
        _affixes.SettingsRequested += ShowSettings;
        _menu.Items.Add(_exchangeRates.MenuItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(CreateUpdateItem());
        _menu.Items.Add("Einstellungen", null, (_, _) => ShowSettings());
        _menu.Items.Add("Beenden", null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "PoE2 Helper",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ShowSettings();
        };

        SetInGame(GameWindow.FindActive() is not null);
        _foreground.Checked += window =>
        {
            // Diese Fenster gehören zum Spiel dazu. Beim Tippen in Suche und Chat und in den Einstellungen ruhen die Tasten, die Fenster bleiben.
            if (_affixes.IsChat(window) || _affixes.IsWindow(window) || _exchangeRates.IsChat(window)
                || _settingsWindow?.IsOverGame(window) == true)
                SetInGame(false, keepWindows: true);
            else if (!_genesis.IsWindow(window))
                SetInGame(GameWindow.IsGame(window));
        };
        _exchangeRates.Start();
        _updates.Start();
    }

    // Außerhalb des Spiels gehören die Tasten anderen Programmen, etwa F5 zum Neuladen
    private void SetInGame(bool isInGame, bool keepWindows = false)
    {
        if (_state == (isInGame, keepWindows))
            return;
        _state = (isInGame, keepWindows);
        _exchangeRates.SetInGame(isInGame);
        _checkKey.SetInGame(isInGame);
        _hideout.Hotkey.SetActive(isInGame);
        _buffs.SetInGame(isInGame);
        _genesis.Hotkey.SetActive(isInGame);
        if (keepWindows)
            return;
        _genesis.SetInGame(isInGame);
        _affixes.SetInGame(isInGame);
        _exchangeRates.ShowChat(isInGame);
        _start.SetInGame(isInGame);
        _settingsWindow?.SetInGame(isInGame);
    }

    private IEnumerable<IKeySetting> FindMainKeys()
    {
        if (_checkKey.IsUsed)
            yield return _checkKey;
        if (_affixes.Hotkey.OnOff is not { IsOn: false })
            yield return _affixes.Hotkey;
        yield return _exchangeRates.Hotkey;
    }

    private ToolStripMenuItem CreateUpdateItem()
    {
        var item = new ToolStripMenuItem(_updates.ActionText) { Visible = _updates.IsAvailable };
        item.Click += async (_, _) => await _updates.RunAsync();
        _updates.Changed += () =>
        {
            item.Text = _updates.ActionText;
            item.Enabled = !_updates.IsBusy;
        };
        return item;
    }

    // installed: die Version, für deren Installation die App gerade neu gestartet ist
    public async void Greet(string? installed, bool isFirstRun)
    {
        if (isFirstRun)
        {
            ShowSettings();
            PrepareWindows();
            if (_updates.IsAvailable)
                await _updates.CheckAsync();
            return;
        }

        var overlay = new UpdateOverlay(_updates);
        // Läuft das Spiel schon, käme sonst der Mirror zweimal zugleich, und das Vorbereiten hielte ihn an
        _start.IsPaused = true;
        await (installed is null ? overlay.SearchAsync() : overlay.ShowInstalledAsync(installed));
        await Task.Delay(PrepareDelay);
        PrepareWindows();
        _start.IsPaused = false;
    }

    private void PrepareWindows()
    {
        _affixes.Prepare();
        _exchangeRates.Prepare();
    }

    public void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(
                _settings, _exchangeRates.Service, _checkKey, _itemChecker.OnOff, _well.OnOff, _expedition.OnOff,
                _exchangeRates.Hotkey, [_affixes.Hotkey, _hideout.Hotkey, _genesis.Hotkey], _buffs, _start.OnOff, _updates);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        _settingsWindow.Open();
    }

    private static Icon LoadIcon()
    {
        using var stream = typeof(TrayApplication).Assembly.GetManifestResourceStream("app.ico")!;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _updates.Dispose();
        _foreground.Dispose();
        _buffs.Dispose();
        _genesis.Dispose();
        _hideout.Dispose();
        _expedition.Dispose();
        _affixes.Dispose();
        _well.Dispose();
        _itemChecker.Dispose();
        _checkKey.Dispose();
        _exchangeRates.Dispose();
        _keyboard.Dispose();
        _icon.Visible = false;
        _icon.Icon?.Dispose();
        _icon.Dispose();
        _menu.Dispose();
    }
}
