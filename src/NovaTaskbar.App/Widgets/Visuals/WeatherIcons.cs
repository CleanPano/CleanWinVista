using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NovaTaskbar.Core.Imaging;
using Windows.Foundation;
using Microsoft.UI.Xaml.Media;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace NovaTaskbar.App.Widgets;

/// <summary>
/// Ícones de clima da coletânea Favowrite (ElChefZ), estilo "regular" — desenhos Phosphor Icons, MIT
/// (ver THIRD_PARTY_NOTICES.md). Gerado de packs/favowrite-regular.json; grade 256, preenchimento na cor do Dock.
/// </summary>
internal static class WeatherIcons
{
    public const string Sun = "M120 40V16a8 8 0 0 1 16 0v24a8 8 0 0 1-16 0m72 88a64 64 0 1 1-64-64 64.07 64.07 0 0 1 64 64m-16 0a48 48 0 1 0-48 48 48.05 48.05 0 0 0 48-48M58.34 69.66a8 8 0 0 0 11.32-11.32l-16-16a8 8 0 0 0-11.32 11.32Zm0 116.68-16 16a8 8 0 0 0 11.32 11.32l16-16a8 8 0 0 0-11.32-11.32M192 72a8 8 0 0 0 5.66-2.34l16-16a8 8 0 0 0-11.32-11.32l-16 16A8 8 0 0 0 192 72m5.66 114.34a8 8 0 0 0-11.32 11.32l16 16a8 8 0 0 0 11.32-11.32ZM48 128a8 8 0 0 0-8-8H16a8 8 0 0 0 0 16h24a8 8 0 0 0 8-8m80 80a8 8 0 0 0-8 8v24a8 8 0 0 0 16 0v-24a8 8 0 0 0-8-8m112-88h-24a8 8 0 0 0 0 16h24a8 8 0 0 0 0-16";
    public const string MoonStars = "M240 96a8 8 0 0 1-8 8h-16v16a8 8 0 0 1-16 0v-16h-16a8 8 0 0 1 0-16h16V72a8 8 0 0 1 16 0v16h16a8 8 0 0 1 8 8m-96-40h8v8a8 8 0 0 0 16 0v-8h8a8 8 0 0 0 0-16h-8v-8a8 8 0 0 0-16 0v8h-8a8 8 0 0 0 0 16m72.77 97a8 8 0 0 1 1.43 8A96 96 0 1 1 95.07 37.8a8 8 0 0 1 10.6 9.06 88.07 88.07 0 0 0 103.47 103.47 8 8 0 0 1 7.63 2.67m-19.39 14.88q-2.69.14-5.38.14A104.1 104.1 0 0 1 88 64c0-1.79 0-3.59.14-5.38a80 80 0 1 0 109.24 109.24Z";
    public const string CloudSun = "M164 72a76 76 0 0 0-20.26 2.73 56 56 0 0 0-9.41-11.54l9.51-13.57a8 8 0 1 0-13.11-9.18L121.22 54A56 56 0 0 0 96 48h-1.74l-2.89-16.29a8 8 0 1 0-15.75 2.77l2.88 16.34a56 56 0 0 0-23.27 14.85l-13.62-9.53a8 8 0 1 0-9.17 13.11L46 78.77A55.6 55.6 0 0 0 40 104v1.72l-16.29 2.88a8 8 0 0 0 1.38 15.88 8 8 0 0 0 1.39-.12l16.32-2.88a56 56 0 0 0 5.86 12.42A52 52 0 0 0 84 224h80a76 76 0 0 0 0-152M56 104a40 40 0 0 1 72.54-23.24 76.3 76.3 0 0 0-35.62 40 52 52 0 0 0-31 4.17A40 40 0 0 1 56 104m108 104H84a36 36 0 1 1 4.78-71.69 75 75 0 0 0-.77 7.23 8 8 0 0 0 16 .92 59 59 0 0 1 1.88-11.81c0-.16.09-.32.12-.48A60.06 60.06 0 1 1 164 208";
    public const string CloudMoon = "M172 72a77 77 0 0 0-12.36 1 71.9 71.9 0 0 0-55.47-63.17 8 8 0 0 0-9.59 9.58A56.05 56.05 0 0 1 40 88a57 57 0 0 1-12.59-1.42 8 8 0 0 0-9.59 9.59 72.2 72.2 0 0 0 32.29 45.06A52 52 0 0 0 92 224h80a76 76 0 0 0 0-152M37.37 104H40a72.1 72.1 0 0 0 72-72v-2.67a55.6 55.6 0 0 1 32 48 76.3 76.3 0 0 0-43 43.4 52 52 0 0 0-39 8.86A56.2 56.2 0 0 1 37.37 104M172 208H92a36 36 0 1 1 4.78-71.69 75 75 0 0 0-.77 7.23 8 8 0 0 0 16 .92 59 59 0 0 1 1.88-11.81c0-.16.09-.32.12-.48A60.06 60.06 0 1 1 172 208";
    public const string Cloud = "M160 40a88.1 88.1 0 0 0-78.71 48.67A64 64 0 1 0 72 216h88a88 88 0 0 0 0-176m0 160H72a48 48 0 0 1 0-96c1.1 0 2.2 0 3.29.11A88 88 0 0 0 72 128a8 8 0 0 0 16 0 72 72 0 1 1 72 72";
    public const string CloudFog = "M120 208H72a8 8 0 0 1 0-16h48a8 8 0 0 1 0 16m64-16h-24a8 8 0 0 0 0 16h24a8 8 0 0 0 0-16m-24 32h-56a8 8 0 0 0 0 16h56a8 8 0 0 0 0-16m72-124a76.1 76.1 0 0 1-76 76H76a52 52 0 0 1 0-104 53 53 0 0 1 8.92.76A76.08 76.08 0 0 1 232 100m-16 0a60.06 60.06 0 0 0-120-3.54 8 8 0 0 1-16-.92q.21-3.66.77-7.23A38 38 0 0 0 76 88a36 36 0 0 0 0 72h80a60.07 60.07 0 0 0 60-60";
    public const string CloudRain = "m158.66 196.44-32 48a8 8 0 1 1-13.32-8.88l32-48a8 8 0 0 1 13.32 8.88M232 92a76.1 76.1 0 0 1-76 76h-23.72l-29.62 44.44a8 8 0 1 1-13.32-8.88L113.05 168H76a52 52 0 0 1 0-104 53 53 0 0 1 8.92.76A76.08 76.08 0 0 1 232 92m-16 0a60.06 60.06 0 0 0-120-3.54 8 8 0 0 1-16-.92q.21-3.66.77-7.23A38 38 0 0 0 76 80a36 36 0 0 0 0 72h80a60.07 60.07 0 0 0 60-60";
    public const string CloudSnow = "M88 196a12 12 0 1 1-12-12 12 12 0 0 1 12 12m28 4a12 12 0 1 0 12 12 12 12 0 0 0-12-12m48-16a12 12 0 1 0 12 12 12 12 0 0 0-12-12m-96 40a12 12 0 1 0 12 12 12 12 0 0 0-12-12m88 0a12 12 0 1 0 12 12 12 12 0 0 0-12-12m76-132a76.1 76.1 0 0 1-76 76H76a52 52 0 0 1 0-104 53 53 0 0 1 8.92.76A76.08 76.08 0 0 1 232 92m-16 0a60.06 60.06 0 0 0-120-3.54 8 8 0 0 1-16-.92q.21-3.66.77-7.23A38 38 0 0 0 76 80a36 36 0 0 0 0 72h80a60.07 60.07 0 0 0 60-60";
    public const string CloudLightning = "M156 16a76.2 76.2 0 0 0-71.08 48.76A53 53 0 0 0 76 64a52 52 0 0 0 0 104h37.87l-16.73 27.88A8 8 0 0 0 104 208h25.87l-16.73 27.88a8 8 0 0 0 13.72 8.24l24-40A8 8 0 0 0 144 192h-25.87l14.4-24H156a76 76 0 0 0 0-152m0 136H76a36 36 0 0 1 0-72 38 38 0 0 1 4.78.31q-.56 3.57-.77 7.23a8 8 0 0 0 16 .92A60.06 60.06 0 1 1 156 152";

    /// <summary>Ícone vetorial (Path dentro de um Viewbox) do tamanho pedido, na cor da tinta do Dock.</summary>
    public static Viewbox Create(string data, double size, Brush? brush = null)
    {
        var path = new Path { Fill = brush ?? Palette.Brush(Palette.Ink), Width = 256, Height = 256, Stretch = Stretch.None };
        Set(path, data);
        return new Viewbox { Width = size, Height = size, Child = path, Stretch = Stretch.Uniform };
    }

    public static void Set(Viewbox box, string data)
    {
        if (box.Child is Path p) Set(p, data);
    }

    private static void Set(Path path, string data)
    {
        if (ReferenceEquals(path.Tag, data)) return;
        path.Tag = data;
        path.Data = Parse(data);
    }

    /// <summary>
    /// Converte o "d" do SVG em PathGeometry pelo leitor próprio (<see cref="SvgPath"/>). Os conversores de texto do
    /// WinUI recusaram estes caminhos (um derrubava o Dock, o outro devolvia vazio). Falhou: ícone vazio, Dock segue.
    /// </summary>
    private static Geometry? Parse(string data)
    {
        try
        {
            var geo = new PathGeometry { FillRule = FillRule.Nonzero };
            PathFigure? fig = null;
            foreach (var c in SvgPath.Parse(data))
            {
                switch (c)
                {
                    case PathCmd.Move m:
                        fig = new PathFigure { StartPoint = new Point(m.X, m.Y), IsClosed = false, IsFilled = true };
                        geo.Figures.Add(fig);
                        break;
                    case PathCmd.Close:
                        if (fig != null) fig.IsClosed = true;
                        break;
                    default:
                        if (fig is null) { fig = new PathFigure { StartPoint = new Point(0, 0), IsFilled = true }; geo.Figures.Add(fig); }
                        fig.Segments.Add(c switch
                        {
                            PathCmd.Line l => new LineSegment { Point = new Point(l.X, l.Y) },
                            PathCmd.Cubic b => new BezierSegment { Point1 = new Point(b.X1, b.Y1), Point2 = new Point(b.X2, b.Y2), Point3 = new Point(b.X, b.Y) },
                            PathCmd.Quad q => new QuadraticBezierSegment { Point1 = new Point(q.X1, q.Y1), Point2 = new Point(q.X, q.Y) },
                            PathCmd.Arc a => new ArcSegment
                            {
                                Point = new Point(a.X, a.Y), Size = new Size(a.Rx, a.Ry), RotationAngle = a.Rotation,
                                IsLargeArc = a.LargeArc, SweepDirection = a.Sweep ? SweepDirection.Clockwise : SweepDirection.Counterclockwise,
                            },
                            _ => throw new FormatException(),
                        });
                        break;
                }
            }
            return geo;
        }
        catch (Exception) { return null; }
    }
}
