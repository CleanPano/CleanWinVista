using System.Globalization;

namespace NovaTaskbar.Core.Imaging;

/// <summary>Comando de caminho já em coordenadas absolutas (S/T viram C/Q; H/V viram L).</summary>
public abstract record PathCmd
{
    public sealed record Move(double X, double Y) : PathCmd;
    public sealed record Line(double X, double Y) : PathCmd;
    public sealed record Cubic(double X1, double Y1, double X2, double Y2, double X, double Y) : PathCmd;
    public sealed record Quad(double X1, double Y1, double X, double Y) : PathCmd;
    public sealed record Arc(double Rx, double Ry, double Rotation, bool LargeArc, bool Sweep, double X, double Y) : PathCmd;
    public sealed record Close : PathCmd;
}

/// <summary>
/// Leitor próprio do atributo "d" do SVG (M L H V C S Q T A Z, absolutos e relativos, números compactos como
/// "1-16", ".5.5" e flags de arco grudadas "011"). Existe porque o conversor de texto do WinUI recusou os ícones
/// (E_INVALIDARG derrubava o Dock, 10/12/2026). Puro e testável; a camada do app só transforma em PathGeometry.
/// </summary>
public static class SvgPath
{
    public static IReadOnlyList<PathCmd> Parse(string d)
    {
        var r = new Reader(d);
        var list = new List<PathCmd>();
        double cx = 0, cy = 0, sx = 0, sy = 0;     // ponto atual e início do subcaminho
        double lcx = 0, lcy = 0;                    // último ponto de controle (para S/T)
        char prev = ' ';
        char cmd = ' ';
        while (true)
        {
            r.SkipSeparators();
            if (r.End) break;
            if (char.IsLetter(r.Peek)) cmd = r.Next();
            else if (cmd == ' ') throw new FormatException("Caminho SVG sem comando inicial.");
            else if (cmd is 'M') cmd = 'L';        // pares extras depois de M são L
            else if (cmd is 'm') cmd = 'l';

            bool rel = char.IsLower(cmd);
            double ox = rel ? cx : 0, oy = rel ? cy : 0;
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    cx = ox + r.Number(); cy = oy + r.Number();
                    sx = cx; sy = cy;
                    list.Add(new PathCmd.Move(cx, cy));
                    break;
                case 'L':
                    cx = ox + r.Number(); cy = oy + r.Number();
                    list.Add(new PathCmd.Line(cx, cy));
                    break;
                case 'H':
                    cx = (rel ? cx : 0) + r.Number();
                    list.Add(new PathCmd.Line(cx, cy));
                    break;
                case 'V':
                    cy = (rel ? cy : 0) + r.Number();
                    list.Add(new PathCmd.Line(cx, cy));
                    break;
                case 'C':
                {
                    double x1 = ox + r.Number(), y1 = oy + r.Number(), x2 = ox + r.Number(), y2 = oy + r.Number();
                    cx = ox + r.Number(); cy = oy + r.Number();
                    list.Add(new PathCmd.Cubic(x1, y1, x2, y2, cx, cy));
                    lcx = x2; lcy = y2;
                    break;
                }
                case 'S':
                {
                    bool after = char.ToUpperInvariant(prev) is 'C' or 'S';
                    double x1 = after ? 2 * cx - lcx : cx, y1 = after ? 2 * cy - lcy : cy;
                    double x2 = ox + r.Number(), y2 = oy + r.Number();
                    cx = ox + r.Number(); cy = oy + r.Number();
                    list.Add(new PathCmd.Cubic(x1, y1, x2, y2, cx, cy));
                    lcx = x2; lcy = y2;
                    break;
                }
                case 'Q':
                {
                    double x1 = ox + r.Number(), y1 = oy + r.Number();
                    cx = ox + r.Number(); cy = oy + r.Number();
                    list.Add(new PathCmd.Quad(x1, y1, cx, cy));
                    lcx = x1; lcy = y1;
                    break;
                }
                case 'T':
                {
                    bool after = char.ToUpperInvariant(prev) is 'Q' or 'T';
                    double x1 = after ? 2 * cx - lcx : cx, y1 = after ? 2 * cy - lcy : cy;
                    cx = ox + r.Number(); cy = oy + r.Number();
                    list.Add(new PathCmd.Quad(x1, y1, cx, cy));
                    lcx = x1; lcy = y1;
                    break;
                }
                case 'A':
                {
                    double rx = Math.Abs(r.Number()), ry = Math.Abs(r.Number()), rot = r.Number();
                    bool large = r.Flag(), sweep = r.Flag();
                    cx = ox + r.Number(); cy = oy + r.Number();
                    list.Add(new PathCmd.Arc(rx, ry, rot, large, sweep, cx, cy));
                    break;
                }
                case 'Z':
                    list.Add(new PathCmd.Close());
                    cx = sx; cy = sy;
                    break;
                default:
                    throw new FormatException($"Comando SVG não suportado: {cmd}");
            }
            prev = cmd;
            if (char.ToUpperInvariant(cmd) == 'Z') cmd = ' ';
        }
        return list;
    }

    private sealed class Reader(string s)
    {
        private int _i;
        public bool End => _i >= s.Length;
        public char Peek => s[_i];
        public char Next() => s[_i++];

        public void SkipSeparators()
        {
            while (_i < s.Length && (char.IsWhiteSpace(s[_i]) || s[_i] == ',')) _i++;
        }

        public bool Flag()
        {
            SkipSeparators();
            if (End || (s[_i] != '0' && s[_i] != '1')) throw new FormatException("Flag de arco inválida.");
            return s[_i++] == '1';
        }

        public double Number()
        {
            SkipSeparators();
            int start = _i;
            if (_i < s.Length && (s[_i] == '-' || s[_i] == '+')) _i++;
            bool dot = false, digits = false;
            while (_i < s.Length)
            {
                char c = s[_i];
                if (char.IsAsciiDigit(c)) { digits = true; _i++; }
                else if (c == '.' && !dot) { dot = true; _i++; }
                else break;
            }
            if (_i < s.Length && (s[_i] == 'e' || s[_i] == 'E'))
            {
                int save = _i++;
                if (_i < s.Length && (s[_i] == '-' || s[_i] == '+')) _i++;
                if (_i < s.Length && char.IsAsciiDigit(s[_i])) while (_i < s.Length && char.IsAsciiDigit(s[_i])) _i++;
                else _i = save;
            }
            if (!digits) throw new FormatException($"Número esperado na posição {start}.");
            return double.Parse(s.AsSpan(start, _i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
    }
}
