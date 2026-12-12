namespace NovaTaskbar.Core.Imaging;

/// <summary>
/// Desenha o ícone de uma pasta de apps: quadrado arredondado de vidro (cor da pasta, translúcido) com até 4 ícones
/// pequenos em grade 2×2. Saída em BGRA pré-multiplicado (o formato do WriteableBitmap). Puro e testável.
/// </summary>
public static class FolderIcon
{
    public static byte[] Compose(int size, byte r, byte g, byte b, double alpha, IReadOnlyList<(byte[] Bgra, int Width, int Height)> icons)
    {
        size = Math.Clamp(size, 8, 512);
        var dst = new byte[size * size * 4];
        double radius = size * 0.24;
        double a = Math.Clamp(alpha, 0, 1);
        // Fundo: quadrado arredondado com borda suave (1 px de antisserrilhado).
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double cov = Coverage(x + 0.5, y + 0.5, size, radius);
                if (cov <= 0) continue;
                double fa = a * cov;
                int i = (y * size + x) * 4;
                dst[i] = (byte)Math.Round(b * fa);
                dst[i + 1] = (byte)Math.Round(g * fa);
                dst[i + 2] = (byte)Math.Round(r * fa);
                dst[i + 3] = (byte)Math.Round(255 * fa);
            }

        int n = Math.Min(4, icons.Count);
        if (n == 0) return dst;
        int pad = Math.Max(1, (int)Math.Round(size * 0.14));
        int gap = Math.Max(1, (int)Math.Round(size * 0.06));
        int cell = Math.Max(1, (size - 2 * pad - gap) / 2);
        for (int k = 0; k < n; k++)
        {
            var (src, sw, sh) = icons[k];
            if (src.Length < sw * sh * 4 || sw <= 0 || sh <= 0) continue;
            byte[] small = sw == cell && sh == cell ? src
                : sw >= cell && sh >= cell ? ImageResampler.Downscale(src, sw, sh, cell, cell)
                : Nearest(src, sw, sh, cell);
            int ox = pad + (k % 2) * (cell + gap);
            int oy = pad + (k / 2) * (cell + gap);
            for (int y = 0; y < cell; y++)
                for (int x = 0; x < cell; x++)
                {
                    int si = (y * cell + x) * 4, di = ((oy + y) * size + ox + x) * 4;
                    if (di + 3 >= dst.Length || si + 3 >= small.Length) continue;
                    double sa = small[si + 3] / 255.0;
                    for (int c = 0; c < 4; c++)
                        dst[di + c] = (byte)Math.Min(255, Math.Round(small[si + c] + dst[di + c] * (1 - sa)));
                }
        }
        return dst;
    }

    /// <summary>Amplia um ícone pequeno (ex.: 16 px) para a célula, vizinho mais próximo.</summary>
    private static byte[] Nearest(byte[] src, int sw, int sh, int cell)
    {
        var dst = new byte[cell * cell * 4];
        for (int y = 0; y < cell; y++)
            for (int x = 0; x < cell; x++)
                Buffer.BlockCopy(src, ((y * sh / cell) * sw + x * sw / cell) * 4, dst, (y * cell + x) * 4, 4);
        return dst;
    }

    /// <summary>Quanto do pixel (cx, cy) fica dentro do quadrado arredondado (0–1).</summary>
    private static double Coverage(double cx, double cy, int size, double radius)
    {
        double qx = Math.Max(Math.Max(radius - cx, cx - (size - radius)), 0);
        double qy = Math.Max(Math.Max(radius - cy, cy - (size - radius)), 0);
        double d = Math.Sqrt(qx * qx + qy * qy) - radius; // < 0 = dentro
        return Math.Clamp(0.5 - d, 0, 1);
    }
}
