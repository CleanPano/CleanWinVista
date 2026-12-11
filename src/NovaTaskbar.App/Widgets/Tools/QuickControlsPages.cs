using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NovaTaskbar.Core.Localization;
using NovaTaskbar.Core.Tools;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace NovaTaskbar.App.Widgets;

/// <summary>
/// Páginas dos atalhos rápidos (ideia do PixelPerch, MIT; código próprio): redes Wi-Fi, aparelhos Bluetooth pareados,
/// acessibilidade e projetar/transmitir. Cada página tem "‹ Voltar" e fica dentro do mesmo painel.
/// </summary>
internal sealed partial class QuickTogglesWidget
{
    private StackPanel? _pageHost;
    private Action<StackPanel>? _mainPage;

    private void Go(string title, Action<StackPanel> page)
    {
        if (_pageHost is not { } host) return;
        host.Children.Clear();
        var back = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new FontIcon { Glyph = "", FontSize = 12 }, new TextBlock { Text = title } } }, Padding = new Thickness(8, 4, 10, 5) };
        back.Click += (_, _) => { host.Children.Clear(); _mainPage?.Invoke(host); };
        host.Children.Add(back);
        page(host);
    }

    // ---------------------------------------------------------------- Wi-Fi

    private static async Task<string> Netsh(params string[] args)
    {
        // O netsh escreve na página de código OEM do console (850 no Brasil), não em UTF-8.
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var oem = System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = oem };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi);
            if (p is null) return "";
            var text = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            return p.ExitCode == 0 ? text : "";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return ""; }
    }

    private void WifiPage(StackPanel host)
    {
        var list = new StackPanel { Spacing = 2 };
        var status = Hint(L.T("Looking for networks…"));
        host.Children.Add(status);
        host.Children.Add(Scroll(list, 280));
        host.Children.Add(Row(
            Btn(L.T("Refresh"), () => _ = Fill(), ""),
            Btn(L.T("Wi-Fi settings"), () => WidgetActions.OpenWindowsUri("ms-settings:network-wifi"), "")));
        async Task Fill()
        {
            status.Text = L.T("Looking for networks…");
            var current = WifiParse.Connected(await Netsh("wlan", "show", "interfaces"));
            var nets = WifiParse.Networks(await Netsh("wlan", "show", "networks", "mode=bssid"));
            list.Children.Clear();
            status.Text = nets.Count == 0 ? L.T("No networks found (is Wi-Fi on?).") : current is null ? L.T("Not connected.") : L.F("Connected to {0}", current);
            foreach (var n in nets)
            {
                bool on = n.Ssid == current;
                string bars = n.Signal switch { >= 75 => "", >= 50 => "", >= 25 => "", _ => "" };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                row.Children.Add(new FontIcon { Glyph = bars, FontSize = 14 });
                row.Children.Add(new TextBlock { Text = n.Ssid + (on ? " · " + L.T("connected") : ""), FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal });
                if (n.Secured) row.Children.Add(new FontIcon { Glyph = "", FontSize = 11, Opacity = 0.6 });
                var b = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, IsEnabled = !on };
                var ssid = n.Ssid;
                b.Click += async (_, _) =>
                {
                    status.Text = L.F("Connecting to {0}…", ssid);
                    // Só redes já salvas conectam direto; rede nova pede a senha no painel do Windows.
                    if ((await Netsh("wlan", "connect", "name=" + ssid)).Length == 0) WidgetActions.OpenWindowsUri("ms-availablenetworks:");
                    await Task.Delay(2500);
                    await Fill();
                };
                list.Children.Add(b);
            }
        }
        _ = Fill();
    }

    // ---------------------------------------------------------------- Bluetooth

    private void BluetoothPage(StackPanel host)
    {
        var list = new StackPanel { Spacing = 2 };
        host.Children.Add(Scroll(list, 280));
        host.Children.Add(Row(Btn(L.T("Bluetooth settings"), () => WidgetActions.OpenWindowsUri("ms-settings:bluetooth"), "")));
        _ = Fill();
        async Task Fill()
        {
            try
            {
                string[] props = ["System.Devices.Aep.IsConnected"];
                var classic = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), props);
                var le = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), props);
                var all = classic.Concat(le).Where(d => !string.IsNullOrWhiteSpace(d.Name)).GroupBy(d => d.Name).Select(g => g.First())
                    .Select(d => (d.Name, Connected: d.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var c) && c is true))
                    .OrderByDescending(d => d.Connected).ThenBy(d => d.Name).ToList();
                if (all.Count == 0) list.Children.Add(Hint(L.T("No paired devices.")));
                foreach (var (name, connected) in all)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Padding = new Thickness(6, 4, 6, 4) };
                    row.Children.Add(new FontIcon { Glyph = "", FontSize = 14, Opacity = connected ? 1 : 0.45 });
                    row.Children.Add(new TextBlock { Text = name, Opacity = connected ? 1 : 0.7 });
                    if (connected) row.Children.Add(new TextBlock { Text = L.T("connected"), FontSize = 12, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center });
                    list.Children.Add(row);
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
                list.Children.Add(Hint(L.T("Bluetooth unavailable on this PC.")));
            }
        }
    }

    // ---------------------------------------------------------------- acessibilidade e projetar

    private static void Run(string exe, string? args = null)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe)) { UseShellExecute = true };
            if (args != null) psi.Arguments = args;
            Process.Start(psi)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private void AccessibilityPage(StackPanel host)
    {
        host.Children.Add(Row(Btn(L.T("Magnifier"), () => Run("magnify.exe"), ""), Btn(L.T("Narrator"), () => Run("narrator.exe"), "")));
        host.Children.Add(Row(Btn(L.T("On-screen keyboard"), () => Run("osk.exe"), ""), Btn(L.T("High contrast"), () => WidgetActions.OpenWindowsUri("ms-settings:easeofaccess-highcontrast"), "")));
        host.Children.Add(Row(Btn(L.T("Text size"), () => WidgetActions.OpenWindowsUri("ms-settings:easeofaccess-display"), ""), Btn(L.T("Color filters"), () => WidgetActions.OpenWindowsUri("ms-settings:easeofaccess-colorfilter"), "")));
    }

    private void ProjectPage(StackPanel host)
    {
        host.Children.Add(Hint(L.T("Choose how to use a second screen.")));
        host.Children.Add(Row(Btn(L.T("PC screen only"), () => Run("DisplaySwitch.exe", "/internal"), ""), Btn(L.T("Duplicate"), () => Run("DisplaySwitch.exe", "/clone"), "")));
        host.Children.Add(Row(Btn(L.T("Extend"), () => Run("DisplaySwitch.exe", "/extend"), ""), Btn(L.T("Second screen only"), () => Run("DisplaySwitch.exe", "/external"), "")));
        host.Children.Add(Row(Btn(L.T("Cast to a device"), () => WidgetActions.OpenWindowsUri("ms-settings-connectabledevices:devicediscovery"), "")));
    }
}
