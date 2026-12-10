namespace NovaTaskbar.Core.Layout;

/// <summary>
/// Geometria das miniaturas de janela (lote C; ideia das prévias do Dash to Dock, desenho próprio). Tudo em DIP,
/// relativo ao canto da janela de prévias. Regras puras para testar sem Windows.
/// </summary>
public static class PreviewLayout
{
    public const double Outer = 8, Pad = 8, TitleHeight = 22, CardGap = 6, CloseSize = 22;
    public const double BaseThumbWidth = 200, BaseThumbHeight = 125, MinFactor = 0.4;

    public readonly record struct Card(RectD Bounds, RectD Title, RectD Close, RectD Thumb);
    public readonly record struct Result(double Width, double Height, double Factor, IReadOnlyList<Card> Cards);

    /// <summary>
    /// Cartões em linha (Dock horizontal) ou coluna (Dock vertical). Se não couberem em <paramref name="maxLength"/>,
    /// as miniaturas encolhem (até <see cref="MinFactor"/>).
    /// </summary>
    public static Result Build(int count, double scale, bool vertical, double maxLength)
    {
        count = Math.Max(1, count);
        double f = Math.Clamp(scale, 0.5, 2.0);
        double Length(double k) => 2 * Outer + count * CardLength(k, vertical) + (count - 1) * CardGap;
        if (maxLength > 0 && Length(f) > maxLength)
        {
            double fixedPart = 2 * Outer + (count - 1) * CardGap + count * 2 * Pad + (vertical ? count * (TitleHeight + Pad / 2) : 0);
            double perUnit = count * (vertical ? BaseThumbHeight : BaseThumbWidth);
            f = Math.Max(MinFactor, (maxLength - fixedPart) / perUnit);
        }
        double tw = BaseThumbWidth * f, th = BaseThumbHeight * f;
        double cw = tw + 2 * Pad, ch = Pad + TitleHeight + Pad / 2 + th + Pad;
        var cards = new List<Card>(count);
        for (int i = 0; i < count; i++)
        {
            double x = Outer + (vertical ? 0 : i * (cw + CardGap));
            double y = Outer + (vertical ? i * (ch + CardGap) : 0);
            var bounds = new RectD(x, y, cw, ch);
            var title = new RectD(x + Pad, y + Pad, tw - CloseSize - 4, TitleHeight);
            var close = new RectD(x + cw - Pad - CloseSize, y + Pad, CloseSize, CloseSize);
            var thumb = new RectD(x + Pad, y + Pad + TitleHeight + Pad / 2, tw, th);
            cards.Add(new Card(bounds, title, close, thumb));
        }
        double w = vertical ? 2 * Outer + cw : 2 * Outer + count * cw + (count - 1) * CardGap;
        double h = vertical ? 2 * Outer + count * ch + (count - 1) * CardGap : 2 * Outer + ch;
        return new Result(w, h, f, cards);
    }

    private static double CardLength(double f, bool vertical) =>
        vertical ? Pad + TitleHeight + Pad / 2 + BaseThumbHeight * f + Pad : BaseThumbWidth * f + 2 * Pad;

    /// <summary>Encaixa a fonte (proporção preservada) dentro da caixa, centralizada.</summary>
    public static RectD Fit(RectD box, double sourceWidth, double sourceHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0) return box;
        double k = Math.Min(box.Width / sourceWidth, box.Height / sourceHeight);
        double w = sourceWidth * k, h = sourceHeight * k;
        return new RectD(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }

    /// <summary>
    /// Posição da janela de prévias (px de tela) encostada no ícone, do lado de dentro da tela, sem sair da área de trabalho.
    /// <paramref name="anchor"/> = retângulo do ícone em px; <paramref name="gap"/> em px.
    /// </summary>
    public static (int X, int Y) Place(Configuration.DockEdge edge, (int L, int T, int R, int B) anchor, int width, int height,
        (int L, int T, int R, int B) work, int gap)
    {
        int cx = (anchor.L + anchor.R) / 2, cy = (anchor.T + anchor.B) / 2;
        int x, y;
        switch (edge)
        {
            case Configuration.DockEdge.Top: x = cx - width / 2; y = anchor.B + gap; break;
            case Configuration.DockEdge.Left: x = anchor.R + gap; y = cy - height / 2; break;
            case Configuration.DockEdge.Right: x = anchor.L - gap - width; y = cy - height / 2; break;
            default: x = cx - width / 2; y = anchor.T - gap - height; break;
        }
        x = Math.Clamp(x, work.L, Math.Max(work.L, work.R - width));
        y = Math.Clamp(y, work.T, Math.Max(work.T, work.B - height));
        return (x, y);
    }
}
