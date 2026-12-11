using NovaTaskbar.Core.Imaging;

namespace NovaTaskbar.UnitTests;

public class SvgPathTests
{
    // Ícones reais do widget de clima (Favowrite regular / Phosphor, MIT).
    private const string Cloud = "M160 40a88.1 88.1 0 0 0-78.71 48.67A64 64 0 1 0 72 216h88a88 88 0 0 0 0-176m0 160H72a48 48 0 0 1 0-96c1.1 0 2.2 0 3.29.11A88 88 0 0 0 72 128a8 8 0 0 0 16 0 72 72 0 1 1 72 72";
    private const string Sun = "M120 40V16a8 8 0 0 1 16 0v24a8 8 0 0 1-16 0m72 88a64 64 0 1 1-64-64 64.07 64.07 0 0 1 64 64m-16 0a48 48 0 1 0-48 48 48.05 48.05 0 0 0 48-48M58.34 69.66a8 8 0 0 0 11.32-11.32l-16-16a8 8 0 0 0-11.32 11.32Zm0 116.68-16 16a8 8 0 0 0 11.32 11.32l16-16a8 8 0 0 0-11.32-11.32M192 72a8 8 0 0 0 5.66-2.34l16-16a8 8 0 0 0-11.32-11.32l-16 16A8 8 0 0 0 192 72m5.66 114.34a8 8 0 0 0-11.32 11.32l16 16a8 8 0 0 0 11.32-11.32ZM48 128a8 8 0 0 0-8-8H16a8 8 0 0 0 0 16h24a8 8 0 0 0 8-8m80 80a8 8 0 0 0-8 8v24a8 8 0 0 0 16 0v-24a8 8 0 0 0-8-8m112-88h-24a8 8 0 0 0 0 16h24a8 8 0 0 0 0-16";

    [Fact]
    public void ParsesRealIcons_AndEndsInsideTheGrid()
    {
        foreach (var d in new[] { Cloud, Sun })
        {
            var cmds = SvgPath.Parse(d);
            Assert.NotEmpty(cmds);
            Assert.IsType<PathCmd.Move>(cmds[0]);
            foreach (var c in cmds)
            {
                (double x, double y) = c switch
                {
                    PathCmd.Move m => (m.X, m.Y),
                    PathCmd.Line l => (l.X, l.Y),
                    PathCmd.Cubic b => (b.X, b.Y),
                    PathCmd.Arc a => (a.X, a.Y),
                    _ => (128, 128),
                };
                Assert.InRange(x, -1, 257);
                Assert.InRange(y, -1, 257);
            }
        }
    }

    [Fact]
    public void RelativeAndCompactNumbers()
    {
        var c = SvgPath.Parse("M10 10l5-5h-.5v.5.5z");
        Assert.Equal(new PathCmd.Line(15, 5), c[1]);
        Assert.Equal(new PathCmd.Line(14.5, 5), c[2]);
        Assert.Equal(new PathCmd.Line(14.5, 5.5), c[3]);
        Assert.Equal(new PathCmd.Line(14.5, 6), c[4]); // repetição implícita do v
        Assert.IsType<PathCmd.Close>(c[5]);
    }

    [Fact]
    public void ArcFlags_CanBeGlued()
    {
        var c = SvgPath.Parse("M0 0a8 8 0 0116 0");
        var a = Assert.IsType<PathCmd.Arc>(c[1]);
        Assert.False(a.LargeArc);
        Assert.True(a.Sweep);
        Assert.Equal((16.0, 0.0), (a.X, a.Y));
    }

    [Fact]
    public void SmoothCurves_ReflectControlPoint()
    {
        var c = SvgPath.Parse("M0 0C0 10 10 10 10 0S20-10 20 0");
        var s = Assert.IsType<PathCmd.Cubic>(c[2]);
        Assert.Equal((10.0, -10.0), (s.X1, s.Y1));
    }

    [Fact]
    public void Garbage_Throws() => Assert.Throws<FormatException>(() => SvgPath.Parse("10 10"));
}
