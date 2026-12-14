// Visual "Legacy": o desenho clássico do programa (até a v1.8), com cantos arredondados e letras do Windows.
// Remasterizado na v1.9: é redesenhado no tamanho de cada tela (1x Full HD, 1,33x Quad HD, 2x 4K), em vez de esticado.
// As fontes são medidas em pixels (não em pontos), para não crescerem duas vezes com a escala do Windows.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

public static class LegacyArt
{
    // Medidas em Full HD
    public const int OverlayW = 128, LineH = 32;
    public const int ToastW = 344, ToastH = 84, Shadow = 18, Margin = 12, Gap = 10;

    /// <summary>Escala do desenho clássico para cada ampliação da arte de pixels: 2x = 1, 3x = 1,33, 4x = 2.</summary>
    public static float Scale(int factor) { return factor == 3 ? 4f / 3f : factor / 2f; }

    static string iconFont;
    static string IconFont()
    {
        if (iconFont != null) return iconFont;
        foreach (string name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            using (var f = new Font(name, 10f)) if (f.Name == name) return iconFont = name;
        return iconFont = "Segoe UI Symbol";
    }

    static Font Px(string name, float points) { return new Font(name, points * 96f / 72f, GraphicsUnit.Pixel); }

    static Graphics Begin(Bitmap bmp, float k)
    {
        Graphics g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        g.ScaleTransform(k, k);
        return g;
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Cor do nível no visual clássico.</summary>
    public static Color Level(int pct, bool plugged)
    {
        if (plugged) return Color.FromArgb(80, 170, 255);
        if (pct > 50) return Color.FromArgb(90, 210, 110);
        if (pct > 20) return Color.FromArgb(240, 190, 60);
        return Color.FromArgb(240, 80, 70);
    }

    public static Bitmap Overlay(IList<PixelRow> rows, int w, int lineH, float k)
    {
        int n = Math.Max(1, rows.Count);
        var bmp = new Bitmap(w, n * lineH, PixelFormat.Format32bppArgb);
        using (Graphics g = Begin(bmp, k))
        using (var tagFont = Px("Segoe UI Semibold", 8f))
        using (var tagFontSmall = Px("Segoe UI Semibold", 6.75f)) // "XBOX" (4 letras) não pode encostar no ícone
        using (var modeFont = Px("Segoe UI Semibold", 9f))
        using (var pctFont = Px("Segoe UI Semibold", 11f))
        using (var bg = new SolidBrush(Color.FromArgb(20, 20, 24)))
        using (var tagBrush = new SolidBrush(Color.FromArgb(150, 155, 165)))
        using (var modeBrush = new SolidBrush(Color.FromArgb(200, 205, 215)))
        using (var white = new SolidBrush(Color.White))
        using (var outline = new Pen(Color.FromArgb(220, 220, 225), 1.6f))
        using (var tipBrush = new SolidBrush(Color.FromArgb(220, 220, 225)))
        using (var sep = new Pen(Color.FromArgb(30, 255, 255, 255)))
        using (var left = new StringFormat { LineAlignment = StringAlignment.Center })
        using (var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
        {
            float lh = lineH / k; // altura exata da linha na tela (arredondada), de volta à grade do desenho
            using (var path = Rounded(new RectangleF(0, 0, w / k, n * lh), 10)) g.FillPath(bg, path);
            for (int i = 0; i < rows.Count; i++)
            {
                PixelRow s = rows[i];
                float y = i * lh;
                if (i > 0) g.DrawLine(sep, 10, y, OverlayW - 10, y);
                bool four = s.Tag.Length > 3;
                g.DrawString(s.Tag, four ? tagFontSmall : tagFont, tagBrush, new RectangleF(four ? 7 : 9, y, 32, LineH), left);
                if (s.Label != null)
                {
                    // sem informação de bateria (ex.: Xbox no cabo): texto no lugar do ícone e da porcentagem
                    g.DrawString(s.Label, modeFont, modeBrush, new RectangleF(40, y, OverlayW - 48, LineH), right);
                    continue;
                }
                var body = new RectangleF(38, y + 9, 30, 14);
                using (var bp = Rounded(body, 3)) g.DrawPath(outline, bp);
                g.FillRectangle(tipBrush, 69, y + 13, 2, 6);
                if (s.Percent > 0)
                    using (var fb = new SolidBrush(Level(s.Percent, s.Charging || s.Full)))
                        g.FillRectangle(fb, body.X + 2, body.Y + 2, (float)Math.Round((body.Width - 4) * Math.Min(100, s.Percent) / 100f * k) / k, body.Height - 3);
                if (s.Charging)
                    g.FillPolygon(white, new[] { new PointF(55, y + 10), new PointF(48, y + 17), new PointF(52.5f, y + 17),
                                                 new PointF(50, y + 23), new PointF(57, y + 15), new PointF(52.5f, y + 15) });
                g.DrawString(s.Percent < 0 ? "?" : s.Percent + "%", pctFont, white, new RectangleF(72, y, OverlayW - 80, LineH), right);
            }
        }
        return bmp;
    }

    static string Glyph(PixelIcon icon)
    {
        // Fonte de ícones do Windows (Segoe Fluent Icons / Segoe MDL2 Assets)
        switch (icon)
        {
            case PixelIcon.Pad: return "\uE7FC";
            case PixelIcon.Bolt: return "\uE945";
            case PixelIcon.Battery: return "\uEBB5";
            case PixelIcon.Warning: return "\uE7BA";
            case PixelIcon.EyeOff: return "\uED1A";
            case PixelIcon.EyeOn: return "\uE890";
            default: return "\uE774";
        }
    }

    /// <summary>Cartão do aviso com a sombra em volta. cardW/cardH/shadow já em pixels da tela.</summary>
    public static Bitmap Toast(PixelIcon icon, Color accent, string title, string subtitle, int percent, bool charging, int cardW, int cardH, int shadow, float k)
    {
        const int SH = Shadow, H = ToastH, W = ToastW;
        var bmp = new Bitmap(cardW + 2 * shadow, cardH + 2 * shadow, PixelFormat.Format32bppArgb);
        using (Graphics g = Begin(bmp, k))
        {
            // Sombra suave (camadas concêntricas, um pouco deslocada para baixo)
            for (int i = SH; i >= 1; i--)
            {
                int a = (int)(16 * Math.Pow(1.0 - (double)i / SH, 2.2)) + 1;
                using (var sp = Rounded(new RectangleF(SH - i, SH - i + 5, W + 2 * i, H + 2 * i), 14 + i))
                using (var sb = new SolidBrush(Color.FromArgb(a, 0, 0, 0))) g.FillPath(sb, sp);
            }

            var card = new RectangleF(SH, SH, W, H);
            using (var cp = Rounded(card, 14))
            {
                using (var bg = new LinearGradientBrush(card, Color.FromArgb(250, 36, 37, 44), Color.FromArgb(250, 24, 25, 30), 90f))
                    g.FillPath(bg, cp);

                // Brilho da cor de destaque vindo da esquerda
                g.SetClip(cp);
                using (var glowPath = new GraphicsPath())
                {
                    glowPath.AddEllipse(SH - 70, SH - 40, 190, H + 80);
                    using (var glow = new PathGradientBrush(glowPath))
                    {
                        glow.CenterColor = Color.FromArgb(70, accent);
                        glow.SurroundColors = new[] { Color.FromArgb(0, accent) };
                        g.FillPath(glow, glowPath);
                    }
                }
                g.ResetClip();

                using (var border = new Pen(Color.FromArgb(38, 255, 255, 255), 1f)) g.DrawPath(border, cp);
            }

            // Círculo do ícone
            var circle = new RectangleF(SH + 18, SH + (H - 46) / 2f, 46, 46);
            using (var cb = new SolidBrush(Color.FromArgb(55, accent))) g.FillEllipse(cb, circle);
            using (var cpen = new Pen(Color.FromArgb(120, accent), 1.2f)) g.DrawEllipse(cpen, circle);
            using (var gf = Px(IconFont(), 17f))
            using (var gb = new SolidBrush(Lighten(accent, 0.25f)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(Glyph(icon), gf, gb, new RectangleF(circle.X, circle.Y + 1, circle.Width, circle.Height), sf);

            float tx = SH + 80, tw = W - 80 - 18;
            bool bar = percent >= 0;
            float ty = bar ? SH + 13 : SH + 20;
            using (var one = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                using (var tf = Px("Segoe UI Semibold", 11.5f))
                using (var tb = new SolidBrush(Color.FromArgb(245, 246, 248)))
                using (var sf2 = Px("Segoe UI", 9.25f))
                using (var sb2 = new SolidBrush(Color.FromArgb(165, 170, 182)))
                {
                    // texto comprido (sem barra): duas linhas, para não cortar com "..."
                    bool two = !bar && (subtitle.IndexOf('\n') >= 0 || g.MeasureString(subtitle, sf2).Width > tw);
                    if (two) ty = SH + 11;
                    g.DrawString(title, tf, tb, new RectangleF(tx, ty, tw, 24), one);
                    if (two) g.DrawString(subtitle, sf2, sb2, new RectangleF(tx, ty + 24, tw + 8, 36));
                    else g.DrawString(subtitle, sf2, sb2, new RectangleF(tx, ty + 24, tw, 20), one);
                }
            }

            if (bar)
            {
                // Barra de bateria
                var track = new RectangleF(tx, SH + H - 19, tw - 44, 6);
                using (var tp = Rounded(track, 3))
                using (var tbg = new SolidBrush(Color.FromArgb(45, 255, 255, 255))) g.FillPath(tbg, tp);
                float fw = Math.Max(6, track.Width * Math.Min(100, percent) / 100f);
                var fillR = new RectangleF(track.X, track.Y, fw, track.Height);
                using (var fp = Rounded(fillR, 3))
                using (var fb = new LinearGradientBrush(new RectangleF(fillR.X - 1, fillR.Y, fillR.Width + 2, fillR.Height), Lighten(accent, 0.2f), accent, 0f))
                    g.FillPath(fb, fp);
                using (var pf = Px("Segoe UI Semibold", 9f))
                using (var pb = new SolidBrush(Color.FromArgb(230, 232, 236)))
                using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                    g.DrawString((charging ? "⚡" : "") + percent + "%", pf, pb, new RectangleF(track.Right, track.Y - 8, 44, 22), sf);
            }
        }
        return bmp;
    }

    static Color Lighten(Color c, float k)
    {
        return Color.FromArgb(c.A, (int)(c.R + (255 - c.R) * k), (int)(c.G + (255 - c.G) * k), (int)(c.B + (255 - c.B) * k));
    }
}
