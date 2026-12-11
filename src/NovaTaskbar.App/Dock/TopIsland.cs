using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NovaTaskbar.App.Widgets;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.Interop;

namespace NovaTaskbar.App.Dock;

/// <summary>
/// Ilha no topo da tela (opcional): a mesma Ilha do Dock (relógio, música, foco, timer, avisos rápidos) numa pílula de
/// vidro centralizada na borda de cima do monitor do Dock. Ideia do PixelPerch (MIT); código próprio. Recebe os dados
/// do mesmo host dos widgets e anima por conta própria (o Dock pode estar escondido).
/// </summary>
internal sealed class TopIsland : IDisposable
{
    private readonly WidgetHost _host;
    private readonly GlassWindow _glass;
    private readonly WidgetView _view;
    private readonly DispatcherQueueTimer _timer;
    private DateTime _last = DateTime.Now;
    private const double Margin = 6;

    public TopIsland(WidgetHost host, double iconSize, double spacing, bool reduceMotion, bool dark)
    {
        _host = host;
        _view = host.Create(WidgetKind.Island, iconSize, spacing, reduceMotion);
        _glass = new GlassWindow();
        var grid = (Grid)_glass.Content;
        grid.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        grid.Children.Add(_view.Root);
        _view.Root.HorizontalAlignment = HorizontalAlignment.Center;
        _view.Root.VerticalAlignment = VerticalAlignment.Center;
        grid.PointerReleased += (_, e) =>
        {
            var p = e.GetCurrentPoint(_view.Root).Position;
            _view.OnClickAt(p.X, _view.Root, p);
        };
        grid.PointerWheelChanged += (_, e) => _view.OnWheel(e.GetCurrentPoint(grid).Properties.MouseWheelDelta);
        _host.AddExtra(_view);
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(33);
        _timer.Tick += (_, _) =>
        {
            var now = DateTime.Now;
            _view.Step((now - _last).TotalSeconds);
            _last = now;
        };
        _timer.Start();
    }

    /// <summary>Coloca a pílula no topo, centralizada no monitor (retângulo do monitor em pixels físicos).</summary>
    public void Place(NativeMethods.RECT monitor, double scale)
    {
        int w = (int)Math.Round((_view.Width + 24) * scale);
        int h = (int)Math.Round((_view.IconSize + 12) * scale);
        int x = monitor.Left + (monitor.Width - w) / 2;
        int y = monitor.Top + (int)Math.Round(Margin * scale);
        _glass.Place(new NativeMethods.RECT { Left = x, Top = y, Right = x + w, Bottom = y + h }, NativeMethods.HWND_TOPMOST);
        _glass.ShowGlass();
    }

    public GlassWindow Glass => _glass;

    public void SetTheme(bool dark) => ((Grid)_glass.Content).RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;

    public void Dispose()
    {
        _timer.Stop();
        _host.RemoveExtra(_view);
        _glass.Close();
    }
}
