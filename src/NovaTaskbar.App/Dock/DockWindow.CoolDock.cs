using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NovaTaskbar.App.Services;
using NovaTaskbar.App.Widgets;
using NovaTaskbar.Core.Apps;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Imaging;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Windows.Interop;
using NovaTaskbar.Windows.SystemInfo;

namespace NovaTaskbar.App.Dock;

/// <summary>
/// Ideias do CoolDock (cooldock.app, 12/12/2026; só ideias de recurso, implementação própria): esconder de capturas,
/// pastas de apps, perfis, recentes/perfis de navegador no menu do app, cópias do Dock nos outros monitores e o canal do
/// assistente (MCP).
/// </summary>
public sealed partial class DockWindow
{
    private readonly int _secondaryIndex = -1;
    private DispatcherQueueTimer? _captureTimer;
    private bool _captureHidden;
    private AssistantPipeServer? _assistantPipe;
    private DockAssistant? _assistant;

    /// <summary>Cópia do Dock num outro monitor: só apps, sem widgets, atalhos, barra do Windows ou assistente.</summary>
    internal bool IsSecondary => _secondaryIndex >= 0;

    /// <summary>Monitor em que este Dock está agora.</summary>
    internal IntPtr MonitorHandle => _monitor;

    /// <summary>Monitores ligados/desligados (o App recria as cópias).</summary>
    internal event Action? DisplayChanged;

    /// <summary>Fixar um app pelo assistente (mesmas regras do "Adicionar app").</summary>
    internal Func<string, string?>? PinFromAssistant { get; private set; }

    private void StartCoolDock()
    {
        _captureTimer = DispatcherQueue.CreateTimer();
        _captureTimer.Interval = TimeSpan.FromSeconds(1.5);
        _captureTimer.Tick += (_, _) => { if (_captureHidden) CaptureExclusion.ApplyToProcess(true); }; // painéis e menus abrem janelas novas
        PinFromAssistant = path =>
        {
            if (!SettingsValidator.IsAcceptablePath(path, out var reason)) return "Not allowed: " + reason;
            if (!AppIdentity.TryGetPackagedAumid(path, out _) && !File.Exists(path) && !Directory.Exists(path)) return "File not found";
            if (_settings.Current.PinnedApps.Any(a => a.Id == SettingsValidator.MakeId(path))) return "Already pinned";
            Pin(path, int.MaxValue);
            return null;
        };
    }

    private void StopCoolDock()
    {
        _captureTimer?.Stop();
        _assistantPipe?.Dispose();
        _assistantPipe = null;
    }

    private void ApplyCoolDock(DockSettings s)
    {
        if (_captureTimer is null) return; // ainda abrindo
        bool hide = s.Behavior.HideFromCapture;
        if (hide != _captureHidden)
        {
            _captureHidden = hide;
            CaptureExclusion.ApplyToProcess(hide);
            if (hide) _captureTimer.Start(); else _captureTimer.Stop();
            _log.LogInformation("Esconder de capturas: {On}", hide);
        }
        if (IsSecondary) return;
        bool assistant = s.Assistant.Enabled;
        if (assistant && _assistantPipe is null)
        {
            _assistant ??= new DockAssistant(_settings, PinFromAssistant!, _log);
            var ui = DispatcherQueue;
            var server = new NovaTaskbar.Core.Assistant.McpServer(_assistant, typeof(DockWindow).Assembly.GetName().Version?.ToString(3) ?? "1");
            _assistantPipe = new AssistantPipeServer(line =>
            {
                var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!ui.TryEnqueue(() =>
                {
                    try { tcs.SetResult(server.Handle(line)); }
                    catch (Exception ex) { _log.LogError(ex, "Assistente: falha ao responder"); tcs.SetResult(null); }
                })) tcs.SetResult(null);
                return tcs.Task;
            }, _log);
            _log.LogInformation("Assistente (MCP): canal local ligado");
        }
        else if (!assistant && _assistantPipe != null)
        {
            _assistantPipe.Dispose();
            _assistantPipe = null;
            _log.LogInformation("Assistente (MCP): canal local desligado");
        }
    }

    // ================================================================== pastas de apps

    private async Task<IconPixels?> FolderIconAsync(AppFolder folder, int px)
    {
        int cell = Math.Max(8, (int)Math.Round(px * 0.34));
        var icons = new List<(byte[], int, int)>();
        foreach (var app in folder.Apps.Take(4))
            if (await _icons.GetPixelsAsync(app.Path, cell) is { } p) icons.Add((p.Bgra, p.Width, p.Height));
        byte r = 140, g = 140, b = 146;
        double alpha = 0.34;
        if (folder.Color.Length > 0 && SettingsValidator.TryParseHexColor(folder.Color, out var cr, out var cg, out var cb)) { r = cr; g = cg; b = cb; alpha = 0.55; }
        return new IconPixels(FolderIcon.Compose(px, r, g, b, alpha, icons), px, px);
    }

    /// <summary>Clique na pasta: grade com os apps (clique abre; botão direito tira da pasta).</summary>
    private void OpenFolder(AppFolder folder, global::Windows.Foundation.Point at)
    {
        var panel = new StackPanel { Spacing = 8, Padding = new Thickness(4), MaxWidth = 380 };
        panel.Children.Add(new TextBlock { Text = folder.Name, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 4, ItemWidth = 86, ItemHeight = 84 };
        Flyout? flyout = null;
        foreach (var app in folder.Apps)
        {
            var a = app;
            var img = new Image { Width = 36, Height = 36, Stretch = Stretch.Uniform };
            _ = LoadSmallIcon(img, a.Path, 36);
            var label = new TextBlock { Text = a.DisplayName, FontSize = 11.5, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 78, HorizontalAlignment = HorizontalAlignment.Center };
            var sp = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(img);
            sp.Children.Add(label);
            var btn = new Button { Content = sp, Width = 82, Height = 80, Padding = new Thickness(2), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0) };
            ToolTipService.SetToolTip(btn, a.DisplayName);
            btn.Click += (_, _) => { flyout?.Hide(); _launcher.Launch(a.Path, a.DisplayName); };
            var ctx = new MenuFlyout();
            ctx.Items.Add(Item(L.T("Move out of the folder"), "", () => { flyout?.Hide(); _settings.Update(s => DockFolders.MoveOut(s, folder.Id, a.Id)); }));
            ctx.Items.Add(Item(L.T("Remove from Dock"), "", () => { flyout?.Hide(); _settings.Update(s => DockFolders.Find(s, folder.Id)?.Folder?.Apps.RemoveAll(x => x.Id == a.Id)); RemoveEmptyFolders(); }));
            btn.ContextFlyout = ctx;
            grid.Children.Add(btn);
        }
        panel.Children.Add(grid);
        if (folder.Apps.Count == 0) panel.Children.Add(new TextBlock { Text = L.T("Empty folder. Right-click an app in the Dock › Add to folder."), TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });
        WidgetActions.PanelPlacement = MenuPlacement;
        flyout = WidgetActions.ShowFlyout(panel, Root, at);
    }

    private async Task LoadSmallIcon(Image img, string path, int dip)
    {
        var px = await _icons.GetPixelsAsync(path, Math.Max(16, (int)Math.Round(dip * _scale)));
        if (IconService.ToImageSource(px) is { } src) img.Source = src;
    }

    private void RemoveEmptyFolders() => _settings.Update(s => s.PinnedApps.RemoveAll(p => p.Folder is { Apps.Count: 0 }));

    private void AddFolderMenuItems(MenuFlyout menu, AppFolder folder)
    {
        string id = folder.Id;
        menu.Items.Add(Item(L.T("Open folder"), "", () => OpenFolder(folder, new global::Windows.Foundation.Point(_lastPillWindow.X + _lastPillWindow.Width / 2, _lastPillWindow.Y))));
        menu.Items.Add(Item(L.T("Rename folder…"), "", () => AskText(L.T("Folder name"), folder.Name, name => _settings.Update(s => DockFolders.Rename(s, id, name)))));
        var color = new MenuFlyoutSubItem { Text = L.T("Folder color"), Icon = new FontIcon { Glyph = "" } };
        foreach (var hex in DockFolders.Colors)
        {
            string h = hex;
            var it = new RadioMenuFlyoutItem { Text = h.Length == 0 ? L.T("Glass (no color)") : h, GroupName = "fcolor", IsChecked = string.Equals(folder.Color, h, StringComparison.OrdinalIgnoreCase) };
            if (h.Length > 0 && ThemeHelper.ParseTint(h) is { } c) it.Icon = new FontIcon { Glyph = "", Foreground = new SolidColorBrush(c) };
            it.Click += (_, _) => _settings.Update(s => DockFolders.SetColor(s, id, h));
            color.Items.Add(it);
        }
        menu.Items.Add(color);
        menu.Items.Add(Item(L.T("Ungroup (apps back to the Dock)"), "", () => _settings.Update(s => DockFolders.Ungroup(s, id))));
        menu.Items.Add(Item(L.T("Remove folder from Dock"), "", () => _settings.Update(s => s.PinnedApps.RemoveAll(p => p.Folder?.Id == id))));
    }

    /// <summary>"Adicionar à pasta ›" no menu de um app (fixado ou só aberto).</summary>
    private void AddToFolderMenu(MenuFlyout menu, DockEntry entry)
    {
        string path = entry.Pin?.Path ?? entry.LaunchPath;
        if (!SettingsValidator.IsAcceptablePath(path, out _)) return;
        var app = new PinnedApp { Path = path, DisplayName = entry.DisplayName, Id = SettingsValidator.MakeId(path) };
        var sub = new MenuFlyoutSubItem { Text = L.T("Add to folder"), Icon = new FontIcon { Glyph = "" } };
        foreach (var f in _settings.Current.PinnedApps.Where(p => p.IsFolder).Select(p => p.Folder!))
        {
            string id = f.Id;
            sub.Items.Add(Item(f.Name, "", () => _settings.Update(s => DockFolders.Add(s, id, app))));
        }
        if (sub.Items.Count > 0) sub.Items.Add(new MenuFlyoutSeparator());
        sub.Items.Add(Item(L.T("New folder with this app…"), "", () => AskText(L.T("Folder name"), L.T("Folder"), name => _settings.Update(s =>
        {
            if (!s.PinnedApps.Any(p => p.Id == app.Id)) s.PinnedApps.Add(app); // app aberto e não fixado: entra no lugar do fim
            DockFolders.CreateWith(s, s.PinnedApps.First(p => p.Id == app.Id), name);
        }))));
        menu.Items.Add(sub);
    }

    /// <summary>Caixa simples para digitar um nome (pasta, perfil).</summary>
    private void AskText(string title, string initial, Action<string> done)
    {
        var box = new TextBox { Text = initial, MinWidth = 240, MaxLength = 40, Header = title };
        var ok = new Button { Content = L.T("OK") };
        if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("AccentButtonStyle", out var st) && st is Style style) ok.Style = style;
        var panel = new StackPanel { Spacing = 8, Padding = new Thickness(4) };
        panel.Children.Add(box);
        panel.Children.Add(ok);
        Flyout? f = null;
        void Commit()
        {
            string t = SettingsValidator.CleanName(box.Text, 40);
            f?.Hide();
            if (t.Length > 0) done(t);
        }
        ok.Click += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == global::Windows.System.VirtualKey.Enter) { e.Handled = true; Commit(); } };
        WidgetActions.PanelPlacement = MenuPlacement;
        f = WidgetActions.ShowFlyout(panel, Root, new global::Windows.Foundation.Point(_lastPillWindow.X + _lastPillWindow.Width / 2, _lastPillWindow.Y));
        f.Opened += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
    }

    // ================================================================== perfis

    private MenuFlyoutSubItem ProfilesMenu()
    {
        var s = _settings.Current;
        var sub = new MenuFlyoutSubItem { Text = s.ActiveProfile.Length > 0 ? L.F("Profile: {0}", s.ActiveProfile) : L.T("Profiles"), Icon = new FontIcon { Glyph = "" } };
        foreach (var p in s.Profiles)
        {
            string name = p.Name;
            var it = new RadioMenuFlyoutItem { Text = name, GroupName = "profile", IsChecked = name == s.ActiveProfile };
            it.Click += (_, _) => SwitchProfile(name);
            sub.Items.Add(it);
        }
        if (sub.Items.Count > 0) sub.Items.Add(new MenuFlyoutSeparator());
        sub.Items.Add(Item(L.T("New profile (copy of this Dock)…"), "", () => AskText(L.T("Profile name"), L.T("Work"), name => _settings.Update(x =>
        {
            DockProfiles.EnsureInitialized(x, L.T("Main"));
            DockProfiles.Create(x, name);
        }))));
        if (s.Profiles.Count > 0)
        {
            string active = s.ActiveProfile;
            sub.Items.Add(Item(L.T("Rename this profile…"), "", () => AskText(L.T("Profile name"), active, name => _settings.Update(x => DockProfiles.Rename(x, active, name)))));
            if (s.Profiles.Count > 1)
                sub.Items.Add(Item(L.T("Delete this profile"), "", () => _settings.Update(x => DockProfiles.Delete(x, active))));
            var hint = new MenuFlyoutItem { Text = L.T("Tip: Ctrl + mouse wheel on the Dock switches profiles"), IsEnabled = false };
            sub.Items.Add(hint);
        }
        return sub;
    }

    internal void SwitchProfile(string name)
    {
        bool changed = false;
        _settings.Update(x => changed = DockProfiles.Switch(x, name));
        if (changed) { _log.LogInformation("Perfil do Dock: {Name}", name); RevealFor(TimeSpan.FromSeconds(1.5)); }
    }

    private void CycleProfile(int direction)
    {
        if (DockProfiles.Neighbor(_settings.Current, direction) is { } next) SwitchProfile(next);
    }

    // ================================================================== menu do app: recentes e navegadores

    private void AddJumpListItems(MenuFlyout menu, DockEntry entry)
    {
        int before = menu.Items.Count;
        string? exe = ExeOf(entry);
        string? aumid = entry.Windows.FirstOrDefault(w => !string.IsNullOrEmpty(w.Aumid))?.Aumid
                        ?? (AppIdentity.TryGetPackagedAumid(entry.LaunchPath, out var pk) ? pk : null)
                        ?? (entry.LaunchPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShellLink.Read(entry.LaunchPath)?.Aumid : null);

        // Navegadores: janela anônima e perfis.
        if (exe != null && JumpListRules.Browser(exe) is { } browser)
        {
            menu.Items.Add(Item(L.T(browser.PrivateLabel), "", () => BrowserLauncher.Launch(exe, browser, null, privateWindow: true, _log)));
            var profiles = BrowserLauncher.Profiles(browser);
            if (profiles.Count > 1)
            {
                var sub = new MenuFlyoutSubItem { Text = L.T("New window with profile"), Icon = new FontIcon { Glyph = "" } };
                foreach (var p in profiles)
                {
                    string dir = p.Directory;
                    sub.Items.Add(Item(p.Name, "", () => BrowserLauncher.Launch(exe, browser, dir, privateWindow: false, _log)));
                }
                menu.Items.Add(sub);
            }
        }

        // Recentes da Jump List do Windows.
        IReadOnlyList<string> recent;
        try { recent = JumpLists.Recent(aumid, exe, 10); }
        catch (Exception ex) { _log.LogInformation("Recentes: indisponível ({Error})", ex.GetType().Name); recent = []; }
        if (recent.Count > 0)
        {
            var sub = new MenuFlyoutSubItem { Text = L.T("Recent"), Icon = new FontIcon { Glyph = "" } };
            foreach (var path in recent)
            {
                string p = path;
                string name = Path.GetFileName(p.TrimEnd('\\'));
                var it = Item(name.Length > 0 ? name : p, "", () =>
                {
                    if (!string.IsNullOrEmpty(entry.LaunchPath) && (File.Exists(p) || Directory.Exists(p)) && _launcher.OpenWith(entry.LaunchPath, [p])) return;
                    WidgetActions.OpenFile(p);
                });
                ToolTipService.SetToolTip(it, p);
                sub.Items.Add(it);
            }
            menu.Items.Add(sub);
        }
        if (menu.Items.Count > before) menu.Items.Add(new MenuFlyoutSeparator());
    }

    private static string? ExeOf(DockEntry entry)
    {
        var fromWindow = entry.Windows.FirstOrDefault(w => !string.IsNullOrEmpty(w.ExePath))?.ExePath;
        if (fromWindow != null) return fromWindow;
        string path = entry.LaunchPath;
        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return path;
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && ShellLink.Read(path)?.TargetPath is { } t && t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return t;
        return null;
    }
}
