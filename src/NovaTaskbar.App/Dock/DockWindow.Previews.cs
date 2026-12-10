using NovaTaskbar.Core.Apps;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Layout;
using NovaTaskbar.Windows.Apps;
using NovaTaskbar.Windows.Interop;

namespace NovaTaskbar.App.Dock;

/// <summary>
/// Lote C — miniaturas das janelas. Abrem ao parar o mouse ~0,45 s sobre um app aberto (ou pela ação de clique
/// "Mostrar miniaturas"); trocam na hora ao passar para outro app; fecham ~0,35 s depois que o cursor sai do Dock e das miniaturas.
/// Tudo decidido no timer de visibilidade (100 ms), sem trabalho extra em repouso.
/// </summary>
public sealed partial class DockWindow
{
    private static readonly TimeSpan PreviewHoverDelay = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan PreviewLeaveDelay = TimeSpan.FromMilliseconds(350);
    private readonly PreviewWindow _preview;
    private int _previewHoverIndex = -1;
    private DateTime _previewHoverSinceUtc;
    private DateTime _previewLeftUtc = DateTime.MaxValue;

    private PreviewWindow CreatePreviewWindow()
    {
        var p = new PreviewWindow();
        p.ActivateRequested = h => { ClosePreviews(); WindowActions.Activate(h); };
        p.CloseRequested = h => WindowActions.Close(h); // a lista se atualiza sozinha quando a janela some
        return p;
    }

    private bool PreviewsOpen => _preview.IsOpen;

    private static bool Inside(NativeMethods.RECT r, NativeMethods.POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;

    /// <summary>Cursor sobre as miniaturas (mantém o Dock à vista e as miniaturas abertas).</summary>
    private bool PointerOverPreviews(NativeMethods.POINT pt) => _preview.IsOpen && Inside(_preview.ScreenRect, pt);

    private void PreviewTick(NativeMethods.POINT pt)
    {
        var now = DateTime.UtcNow;
        if (_closing || _dragging || _menuOpen || _hide.Target >= 0.5) { if (_preview.IsOpen) ClosePreviews(); _previewHoverIndex = -1; return; }

        if (PointerOverPreviews(pt))
        {
            _previewLeftUtc = DateTime.MaxValue;
            RefreshPreviewsIfChanged();
            return;
        }

        int i = _hoverIndex;
        var v = i >= 0 && i < _items.Count ? _items[i] : null;
        bool candidate = v?.Entry is { IsRunning: true } && !v.Removing && v.Widget is null;
        if (candidate)
        {
            _previewLeftUtc = DateTime.MaxValue;
            if (i != _previewHoverIndex) { _previewHoverIndex = i; _previewHoverSinceUtc = now; }
            if (_preview.IsOpen && _preview.OwnerKey != v!.Key) OpenPreviews(v!);               // já abertas: troca na hora
            else if (!_preview.IsOpen && _settings.Current.Behavior.PreviewOnHover && now - _previewHoverSinceUtc >= PreviewHoverDelay) OpenPreviews(v!);
            else RefreshPreviewsIfChanged();
            return;
        }

        _previewHoverIndex = -1;
        if (!_preview.IsOpen) return;
        if (_previewLeftUtc == DateTime.MaxValue) _previewLeftUtc = now;
        else if (now - _previewLeftUtc >= PreviewLeaveDelay) ClosePreviews();
    }

    private void RefreshPreviewsIfChanged()
    {
        if (!_preview.IsOpen) return;
        var v = _items.FirstOrDefault(x => x.Key == _preview.OwnerKey && !x.Removing);
        if (v?.Entry is not { IsRunning: true } entry) { ClosePreviews(); return; }
        if (PreviewWindow.SignatureOf(entry.Windows) != _preview.Signature) OpenPreviews(v);
    }

    private void OpenPreviews(ItemView v)
    {
        if (v.Entry is not { IsRunning: true } entry || _geo is null) return;
        var b = _settings.Current.Behavior;
        double size = _p.BaseIconSize;
        double top = _geo.PillTop - _geo.MaxIconOverflow * 0.5;
        var canon = new RectD(v.LastCenter - size / 2, top, size, _geo.PillTop + _geo.PillHeight - top);
        var r = _orient.ToWindow(canon);
        int ox = _window.Left + _hideDx, oy = _window.Top + _hideDy;
        var anchor = ((int)(ox + r.X * _scale), (int)(oy + r.Y * _scale), (int)(ox + r.Right * _scale), (int)(oy + r.Bottom * _scale));
        _preview.Open(v.Key, entry.Windows.ToList(), v.Image?.Source, _settings.Current.Layout.Edge, anchor, _work, _scale, b.PreviewScale, _dark);
        _previewLeftUtc = DateTime.MaxValue;
        EnsureRendering(); // esconde o rótulo
    }

    private void ClosePreviews()
    {
        if (!_preview.IsOpen) return;
        _preview.ClosePreviews();
        EnsureRendering();
    }
}
