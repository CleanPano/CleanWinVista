using Microsoft.UI.Dispatching;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Layout;
using NovaTaskbar.Core.Magnification;
using NovaTaskbar.Windows.Apps;
using NovaTaskbar.Windows.Interop;

namespace NovaTaskbar.App.Dock;

/// <summary>
/// Auto-ocultar: no modo Inteligente o Dock desliza para fora da tela quando qualquer janela de app está em primeiro
/// plano e volta quando o foco vai para a área de trabalho; no modo Auto-ocultar, sempre. Encostar o mouse na borda o traz de volta.
/// Um timer de 100 ms (GetForegroundWindow + GetCursorPos — custo desprezível) também reafirma o Dock na frente das janelas no rollover.
/// </summary>
public sealed partial class DockWindow
{
    private const int EdgeBandPx = 3;                                    // faixa da borda que revela o Dock
    private const int RevealSlackPx = 24;                                // folga ao redor da pílula antes de contar "saiu"
    private static readonly TimeSpan HideDelay = TimeSpan.FromMilliseconds(700);
    private readonly ForegroundWindow _foreground = new();
    private DispatcherQueueTimer? _visibilityTimer;
    private Spring _hide = new(0, 0.30, 1.0, 0.002);                     // 0 = visível, 1 = escondido
    private DateTime _pointerLeftUtc = DateTime.MinValue;
    private int _hideDx, _hideDy;                                        // deslocamento aplicado (px físicos)
    private bool _windowsHidden;
    private NativeMethods.RECT _work, _monitorRect;

    private void ApplyVisibilityMode(DockSettings s)
    {
        // O timer roda em todos os modos: mesmo em "Sempre visível" ele garante que o Dock volte para a frente no rollover.
        if (s.Behavior.Visibility == DockVisibility.AlwaysVisible) SetHidden(false);
        if (_visibilityTimer is null)
        {
            _visibilityTimer = DispatcherQueue.CreateTimer();
            _visibilityTimer.Interval = TimeSpan.FromMilliseconds(100);
            _visibilityTimer.Tick += (_, _) => VisibilityTick();
        }
        if (!_visibilityTimer.IsRunning) _visibilityTimer.Start();
        VisibilityTick();
    }

    private void VisibilityTick()
    {
        if (_closing || _geo is null) return;
        var fg = _foreground.Read();
        if (fg.IsFullscreen != _fgFullscreen) { _fgFullscreen = fg.IsFullscreen; EnsureRendering(); } // linha fina ↔ some de vez
        NativeMethods.GetCursorPos(out var pt);
        bool near = RevealGate(PointerNearDock(pt) && DockVisibilityRules.PointerMayReveal(fg, _hide.Target >= 0.5));
        IsolateTick();
        DynamicOpacityTick(fg);
        var now = DateTime.UtcNow;

        // Dock trazido pelo mouse por cima de um app que o faria sumir (tela cheia, maximizado, navegador…):
        // um clique fora do Dock e dos seus painéis o esconde na hora, sem espera nem animação.
        bool clicked = NewClick();
        if (clicked && _hide.Target < 0.5 && !_dragging && !_dropHover && !_pickerOpen
            && DockVisibilityRules.ShouldHide(_settings.Current.Behavior.Visibility, fg, false, false)
            && !NovaTaskbar.App.Widgets.OutsideClickDismiss.OverOwnWindow())
        {
            _pointerLeftUtc = DateTime.MinValue;
            SetHidden(true);
            _hide.Snap(1);
            EnsureRendering();
            return;
        }

        // Rollover: o Dock volta para a frente de todas as janelas — ao entrar e enquanto o cursor estiver nele,
        // sempre que outra janela (inclusive outra "sempre no topo") passar por cima.
        if (near && _hide.Target < 0.5 && (!_wasNear || (!_menuOpen && !_pickerOpen && CoveredByOtherWindow()))) BringToTop();
        _wasNear = near;
        if (near) _pointerLeftUtc = DateTime.MaxValue;
        else if (_pointerLeftUtc == DateTime.MaxValue) _pointerLeftUtc = now;

        PreviewTick(pt);
        bool busy = _menuOpen || _dragging || _dropHover || _pickerOpen || PointerOverPreviews(pt);
        var mode = _settings.Current.Behavior.Visibility;
        bool hide = DockVisibilityRules.ShouldHide(mode, fg, near, busy, mode == DockVisibility.DodgeWindows && ForegroundOverlapsDock());
        if (now < _urgentUntilUtc) hide = false; // app pedindo atenção: o Dock fica à vista por alguns segundos
        if (hide && _hide.Target < 0.5 && now - _pointerLeftUtc < TimeSpan.FromMilliseconds(_settings.Current.Behavior.HideDelayMs)) return; // acabou de sair do Dock: espera um pouco
        SetHidden(hide);
    }

    private bool _mouseWasDown, _wasNear;
    private bool _fgFullscreen;

    /// <summary>
    /// Linha fina (ideia do PixelPerch): escondido por janela maximizada, o Dock não sai de vez — fica um filete da pílula
    /// na borda, que mostra onde ele está. Em tela cheia (jogo, vídeo) some por completo.
    /// </summary>
    private bool ThinLineActive => NovaTaskbar.Core.Tools.ThinLineRules.ShowLine(_settings.Current.Behavior.ThinLine, _hide.Target >= 0.5, _fgFullscreen);

    /// <summary>
    /// Reafirma "sempre no topo": outro app (ex.: um gerenciador de janelas que reordena janelas, ou um app em
    /// tela cheia) pode deixar o Dock atrás das janelas. O vidro vai logo abaixo dos ícones.
    /// </summary>
    private void BringToTop()
    {
        const uint f = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE;
        NativeMethods.SetWindowPos(Hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0, f);
        NativeMethods.SetWindowPos(_glass.Hwnd, Hwnd, 0, 0, 0, 0, f | NativeMethods.SWP_NOOWNERZORDER);
        ForEachIslandGlass(h => NativeMethods.SetWindowPos(h, Hwnd, 0, 0, 0, 0, f | NativeMethods.SWP_NOOWNERZORDER));
    }

    /// <summary>
    /// Há alguma janela visível de outro processo acima do Dock na ordem Z, sobrepondo a pílula?
    /// Ignora janelas camufladas e as transparentes ao mouse (overlays), para não disputar o topo com elas.
    /// </summary>
    private bool CoveredByOtherWindow()
    {
        var pill = _lastPillWindow;
        int l = _window.Left + _hideDx + (int)(pill.X * _scale), t = _window.Top + _hideDy + (int)(pill.Y * _scale);
        int r = _window.Left + _hideDx + (int)(pill.Right * _scale), b = _window.Top + _hideDy + (int)(pill.Bottom * _scale);
        uint own = (uint)Environment.ProcessId;
        IntPtr h = Hwnd;
        for (int i = 0; i < 128; i++)
        {
            h = NativeMethods.GetWindow(h, 3 /* GW_HWNDPREV */);
            if (h == IntPtr.Zero) return false;
            if (!NativeMethods.IsWindowVisible(h)) continue;
            NativeMethods.GetWindowThreadProcessId(h, out uint pid);
            if (pid == own) continue;
            if ((NativeMethods.GetWindowLongPtr(h, NativeMethods.GWL_EXSTYLE).ToInt64() & 0x20 /* WS_EX_TRANSPARENT */) != 0) continue;
            if (NativeMethods.DwmGetWindowAttribute(h, NativeMethods.DWMWA_CLOAKED, out int c, sizeof(int)) == 0 && c != 0) continue;
            if (!NativeMethods.GetWindowRect(h, out var w)) continue;
            if (w.Left < r && w.Right > l && w.Top < b && w.Bottom > t) return true;
        }
        return false;
    }

    /// <summary>Um botão do mouse foi pressionado desde o último tick (inclui cliques mais curtos que os 100 ms do timer).</summary>
    private bool NewClick()
    {
        bool down = false, since = false;
        foreach (int vk in (ReadOnlySpan<int>)[0x01, 0x02, 0x04]) // esquerdo, direito, meio
        {
            short s = NativeMethods.GetAsyncKeyState(vk);
            down |= (s & 0x8000) != 0;
            since |= (s & 1) != 0;
        }
        bool click = !_mouseWasDown && (down || since);
        _mouseWasDown = down;
        return click;
    }

    private void SetHidden(bool hidden)
    {
        double target = hidden ? 1 : 0;
        if (_hide.Target == target) return;
        _hide.Target = target;
        if (!hidden) { ShowDockWindows(); BringToTop(); }
        if (_reduceMotion) _hide.Snap(target);
        EnsureRendering();
    }

    /// <summary>Visível: cursor sobre a pílula (com folga) ou magnificando. Escondido: cursor na faixa da borda, no trecho do Dock.</summary>
    private bool PointerNearDock(NativeMethods.POINT pt)
    {
        var pill = _lastPillWindow;
        int l = _window.Left + _hideDx + (int)(pill.X * _scale), t = _window.Top + _hideDy + (int)(pill.Y * _scale);
        int r = _window.Left + _hideDx + (int)(pill.Right * _scale), b = _window.Top + _hideDy + (int)(pill.Bottom * _scale);
        if (_hide.Target < 0.5)
            return _anim.IsHovering || (pt.X >= l - RevealSlackPx && pt.X <= r + RevealSlackPx && pt.Y >= t - RevealSlackPx && pt.Y <= b + RevealSlackPx);

        // Escondido: o trecho ao longo da borda é o da janela (pílula na posição de repouso).
        int wl = _window.Left, wt = _window.Top, wr = _window.Right, wb = _window.Bottom;
        return _orient.Edge switch
        {
            DockEdge.Top => pt.Y <= _work.Top + EdgeBandPx && pt.Y >= _monitorRect.Top && pt.X >= wl && pt.X <= wr,
            DockEdge.Left => pt.X <= _work.Left + EdgeBandPx && pt.X >= _monitorRect.Left && pt.Y >= wt && pt.Y <= wb,
            DockEdge.Right => pt.X >= _work.Right - 1 - EdgeBandPx && pt.X <= _monitorRect.Right && pt.Y >= wt && pt.Y <= wb,
            _ => pt.Y >= _work.Bottom - 1 - EdgeBandPx && pt.Y <= _monitorRect.Bottom && pt.X >= wl && pt.X <= wr,
        };
    }

    /// <summary>Avança a animação de esconder; move as duas janelas (Dock + vidro). Retorna true enquanto anima.</summary>
    private bool StepHide(double dt)
    {
        if (_geo is null) return false;
        _hide.Step(dt);
        double f = Math.Clamp(_hide.Value, 0, 1);
        // Distância: da pílula até sair da área de trabalho (altura da pílula + margem da borda + folga).
        double full = _geo.PillHeight + _settings.Current.Layout.ScreenMargin + 6;
        if (ThinLineActive) full = Math.Max(0, _geo.PillHeight + _settings.Current.Layout.ScreenMargin - NovaTaskbar.Core.Tools.ThinLineRules.Thickness);
        double dist = full * _scale * f;
        int d = (int)Math.Round(dist);
        var (dx, dy) = _orient.Edge switch
        {
            DockEdge.Top => (0, -d),
            DockEdge.Left => (-d, 0),
            DockEdge.Right => (d, 0),
            _ => (0, d),
        };
        if (dx != _hideDx || dy != _hideDy)
        {
            _hideDx = dx;
            _hideDy = dy;
            NativeMethods.SetWindowPos(Hwnd, IntPtr.Zero, _window.Left + dx, _window.Top + dy, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
        bool settled = _hide.IsSettled;
        if (settled && _hide.Target >= 1 && !_windowsHidden && !ThinLineActive) HideDockWindows(); // fora da tela: some de vez (sem fresta)
        if (ThinLineActive && _windowsHidden) ShowDockWindows(); // virou linha fina depois de sumir (saiu da tela cheia)
        return !settled;
    }

    /// <summary>Fora da tela: "camufla" as duas janelas no DWM (sem SW_HIDE, que o WinUI não tolera).</summary>
    private void HideDockWindows()
    {
        _windowsHidden = true;
        NativeMethods.Cloak(Hwnd, true);
        NativeMethods.Cloak(_glass.Hwnd, true);
        ForEachIslandGlass(h => NativeMethods.Cloak(h, true));
    }

    private void ShowDockWindows()
    {
        if (!_windowsHidden) return;
        _windowsHidden = false;
        NativeMethods.Cloak(Hwnd, false);
        NativeMethods.Cloak(_glass.Hwnd, false);
        ForEachIslandGlass(h => NativeMethods.Cloak(h, false));
    }
}
