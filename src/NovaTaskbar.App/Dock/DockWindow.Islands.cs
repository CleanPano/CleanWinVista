using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Layout;
using NovaTaskbar.Core.Magnification;
using NovaTaskbar.Core.Widgets;
using NovaTaskbar.Windows.Agents;
using NovaTaskbar.Windows.Interop;
using Windows.UI;

namespace NovaTaskbar.App.Dock;

/// <summary>
/// Ideias do Spaces Dock (github.com/baranskyi/omarchy-spaces-dock, MIT; implementação própria):
/// ilhas (uma pílula de vidro por família de widgets, apps sempre no centro), widgets dos dois lados e
/// selos de agentes de IA no ícone do terminal.
/// </summary>
public sealed partial class DockWindow
{
    private readonly List<GlassWindow> _islandGlass = new();
    private readonly List<Border> _islandTint = new();
    private readonly List<RectD> _segments = new();
    private bool _islandsOn;
    private List<ItemView>? _dragIsland;   // widgets da ilha arrastada (modo Ilhas)
    private string _regionKey = "";
    private double _gapWeight = 0.6;
    private (GlassMaterial Material, Color? Tint, double TintOpacity, double Luminosity, bool Border, bool Square) _glassCfg;

    // ---------------- itens

    private static bool IsSpacerKey(string key) => key.StartsWith("gap:", StringComparison.Ordinal) || key.StartsWith("bal:", StringComparison.Ordinal);

    private bool IslandsActive(DockSettings s) => s.Mode == DockMode.Extended && !IsVertical(s.Layout.Edge) && s.Widgets.Islands;

    /// <summary>Acrescenta os widgets dos dois lados dos apps (com espaços entre ilhas e espaçadores de centro).</summary>
    private void AddWidgetItems(DockSettings s, List<(string Key, NovaTaskbar.Core.Apps.DockEntry? Entry, WidgetKind? Widget)> desired)
    {
        _islandsOn = IslandsActive(s);
        _gapWeight = DockIslands.GapWeight(s.Layout.IconSize, s.Layout.IconSpacing, s.Layout.Padding);
        if (s.Mode != DockMode.Extended || IsVertical(s.Layout.Edge)) return; // widgets são horizontais; no Dock vertical ficam ocultos

        var enabled = s.Widgets.Items.Where(w => w.Enabled && _widgets.IsShown(w.Kind)).ToList();
        if (enabled.Count == 0) return;
        string size = $"{s.Layout.IconSize}:{s.Layout.IconSpacing}:{s.Widgets.ClockSeconds}:{s.Widgets.PlayerControls}:{s.Widgets.StatCount}:{s.Widgets.AiCount}";
        var byKind = enabled.ToDictionary(w => w.Kind);
        string Key(WidgetKind k) => $"w:{k}:{byKind[k].Style}:{_widgets.Variant(k)}:{size}";
        bool hasApps = desired.Count > 0;
        var (left, right) = DockIslands.Plan(enabled.Select(w => (w.Kind, w.Side)), _islandsOn);

        var head = new List<(string, NovaTaskbar.Core.Apps.DockEntry?, WidgetKind?)>();
        if (_islandsOn) head.Add(("bal:L", null, null));
        int g = 0;
        foreach (var t in left)
        {
            if (t.IsGap) head.Add(($"gap:l{g++}", null, null));
            else head.Add((Key(t.Widget!.Value), null, t.Widget));
        }
        if (left.Count > 0 && hasApps) head.Add((_islandsOn ? "gap:L" : "sep-wl", null, null));
        desired.InsertRange(0, head);

        if (right.Count > 0 && hasApps) desired.Add((_islandsOn ? "gap:R" : "sep-w", null, null));
        g = 0;
        foreach (var t in right)
        {
            if (t.IsGap) desired.Add(($"gap:r{g++}", null, null));
            else desired.Add((Key(t.Widget!.Value), null, t.Widget));
        }
        if (_islandsOn) desired.Add(("bal:R", null, null));
    }

    /// <summary>Faixa dos apps na lista: [Start, End), com o índice do separador fixados|abertos (ou End).</summary>
    private (int Start, int Sep, int End) AppRange()
    {
        int start = -1, end = -1, sep = -1;
        for (int i = 0; i < _items.Count; i++)
        {
            var v = _items[i];
            if (v.Entry is null && v.Key != "sep") continue;
            if (start < 0) start = i;
            end = i + 1;
            if (v.Key == "sep") sep = i;
        }
        if (start < 0)
        {
            // Sem apps: o "meio" fica logo depois dos widgets da esquerda.
            int b = _items.FindIndex(v => v.Key is "gap:L" or "sep-wl");
            start = end = b >= 0 ? b + 1 : _items.FindLastIndex(v => v.Key == "bal:L") + 1;
            int r = _items.FindIndex(v => v.Key is "gap:R" or "sep-w");
            if (b < 0 && r >= 0) start = end = r;
        }
        return (start, sep >= 0 ? sep : end, end);
    }

    /// <summary>Peso dos separadores/espaços na régua do motor.</summary>
    private double SpacerWeight(ItemView v) =>
        v.Key.StartsWith("gap:", StringComparison.Ordinal) ? _gapWeight
        : v.Key.StartsWith("bal:", StringComparison.Ordinal) ? 0
        : DockGeometry.SeparatorWeight;

    /// <summary>Espaçadores das pontas: o lado mais curto ganha a diferença, e os apps ficam no centro da tela.</summary>
    private void BalanceSpecs(int count)
    {
        if (!_islandsOn) return;
        int balL = -1, balR = -1;
        for (int i = 0; i < count; i++)
        {
            if (_items[i].Key == "bal:L") balL = i;
            else if (_items[i].Key == "bal:R") balR = i;
        }
        if (balL < 0 || balR < 0) return;
        if (!_settings.Current.Widgets.CenterApps)
        {
            // Padrão: o conjunto inteiro fica no centro (espaçadores zerados).
            _specs[balL] = DockItemSpec.Separator(0);
            _specs[balR] = DockItemSpec.Separator(0);
            return;
        }
        var (a0, _, aEnd) = AppRange();
        double left = 0, right = 0;
        for (int i = balL + 1; i < Math.Min(a0, count); i++) left += _specs[i].Weight;
        for (int i = Math.Max(aEnd, 0); i < balR; i++) right += _specs[i].Weight;
        var (padL, padR) = DockIslands.Balance(left, right);
        _specs[balL] = DockItemSpec.Separator(padL);
        _specs[balR] = DockItemSpec.Separator(padR);
    }

    /// <summary>Capacidade extra da janela no modo Ilhas (espaços + espaçador de centro, no pior caso).</summary>
    private double IslandsExtraSlots()
    {
        if (!_islandsOn) return 0;
        var (a0, _, aEnd) = AppRange();
        double left = 0, right = 0, gaps = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            var v = _items[i];
            if (v.Key.StartsWith("gap:", StringComparison.Ordinal)) { gaps++; continue; }
            if (!v.IsWidget) continue;
            if (i < a0) left += v.Slots; else if (i >= aEnd) right += v.Slots;
        }
        return Math.Abs(left - right) + gaps * _gapWeight + 1;
    }

    // ---------------- pílulas

    /// <summary>Calcula uma pílula por ilha (espaços e espaçadores separam). false = modo normal (pílula única).</summary>
    private bool ComputeSegments(int count)
    {
        _segments.Clear();
        if (!_islandsOn) return false;
        double l = double.MaxValue, r = double.MinValue;
        double slot = _p.BaseIconSize + _p.Spacing;
        void Close()
        {
            if (l < r) _segments.Add(new RectD(l - _geo.Padding, _geo.PillTop, r - l + 2 * _geo.Padding, _geo.PillHeight));
            l = double.MaxValue; r = double.MinValue;
        }
        for (int i = 0; i < count; i++)
        {
            var v = _items[i];
            if (IsSpacerKey(v.Key)) { Close(); continue; }
            if (IsDragged(v)) continue; // a ilha arrastada flutua fora das outras (pílula própria abaixo)
            double presence = Math.Clamp(v.Presence.Value, 0, 1);
            if (presence < 0.02) continue;
            double center = _origin + _frames[i].Center + v.Offset.Value;
            double half = v.IsWidget ? v.Widget!.Width * presence / 2
                : v.Entry != null ? _p.BaseIconSize * Math.Max(1, _frames[i].Scale) * presence / 2
                : DockGeometry.SeparatorWeight * slot * presence / 2;
            l = Math.Min(l, center - half);
            r = Math.Max(r, center + half);
        }
        Close();
        if (_dragging && _dragItem != null)
        {
            // Pílula da ilha que está sendo arrastada, acompanhando o cursor.
            for (int i = 0; i < count; i++)
            {
                var v = _items[i];
                if (!IsDragged(v) || !v.IsWidget) continue;
                double half = v.Widget!.Width * Math.Clamp(v.Presence.Value, 0, 1) / 2;
                l = Math.Min(l, v.LastCenter - half);
                r = Math.Max(r, v.LastCenter + half);
            }
            Close();
        }
        return _segments.Count > 0;
    }

    private static RectD Union(IReadOnlyList<RectD> rects)
    {
        double l = rects.Min(x => x.X), t = rects.Min(x => x.Y), r = rects.Max(x => x.Right), b = rects.Max(x => x.Bottom);
        return new RectD(l, t, r - l, b - t);
    }

    /// <summary>Desenha as pílulas das ilhas: a 1ª usa o vidro/pílula principal; as demais, vidros extras.</summary>
    private void PlaceSegments()
    {
        bool tint = _effectiveMaterial == GlassMaterial.Tint;
        for (int k = 0; k < _segments.Count; k++)
        {
            var seg = _segments[k];
            if (tint)
            {
                var border = k == 0 ? TintPill : TintBorder(k - 1);
                Canvas.SetTop(border, 0);
                Place(border, seg, sized: true);
                border.Visibility = Visibility.Visible;
            }
            else
            {
                var glass = k == 0 ? _glass : Glass(k - 1);
                glass.Place(ToScreen(_orient.ToWindow(seg)), Hwnd);
                if (k > 0 && _glass.IsVisible && !glass.IsVisible) glass.ShowGlass();
            }
        }
        HideExtraSegments(_segments.Count - 1);
    }

    /// <summary>Esconde os vidros/pílulas extras a partir de <paramref name="from"/>.</summary>
    private void HideExtraSegments(int from = 0)
    {
        for (int k = Math.Max(0, from); k < _islandGlass.Count; k++) _islandGlass[k].HideGlass();
        for (int k = Math.Max(0, from); k < _islandTint.Count; k++) _islandTint[k].Visibility = Visibility.Collapsed;
        if (_effectiveMaterial != GlassMaterial.Tint) foreach (var b in _islandTint) b.Visibility = Visibility.Collapsed;
        if (_effectiveMaterial == GlassMaterial.Tint) foreach (var g in _islandGlass) g.HideGlass();
    }

    private NativeMethods.RECT ToScreen(RectD pill) => new()
    {
        Left = _window.Left + _hideDx + (int)Math.Round(pill.X * _scale),
        Top = _window.Top + _hideDy + (int)Math.Round(pill.Y * _scale),
        Right = _window.Left + _hideDx + (int)Math.Round(pill.Right * _scale),
        Bottom = _window.Top + _hideDy + (int)Math.Round(pill.Bottom * _scale),
    };

    private GlassWindow Glass(int index)
    {
        while (_islandGlass.Count <= index)
        {
            var g = new GlassWindow();
            ConfigureGlass(g);
            _islandGlass.Add(g);
        }
        return _islandGlass[index];
    }

    private Border TintBorder(int index)
    {
        while (_islandTint.Count <= index)
        {
            var b = new Border { BorderThickness = new Thickness(1), IsHitTestVisible = false };
            Layer.Children.Insert(0, b);
            _islandTint.Add(b);
        }
        var border = _islandTint[index];
        border.Background = TintPill.Background;
        border.BorderBrush = TintPill.BorderBrush;
        border.CornerRadius = TintPill.CornerRadius;
        return border;
    }

    private void ConfigureGlass(GlassWindow g)
    {
        var c = _glassCfg;
        g.SetSquare(c.Square);
        if (c.Material == GlassMaterial.Tint) { g.HideGlass(); return; }
        g.Backdrop.Configure(c.Material, c.Tint, c.TintOpacity, c.Luminosity, _dark);
        g.SetBorder(c.Border, _dark);
    }

    /// <summary>Chamado no fim de ApplyMaterial: os vidros extras copiam o material do principal.</summary>
    private void ApplyIslandMaterial(GlassMaterial material, Color? tint, double tintOpacity, double luminosity, DockSettings s)
    {
        _glassCfg = (material, tint, tintOpacity, luminosity, s.Appearance.BorderVisible, s.Appearance.SquareCorners);
        foreach (var g in _islandGlass) ConfigureGlass(g);
        for (int i = 0; i < _islandTint.Count; i++) TintBorder(i);
        if (!IslandsActive(s)) HideExtraSegments();
    }

    /// <summary>Região de clique: só as pílulas (os espaços entre ilhas deixam o clique passar para trás).</summary>
    private IntPtr IslandRegion()
    {
        IntPtr rgn = IntPtr.Zero;
        foreach (var seg in _segments)
        {
            var p = _orient.ToWindow(seg);
            IntPtr part = NativeMethods.CreateRectRgn((int)Math.Floor(p.X * _scale), (int)Math.Floor(p.Y * _scale),
                (int)Math.Ceiling(p.Right * _scale), (int)Math.Ceiling(p.Bottom * _scale));
            if (rgn == IntPtr.Zero) { rgn = part; continue; }
            NativeMethods.CombineRgn(rgn, rgn, part, NativeMethods.RGN_OR);
            NativeMethods.DeleteObject(part);
        }
        return rgn;
    }

    private void ForEachIslandGlass(Action<IntPtr> action)
    {
        foreach (var g in _islandGlass) action(g.Hwnd);
    }

    private void CloseIslands()
    {
        foreach (var g in _islandGlass) g.Close();
        _islandGlass.Clear();
        _agentPipe?.Dispose();
        _agentTimer?.Stop();
    }

    // ---------------- widgets dos dois lados (arrastar troca de lado)

    /// <summary>Destino do widget arrastado: à esquerda dos apps, à direita, ou no lado onde já está.</summary>
    private int WidgetDropIndex(int from, double x)
    {
        var (a0, _, aEnd) = AppRange();
        bool hasApps = aEnd > a0;
        double appsL = hasApps ? _origin + _frames[a0].Center : double.MaxValue;
        double appsR = hasApps ? _origin + _frames[aEnd - 1].Center : double.MinValue;
        bool left = x < appsL || (x <= appsR && from < a0);
        if (!hasApps) left = from < a0;

        int lo = left ? 0 : aEnd, hi = left ? a0 : _items.Count;
        int last = -1;
        for (int i = lo; i < hi; i++)
        {
            var v = _items[i];
            if (v.Widget is null || ReferenceEquals(v, _dragItem)) continue;
            if (_origin + _frames[i].Center > x) return Adjust(i);
            last = i;
        }
        if (last >= 0) return Adjust(last + 1);
        int boundary = left ? _items.FindIndex(v => v.Key is "gap:L" or "sep-wl") : _items.FindIndex(v => v.Key is "gap:R" or "sep-w");
        return Adjust(boundary >= 0 ? (left ? boundary : boundary + 1) : (left ? a0 : aEnd));

        int Adjust(int t) => from < t ? t - 1 : t;
    }

    // ---------------- arrastar ilhas inteiras

    /// <summary>Widgets da mesma ilha do item <paramref name="index"/> (vizinhos sem espaço/apps no meio).</summary>
    private List<ItemView> IslandMembers(int index)
    {
        bool Member(ItemView v) => v.Widget != null && !v.Removing;
        int lo = index, hi = index;
        while (lo - 1 >= 0 && Member(_items[lo - 1])) lo--;
        while (hi + 1 < _items.Count && Member(_items[hi + 1])) hi++;
        return _items.GetRange(lo, hi - lo + 1);
    }

    private bool IsDragged(ItemView v) =>
        _dragging && (ReferenceEquals(v, _dragItem) || (_dragIsland != null && _dragIsland.Contains(v)));

    private bool IsIslandFollower(ItemView v) =>
        _dragging && _dragIsland != null && !ReferenceEquals(v, _dragItem) && _dragIsland.Contains(v);

    /// <summary>Deslocamento do widget pego em relação à sua vaga — os outros widgets da ilha andam junto.</summary>
    private double DragIslandDelta()
    {
        if (!_dragging || _dragIsland is null || _dragItem is null) return 0;
        int i = _items.IndexOf(_dragItem);
        if (i < 0) return 0;
        return _dragX - _dragGrabOffset - (_origin + _frames[i].Center + _dragItem.Offset.Value);
    }

    /// <summary>
    /// Soltou a ilha: a nova ordem sai das posições (ilhas antes do centro dos apps vão para a esquerda), é salva na hora
    /// e todos deslizam com mola da posição atual até a vaga nova (FLIP).
    /// </summary>
    private void EndIslandDrag(bool commit)
    {
        var members = _dragIsland!;
        _dragIsland = null;
        var before = new Dictionary<ItemView, double>();
        foreach (var v in _items) before[v] = v.LastCenter;
        _dragging = false;
        _dragItem = null;
        _pressIndex = -1;
        if (commit) SaveIslandOrder(before, members);
        SyncItems(animate: true);
        RenderFrame(0);
        for (int i = 0; i < _items.Count; i++)
        {
            var v = _items[i];
            if (!before.TryGetValue(v, out double b)) continue;
            v.Offset.Snap(b - (_origin + _frames[i].Center));
            v.Offset.Target = 0;
        }
        EnsureRendering();
    }

    private void SaveIslandOrder(Dictionary<ItemView, double> centers, List<ItemView> dragged)
    {
        var (a0, _, aEnd) = AppRange();
        double appsCenter = aEnd > a0 ? (centers[_items[a0]] + centers[_items[aEnd - 1]]) / 2 : _geo.WindowWidth / 2;
        var blocks = new List<(List<WidgetKind> Kinds, double Center)>();
        var current = new List<ItemView>();
        void Close()
        {
            if (current.Count > 0) blocks.Add((current.Select(x => x.Widget!.Kind).ToList(), current.Average(x => centers[x])));
            current = new List<ItemView>();
        }
        foreach (var v in _items)
        {
            if (dragged.Contains(v)) continue;
            if (v.Widget != null && !v.Removing) current.Add(v);
            else Close();
        }
        Close();
        var mine = dragged.Where(x => x.Widget != null && !x.Removing).ToList();
        if (mine.Count > 0) blocks.Add((mine.Select(x => x.Widget!.Kind).ToList(), mine.Average(x => centers[x])));

        var ordered = blocks.OrderBy(b => b.Center).ToList();
        var order = ordered.SelectMany(b => b.Kinds).ToList();
        var sides = new Dictionary<WidgetKind, WidgetSide>();
        foreach (var b in ordered)
            foreach (var k in b.Kinds) sides[k] = b.Center < appsCenter ? WidgetSide.Left : WidgetSide.Right;

        _settings.Update(s =>
        {
            var items = s.Widgets.Items;
            foreach (var w in items) if (sides.TryGetValue(w.Kind, out var side)) w.Side = side;
            var slots = new List<int>();
            for (int i = 0; i < items.Count; i++) if (sides.ContainsKey(items[i].Kind)) slots.Add(i);
            var byKind = items.Where(w => sides.ContainsKey(w.Kind)).ToDictionary(w => w.Kind);
            var list = order.Where(byKind.ContainsKey).Select(k => byKind[k]).ToList();
            for (int j = 0; j < slots.Count && j < list.Count; j++) items[slots[j]] = list[j];
        });
    }

    /// <summary>Lado de cada widget visível conforme a posição atual (antes dos apps = esquerda).</summary>
    private Dictionary<WidgetKind, WidgetSide> WidgetSides()
    {
        var (a0, _, _) = AppRange();
        var map = new Dictionary<WidgetKind, WidgetSide>();
        for (int i = 0; i < _items.Count; i++)
            if (_items[i].Widget is { } w && !_items[i].Removing) map[w.Kind] = i < a0 ? WidgetSide.Left : WidgetSide.Right;
        return map;
    }
}
