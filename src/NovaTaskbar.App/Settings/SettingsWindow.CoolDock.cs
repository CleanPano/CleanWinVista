using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NovaTaskbar.App.Services;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Localization;

namespace NovaTaskbar.App.Settings;

/// <summary>
/// Cartão das ideias do CoolDock (montado no código para ser conferido pelo compilador): esconder de capturas, Dock em
/// todos os monitores, perfis, exportar/importar e cópias com data, diagnóstico, mais limites de IA e assistentes (MCP).
/// </summary>
public sealed partial class SettingsWindow
{
    private StackPanel? _profilesRow, _backupsRow;
    private bool _buildingCard;

    private static TextBlock Section(string text, bool first = false) => new()
    {
        Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, first ? 0 : 12, 0, 6),
    };

    private static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap };

    private ToggleSwitch Toggle(string header, Func<DockSettings, bool> get, Action<DockSettings, bool> set)
    {
        var t = new ToggleSwitch { Header = header, IsOn = get(_settings.Current) };
        t.Toggled += (_, _) => { if (!_buildingCard && get(_settings.Current) != t.IsOn) _settings.Update(s => set(s, t.IsOn)); };
        return t;
    }

    private static Button Btn(string text, Action click)
    {
        var b = new Button { Content = text };
        b.Click += (_, _) => click();
        return b;
    }

    private static StackPanel Row(params UIElement[] items)
    {
        var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var i in items) r.Children.Add(i);
        return r;
    }

    private void BuildCoolDockCard()
    {
        _buildingCard = true;
        var c = CoolDockCard;
        c.Children.Clear();

        c.Children.Add(Section(L.T("Screen sharing and monitors"), first: true));
        c.Children.Add(Toggle(L.T("Hide the Dock in screenshots, recordings and screen sharing"), s => s.Behavior.HideFromCapture, (s, v) => s.Behavior.HideFromCapture = v));
        c.Children.Add(Hint(L.T("Teams, Zoom, OBS and Print Screen won't show the Dock or its panels. You still see it.")));
        c.Children.Add(Toggle(L.T("A Dock on every monitor (apps only; widgets stay on the main Dock)"), s => s.Behavior.AllMonitors, (s, v) => s.Behavior.AllMonitors = v));

        c.Children.Add(Section(L.T("Dock profiles")));
        c.Children.Add(Hint(L.T("Each profile keeps its own pinned apps, folders and widgets (e.g. Work, Gaming). Switch from the Dock menu or with Ctrl + mouse wheel on the Dock.")));
        _profilesRow = new StackPanel { Spacing = 6 };
        c.Children.Add(_profilesRow);
        RenderProfiles();

        c.Children.Add(Section(L.T("Backup")));
        c.Children.Add(Hint(L.T("A dated copy is saved automatically every 6 hours (the last 15 are kept). Importing or restoring saves a copy of the current settings first.")));
        var status = Hint("");
        c.Children.Add(Row(Btn(L.T("Export settings…"), () => _ = ExportSettingsAsync(status)), Btn(L.T("Import settings…"), () => _ = ImportSettingsAsync(status))));
        _backupsRow = new StackPanel { Spacing = 6 };
        c.Children.Add(_backupsRow);
        c.Children.Add(status);
        RenderBackups(status);

        c.Children.Add(Section(L.T("Diagnostics")));
        c.Children.Add(Hint(L.T("Creates a .zip in Downloads with the logs, the settings and a system summary, to attach to a bug report. Your user name, keys and widget data are left out. Nothing is uploaded.")));
        var diagMsg = Hint("");
        c.Children.Add(Row(Btn(L.T("Export diagnostics"), () => ExportDiagnostics(diagMsg))));
        c.Children.Add(diagMsg);

        BuildAiExtras(c);
        BuildAssistant(c);
        _buildingCard = false;
    }

    // ---------------------------------------------------------------- perfis

    private void RenderProfiles()
    {
        if (_profilesRow is null) return;
        _profilesRow.Children.Clear();
        var s = _settings.Current;
        if (s.Profiles.Count > 0)
        {
            var combo = new ComboBox { Header = L.T("Active profile"), ItemsSource = s.Profiles.Select(p => p.Name).ToList(), SelectedItem = s.ActiveProfile, MinWidth = 220 };
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is string name && name != _settings.Current.ActiveProfile)
                    _settings.Update(x => DockProfiles.Switch(x, name));
            };
            _profilesRow.Children.Add(combo);
        }
        var name = new TextBox { PlaceholderText = L.T("New profile name"), MaxLength = 40, MinWidth = 200 };
        var add = Btn(L.T("New profile (copy of this Dock)"), () =>
        {
            string n = SettingsValidator.CleanName(name.Text, 40);
            if (n.Length == 0) return;
            _settings.Update(x => { DockProfiles.EnsureInitialized(x, L.T("Main")); DockProfiles.Create(x, n); });
            RenderProfiles();
        });
        _profilesRow.Children.Add(Row(name, add));
        if (s.Profiles.Count > 1)
        {
            string active = s.ActiveProfile;
            _profilesRow.Children.Add(Btn(L.F("Delete profile “{0}”", active), () => { _settings.Update(x => DockProfiles.Delete(x, active)); RenderProfiles(); }));
        }
    }

    // ---------------------------------------------------------------- cópias, exportar, importar

    private void RenderBackups(TextBlock status)
    {
        if (_backupsRow is null) return;
        _backupsRow.Children.Clear();
        var list = _settings.Store.ListBackups();
        if (list.Count == 0) { _backupsRow.Children.Add(Hint(L.T("No dated copies yet."))); return; }
        var combo = new ComboBox
        {
            Header = L.T("Restore a copy"), MinWidth = 260,
            ItemsSource = list.Select(b => b.Time.ToString("g", System.Globalization.CultureInfo.CurrentCulture)).ToList(), SelectedIndex = 0,
        };
        var preview = Hint("");
        var restore = new Button { Content = L.T("Restore") };
        bool armed = false;
        void Preview()
        {
            armed = false;
            restore.Content = L.T("Restore");
            int i = Math.Max(0, combo.SelectedIndex);
            if (i >= list.Count) return;
            if (SettingsStore.TryReadFile(list[i].Path, out var parsed, out _) && parsed is not null)
            {
                var sum = SettingsStore.Summarize(parsed);
                preview.Text = L.F("{0} apps · {1} folders · {2} widgets on", sum.Apps, sum.Folders, sum.Widgets)
                    + (sum.Profiles.Count > 0 ? " · " + L.F("profiles: {0}", string.Join(", ", sum.Profiles)) : "");
            }
            else preview.Text = L.T("This copy can't be read.");
        }
        combo.SelectionChanged += (_, _) => Preview();
        restore.Click += (_, _) =>
        {
            int i = Math.Max(0, combo.SelectedIndex);
            if (i >= list.Count) return;
            if (!armed) { armed = true; restore.Content = L.T("Click again to restore"); return; }
            if (SettingsStore.TryReadFile(list[i].Path, out var parsed, out _) && parsed is not null)
            {
                _settings.Replace(parsed);
                status.Text = L.T("Restored. The previous settings were saved as a new copy.");
                RenderAll(status);
            }
            else status.Text = L.T("This copy can't be read.");
        };
        _backupsRow.Children.Add(Row(combo, restore));
        _backupsRow.Children.Add(preview);
        Preview();
    }

    private void RenderAll(TextBlock status)
    {
        RenderProfiles();
        RenderBackups(status);
        ViewModel.Reload();
    }

    private async Task ExportSettingsAsync(TextBlock status)
    {
        try
        {
            var picker = new global::Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"CleanWinVista-settings-{DateTime.Now:yyyyMMdd}" };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
            picker.FileTypeChoices.Add("JSON", [".json"]);
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            SettingsStore.Export(_settings.Current, file.Path);
            status.Text = L.T("Settings exported.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { status.Text = L.T("Could not save the file."); }
    }

    private async Task ImportSettingsAsync(TextBlock status)
    {
        try
        {
            var picker = new global::Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, Hwnd);
            picker.FileTypeFilter.Add(".json");
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            if (!SettingsStore.TryReadFile(file.Path, out var parsed, out var issues) || parsed is null)
            {
                status.Text = L.T("This file is not a valid CleanWinVista settings file.") + (issues.Count > 0 ? " (" + issues[0] + ")" : "");
                return;
            }
            _settings.Replace(parsed);
            status.Text = L.T("Settings imported. The previous settings were saved as a dated copy.");
            RenderAll(status);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { status.Text = L.T("Could not read the file."); }
    }

    private void ExportDiagnostics(TextBlock msg)
    {
        try
        {
            var paths = ViewModel.Services?.GetService<AppPaths>() ?? new AppPaths();
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            string zip = Diagnostics.Export(paths, downloads);
            msg.Text = L.F("Saved: {0}", Path.GetFileName(zip));
            NovaTaskbar.App.Widgets.WidgetActions.Reveal(zip);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { msg.Text = L.T("Could not create the file."); }
    }

    // ---------------------------------------------------------------- mais limites de IA

    private void BuildAiExtras(StackPanel c)
    {
        c.Children.Add(Section(L.T("More AI limits (beta)")));
        c.Children.Add(Hint(L.T("Extra rings in the AI limits widget. These use unofficial endpoints and may stop working at any time.")));
        c.Children.Add(Toggle(L.T("Gemini CLI (reads the sign-in saved in ~/.gemini; open gemini to renew it)"), s => s.Widgets.AiGemini, (s, v) => s.Widgets.AiGemini = v));
        c.Children.Add(Toggle(L.T("GitHub Copilot (monthly premium requests)"), s => s.Widgets.AiCopilot, (s, v) => s.Widgets.AiCopilot = v));
        var secrets = ViewModel.Services?.GetService<SecretStore>();
        if (secrets is null) return;
        var token = new PasswordBox { Header = L.T("GitHub token for Copilot (saved encrypted on this PC)"), PlaceholderText = secrets.Has("ai:copilot") ? L.T("Saved ✓ — type to replace") : "gho_… / ghu_…", MinWidth = 280 };
        var save = Btn(L.T("Save"), () =>
        {
            secrets.Set("ai:copilot", token.Password.Trim().Length > 0 ? token.Password.Trim() : null);
            token.Password = "";
            token.PlaceholderText = secrets.Has("ai:copilot") ? L.T("Saved ✓ — type to replace") : "gho_… / ghu_…";
        });
        c.Children.Add(Row(token, save));
        c.Children.Add(Hint(L.T("Tip: the token GitHub CLI uses works (run “gh auth token”). Leave empty and press Save to delete it.")));
    }

    // ---------------------------------------------------------------- assistentes (MCP)

    private void BuildAssistant(StackPanel c)
    {
        c.Children.Add(Section(L.T("AI assistants (MCP)")));
        c.Children.Add(Hint(L.T("Lets Claude Code, Codex and other MCP clients on this PC read your Dock and, if you allow, change it (pin apps, turn widgets on or off, switch profiles, change the look). Only this Windows account can connect. Off by default.")));
        c.Children.Add(Toggle(L.T("Allow AI assistants to connect"), s => s.Assistant.Enabled, (s, v) => s.Assistant.Enabled = v));
        c.Children.Add(Toggle(L.T("Allow changes (off = read only)"), s => s.Assistant.AllowChanges, (s, v) => s.Assistant.AllowChanges = v));
        string exe = Environment.ProcessPath ?? "NovaTaskbar.exe";
        string command = $"claude mcp add cleanwinvista -- \"{exe}\" --mcp";
        var box = new TextBox { Text = command, IsReadOnly = true, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var copied = Hint("");
        var copy = Btn(L.T("Copy command"), () =>
        {
            var pkg = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
            pkg.SetText(command);
            global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
            copied.Text = L.T("Copied ✓");
        });
        c.Children.Add(Hint(L.T("Claude Code: run this once in a terminal. Other clients: use the same program with the argument --mcp.")));
        c.Children.Add(box);
        c.Children.Add(Row(copy, copied));
    }

    /// <summary>Mudanças vindas do Dock (trocar perfil pelo menu, assistente…) atualizam a lista de perfis.</summary>
    private string _profilesSig = "";

    private void RefreshCoolDockCard()
    {
        if (_buildingCard || _profilesRow is null) return;
        var s = _settings.Current;
        string sig = s.ActiveProfile + "|" + string.Join("|", s.Profiles.Select(p => p.Name));
        if (sig == _profilesSig) return;
        _profilesSig = sig;
        RenderProfiles();
    }
}
