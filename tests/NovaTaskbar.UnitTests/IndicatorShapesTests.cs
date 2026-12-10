using NovaTaskbar.Core.Configuration;

namespace NovaTaskbar.UnitTests;

/// <summary>Lote B: estilos do indicador (um segmento por janela, até 4).</summary>
public class IndicatorShapesTests
{
    [Theory]
    [InlineData(IndicatorStyle.Dots, 0, 1)]
    [InlineData(IndicatorStyle.Dots, 3, 3)]
    [InlineData(IndicatorStyle.Dashes, 9, 4)]
    [InlineData(IndicatorStyle.Segmented, 2, 2)]
    [InlineData(IndicatorStyle.Solid, 5, 1)]
    [InlineData(IndicatorStyle.Default, 5, 1)]
    public void Count_follows_windows_with_limits(IndicatorStyle style, int windows, int expected) =>
        Assert.Equal(expected, IndicatorShapes.For(style, windows, 48).Count);

    [Fact]
    public void Segmented_keeps_total_length_regardless_of_windows()
    {
        double one = IndicatorShapes.For(IndicatorStyle.Segmented, 1, 48).TotalLength;
        double four = IndicatorShapes.For(IndicatorStyle.Segmented, 4, 48).TotalLength;
        Assert.Equal(one, four, 6);
    }

    [Fact]
    public void Dots_total_length()
    {
        var s = IndicatorShapes.For(IndicatorStyle.Dots, 3, 48);
        Assert.Equal(3 * 5 + 2 * 3, s.TotalLength, 6);
    }

    [Fact]
    public void Invalid_style_is_fixed()
    {
        var s = new DockSettings();
        s.Behavior.IndicatorStyle = (IndicatorStyle)42;
        SettingsValidator.Sanitize(s);
        Assert.Equal(IndicatorStyle.Default, s.Behavior.IndicatorStyle);
    }
}
