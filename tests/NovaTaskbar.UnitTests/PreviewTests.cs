using NovaTaskbar.Core.Apps;
using NovaTaskbar.Core.Configuration;
using NovaTaskbar.Core.Layout;

namespace NovaTaskbar.UnitTests;

/// <summary>Lote C: geometria das miniaturas e ações de clique que as abrem.</summary>
public class PreviewTests
{
    [Fact]
    public void Horizontal_row_sizes()
    {
        var r = PreviewLayout.Build(3, 1.0, vertical: false, maxLength: 5000);
        Assert.Equal(1.0, r.Factor);
        Assert.Equal(3, r.Cards.Count);
        double cw = 200 + 2 * PreviewLayout.Pad;
        Assert.Equal(2 * PreviewLayout.Outer + 3 * cw + 2 * PreviewLayout.CardGap, r.Width, 6);
        Assert.Equal(200, r.Cards[0].Thumb.Width, 6);
        Assert.True(r.Cards[1].Bounds.X > r.Cards[0].Bounds.Right); // sem sobreposição
        Assert.True(r.Cards[0].Thumb.Y >= r.Cards[0].Title.Bottom);   // miniatura abaixo do título
    }

    [Fact]
    public void Shrinks_to_fit_but_not_below_minimum()
    {
        var fit = PreviewLayout.Build(6, 1.0, vertical: false, maxLength: 900);
        Assert.True(fit.Factor < 1.0);
        Assert.True(fit.Width <= 900 + 0.001 || fit.Factor == PreviewLayout.MinFactor);
        var tiny = PreviewLayout.Build(30, 1.0, vertical: false, maxLength: 900);
        Assert.Equal(PreviewLayout.MinFactor, tiny.Factor, 6);
    }

    [Fact]
    public void Vertical_column()
    {
        var r = PreviewLayout.Build(2, 1.0, vertical: true, maxLength: 5000);
        Assert.Equal(r.Cards[0].Bounds.X, r.Cards[1].Bounds.X, 6);
        Assert.True(r.Cards[1].Bounds.Y > r.Cards[0].Bounds.Bottom);
    }

    [Fact]
    public void Fit_keeps_aspect_and_centers()
    {
        var f = PreviewLayout.Fit(new RectD(0, 0, 200, 125), 1920, 1080);
        Assert.Equal(200, f.Width, 6);
        Assert.Equal(112.5, f.Height, 6);
        Assert.Equal(6.25, f.Y, 6);
    }

    [Fact]
    public void Place_stays_in_work_area()
    {
        var work = (0, 0, 1920, 1040);
        var (x, y) = PreviewLayout.Place(DockEdge.Bottom, (10, 980, 58, 1030), 600, 200, work, 8);
        Assert.Equal(0, x);                // encostado à esquerda (não sai da tela)
        Assert.Equal(980 - 8 - 200, y);
        var (lx, _) = PreviewLayout.Place(DockEdge.Left, (0, 400, 60, 460), 300, 200, work, 8);
        Assert.Equal(68, lx);
    }

    private static DockEntry Entry(params nint[] windows)
    {
        var e = new DockEntry { Key = "k", DisplayName = "A", IconPath = "", LaunchPath = @"C:\a\a.exe" };
        foreach (var h in windows) e.Windows.Add(new WindowInfo(h, 1, "t", "c", @"C:\a\a.exe", null, 0, 0, 0, true, false, false));
        return e;
    }

    [Fact]
    public void Click_actions_for_previews()
    {
        Assert.Equal(ClickActionKind.ShowPreviews, ClickPolicy.Resolve(AppClickAction.Previews, Entry(1, 2), 0, true).Kind);
        Assert.Equal(ClickActionKind.Launch, ClickPolicy.Resolve(AppClickAction.Previews, Entry(), 0, true).Kind);
        Assert.Equal(ClickActionKind.ShowPreviews, ClickPolicy.Resolve(AppClickAction.FocusOrPreviews, Entry(1, 2), 0, true).Kind);
        Assert.Equal(new ClickAction(ClickActionKind.Activate, 1), ClickPolicy.Resolve(AppClickAction.FocusOrPreviews, Entry(1), 0, true));
    }

    [Fact]
    public void Preview_scale_is_clamped()
    {
        var s = new DockSettings();
        s.Behavior.PreviewScale = 9;
        SettingsValidator.Sanitize(s);
        Assert.Equal(2.0, s.Behavior.PreviewScale);
        Assert.True(new BehaviorSettings().PreviewOnHover);
    }
}
