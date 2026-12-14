// Visual 8-bit (v1.9): fonte, ícones, overlay e avisos desenhados pixel a pixel numa grade pequena.
// Nada aqui depende do tamanho da tela: quem amplia (2x, 3x, 4x) é o Upscale, sem suavizar.
// Fonte e desenhos próprios deste projeto.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>Fonte em pixels: só maiúsculas, 7 de altura, largura variável. Acentos ficam até 3 px acima e o cedilha 2 abaixo.</summary>
public static class PixelFont
{
    public const int Height = 7;
    static readonly Dictionary<char, string[]> glyphs = new Dictionary<char, string[]>();

    static void Def(char c, string rows) { glyphs[c] = rows.Split('/'); }

    static PixelFont()
    {
        Def('A', ".##./#..#/#..#/####/#..#/#..#/#..#"); Def('B', "###./#..#/#..#/###./#..#/#..#/###.");
        Def('C', ".###/#.../#.../#.../#.../#.../.###"); Def('D', "###./#..#/#..#/#..#/#..#/#..#/###.");
        Def('E', "####/#.../#.../###./#.../#.../####"); Def('F', "####/#.../#.../###./#.../#.../#...");
        Def('G', ".###/#.../#.../#.##/#..#/#..#/.###"); Def('H', "#..#/#..#/#..#/####/#..#/#..#/#..#");
        Def('I', "###/.#./.#./.#./.#./.#./###");        Def('J', "..##/...#/...#/...#/...#/#..#/.##.");
        Def('K', "#..#/#.#./##../##../#.#./#..#/#..#"); Def('L', "#.../#.../#.../#.../#.../#.../####");
        Def('M', "#...#/##.##/#.#.#/#.#.#/#...#/#...#/#...#"); Def('N', "#..#/##.#/##.#/#.##/#.##/#..#/#..#");
        Def('O', ".##./#..#/#..#/#..#/#..#/#..#/.##."); Def('P', "###./#..#/#..#/###./#.../#.../#...");
        Def('Q', ".##./#..#/#..#/#..#/#..#/#.#./.#.#"); Def('R', "###./#..#/#..#/###./#.#./#..#/#..#");
        Def('S', ".###/#.../#.../.##./...#/...#/###."); Def('T', "#####/..#../..#../..#../..#../..#../..#..");
        Def('U', "#..#/#..#/#..#/#..#/#..#/#..#/.##."); Def('V', "#...#/#...#/#...#/.#.#./.#.#./..#../..#..");
        Def('W', "#...#/#...#/#...#/#.#.#/#.#.#/##.##/#...#"); Def('X', "#..#/#..#/.##./.##./.##./#..#/#..#");
        Def('Y', "#...#/#...#/.#.#./..#../..#../..#../..#.."); Def('Z', "####/...#/..#./.##./.#../#.../####");
        Def('0', ".##./#..#/#..#/#..#/#..#/#..#/.##."); Def('1', ".#./##./.#./.#./.#./.#./###");
        Def('2', ".##./#..#/...#/..#./.#../#.../####"); Def('3', "###./...#/...#/.##./...#/...#/###.");
        Def('4', "#..#/#..#/#..#/####/...#/...#/...#"); Def('5', "####/#.../###./...#/...#/#..#/.##.");
        Def('6', ".##./#.../#.../###./#..#/#..#/.##."); Def('7', "####/...#/...#/..#./..#./.#../.#..");
        Def('8', ".##./#..#/#..#/.##./#..#/#..#/.##."); Def('9', ".##./#..#/#..#/.###/...#/...#/.##.");
        Def('%', "##...#/##..#./...#../..#.../.#..../#..##./...##."); Def('+', ".../.../.#./###/.#./.../...");
        Def('-', ".../.../.../###/.../.../...");        Def('.', "././././././#");
        Def(',', "../../../../../.#/#.");                Def(':', "././#/./#/./.");
        Def('·', "./././#/././.");     Def('(', ".#/#./#./#./#./#./.#");
        Def(')', "#./.#/.#/.#/.#/.#/#.");                Def('/', "..#/..#/.#./.#./.#./#../#..");
        Def('?', ".##./#..#/...#/..#./.#../..../.#.."); Def('!', "#/#/#/#/#/./#");
        Def('\'', "#/#/././././.");   Def('^', ".#./#.#/.../.../.../.../...");
        Def(' ', "../../../../../../..");
    }

    /// <summary>A fonte tem o desenho deste caractere (acentos contam)? O que não tem sai como "?".</summary>
    public static bool Has(char c)
    {
        foreach (char d in Prepare(c.ToString()))
            if (IsMark(d) ? "̧̀́̂̃".IndexOf(d) < 0 : !glyphs.ContainsKey(d)) return false;
        return true;
    }

    static bool IsMark(char c) { return CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark; }
    static string Prepare(string s) { return s.ToUpperInvariant().Normalize(NormalizationForm.FormD); }
    static string[] Glyph(char c) { string[] g; return glyphs.TryGetValue(c, out g) ? g : glyphs['?']; }

    public static int Width(string s)
    {
        int w = 0;
        foreach (char c in Prepare(s)) if (!IsMark(c)) w += Glyph(c)[0].Length + 1;
        return Math.Max(0, w - 1);
    }

    /// <summary>Escreve com o topo das maiúsculas em y.</summary>
    public static void Draw(Canvas b, string s, int x, int y, Color c)
    {
        int px = x; // início da última letra: o acento vai em cima dela
        foreach (char ch in Prepare(s))
        {
            switch (ch)
            {
                case '́': b.Dot(px + 2, y - 3, c); b.Dot(px + 1, y - 2, c); continue; // agudo
                case '̀': b.Dot(px + 1, y - 3, c); b.Dot(px + 2, y - 2, c); continue; // crase
                case '̂': b.Dot(px + 1, y - 3, c); b.Dot(px + 2, y - 3, c); b.Dot(px, y - 2, c); b.Dot(px + 3, y - 2, c); continue; // circunflexo
                case '̃': b.Dot(px + 1, y - 3, c); b.Dot(px + 3, y - 3, c); b.Dot(px, y - 2, c); b.Dot(px + 2, y - 2, c); continue; // til
                case '̧': b.Dot(px + 2, y + 7, c); b.Dot(px + 1, y + 8, c); continue; // cedilha
            }
            if (IsMark(ch)) continue;
            string[] g = Glyph(ch);
            px = x;
            b.Sprite(g, x, y, c, c);
            x += g[0].Length + 1;
        }
    }
}

/// <summary>Folha de pixels da grade pequena. Vira imagem já ampliada com Upscale.</summary>
public class Canvas
{
    public readonly int W, H;
    readonly int[] px;
    public Canvas(int w, int h) { W = w; H = h; px = new int[w * h]; }

    public void Dot(int x, int y, Color c) { if (x >= 0 && y >= 0 && x < W && y < H) px[y * W + x] = c.ToArgb(); }
    public Color Get(int x, int y) { return Color.FromArgb(px[y * W + x]); }
    public void Fill(int x, int y, int w, int h, Color c) { for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) Dot(i, j, c); }

    /// <summary>'#' = cor principal, 'o' = segunda cor, o resto não pinta.</summary>
    public void Sprite(string[] rows, int x, int y, Color main, Color second)
    {
        for (int j = 0; j < rows.Length; j++)
            for (int i = 0; i < rows[j].Length; i++)
                if (rows[j][i] == '#') Dot(x + i, y + j, main);
                else if (rows[j][i] == 'o') Dot(x + i, y + j, second);
    }

    /// <summary>Cada pixel da grade vira um quadrado de f x f, sem suavizar.</summary>
    public Bitmap Upscale(int f)
    {
        var bmp = new Bitmap(W * f, H * f, PixelFormat.Format32bppArgb);
        BitmapData d = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var row = new int[W * f];
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < row.Length; x++) row[x] = px[y * W + x / f];
            for (int k = 0; k < f; k++) Marshal.Copy(row, 0, new IntPtr(d.Scan0.ToInt64() + (long)(y * f + k) * d.Stride), row.Length);
        }
        bmp.UnlockBits(d);
        return bmp;
    }
}

public enum PixelIcon { Pad, Bolt, Battery, Warning, EyeOn, EyeOff, Text }

/// <summary>Uma linha do overlay: Label (ex.: "USB mode") no lugar da bateria, ou bateria + %. Percent &lt; 0 = leitura falhou ("?").</summary>
public struct PixelRow { public string Tag, Label; public int Percent; public bool Charging, Full; }

public static class PixelArt
{
    // Medidas na grade (multiplicar por PixelScale.Current para ter pixels da tela)
    public const int OverlayW = 80, LineH = 15;      // overlay: largura e altura de cada controle
    public const int ToastW = 180, ToastH = 44;      // aviso
    public const int Margin = 6, Gap = 5;            // distância da borda da tela e entre avisos
    const int TextX = 31, TextW = ToastW - TextX - 6; // área de texto do aviso

    static readonly Color Panel = Color.FromArgb(225, 16, 17, 24), Card = Color.FromArgb(242, 16, 17, 24), Hole = Color.FromArgb(255, 16, 17, 24);
    static readonly Color Ink = Color.FromArgb(244, 244, 248), Dim = Color.FromArgb(160, 165, 182), Off = Color.FromArgb(58, 61, 76);
    public static readonly Color Blue = Color.FromArgb(77, 166, 255), Green = Color.FromArgb(84, 216, 104), Amber = Color.FromArgb(248, 184, 56),
                                 Red = Color.FromArgb(248, 80, 72), Gray = Color.FromArgb(138, 143, 152);

    static readonly string[] SmallBolt = "...##/..##./.##../#####/..##./.##../##...".Split('/');
    static readonly string[][] Icons = {
        /* Pad */     "..####....####../.##############./################/##o###.##.###o##/#ooo##....##o#o#/##o###.##.###o##/################/################/#####......#####/####........####/.##..........##.".Split('/'),
        /* Bolt */    ".......####../......####.../.....####..../....####...../...####....../########...../.########..../....####...../...####....../..###......../.##........../#............".Split('/'),
        /* Battery */ ".############../#............#./#.##.##.##.#.#./#.##.##.##.#.##/#.##.##.##.#.##/#.##.##.##.#.##/#.##.##.##.#.#./#............#./.############..".Split('/'),
        /* Warning */ ".......##......./......####....../......####....../.....##oo##...../.....##oo##...../....###oo###..../....###oo###..../...####oo####.../...##########.../..#####oo#####../..#####oo#####../.##############.".Split('/'),
        /* EyeOn */   ".....######...../...##......##.../..#....##....#../.#....####....#./#.....####.....#/.#....####....#./..#....##....#../...##......##.../.....######.....".Split('/'),
        /* EyeOff */  "#..............#/##............##/.###........###./...##########.../..#..######..#../.#...#....#...#./.....#....#.....".Split('/'),
        /* Text */    ".##############./################/##oooooooooo####/################/##oooooooooooo##/################/##ooooooo#######/################/.##############./...###........../...##.........../...#............".Split('/'),
    };

    /// <summary>Cor do nível: azul no cabo, verde acima de 50%, amarelo acima de 20%, vermelho até 20%.</summary>
    public static Color Level(int pct, bool plugged) { return plugged ? Blue : pct > 50 ? Green : pct > 20 ? Amber : Red; }

    /// <summary>Blocos acesos de n: 0% = nenhum, qualquer valor acima de 0 = pelo menos 1, só cheio de verdade no último.</summary>
    public static int Blocks(int pct, int n) { return pct <= 0 ? 0 : Math.Min(n, (int)Math.Ceiling(pct * n / 100.0)); }

    // Fundo com os cantos em degrau
    static void Box(Canvas b, Color bg)
    {
        b.Fill(0, 0, b.W, b.H, bg);
        for (int i = 0; i < 2; i++)
            for (int j = 0; i + j < 2; j++)
            {
                b.Dot(i, j, Color.Transparent); b.Dot(b.W - 1 - i, j, Color.Transparent);
                b.Dot(i, b.H - 1 - j, Color.Transparent); b.Dot(b.W - 1 - i, b.H - 1 - j, Color.Transparent);
            }
    }

    public static Canvas Overlay(IList<PixelRow> rows)
    {
        var b = new Canvas(OverlayW, Math.Max(1, rows.Count) * LineH);
        Box(b, Panel);
        for (int i = 0; i < rows.Count; i++)
        {
            PixelRow r = rows[i];
            int y = i * LineH + 4;
            PixelFont.Draw(b, r.Tag, 4, y, Dim);
            if (r.Label != null) { PixelFont.Draw(b, r.Label, OverlayW - 5 - PixelFont.Width(r.Label), y, Ink); continue; }

            // bateria com moldura e 5 blocos (x 27 a 45), raio numa coluna própria (x 48 a 52), % à direita
            bool plugged = r.Charging || r.Full;
            const int bx = 27;
            b.Fill(bx + 1, y - 1, 16, 1, Ink); b.Fill(bx + 1, y + 7, 16, 1, Ink);
            b.Fill(bx, y, 1, 7, Ink); b.Fill(bx + 17, y, 1, 7, Ink); b.Fill(bx + 18, y + 2, 1, 3, Ink);
            int on = Blocks(r.Percent, 5);
            for (int k = 0; k < 5; k++) b.Fill(bx + 2 + k * 3, y + 1, 2, 5, k < on ? Level(r.Percent, plugged) : Off);
            if (r.Charging) b.Sprite(SmallBolt, 48, y, Blue, Blue);
            string t = r.Percent < 0 ? "?" : r.Percent + "%";
            PixelFont.Draw(b, t, OverlayW - 5 - PixelFont.Width(t), y, r.Percent >= 0 && r.Percent <= 20 && !plugged ? Red : Ink);
        }
        return b;
    }

    static string Clean(string s)
    {
        while (s.Contains("  ")) s = s.Replace("  ", " "); // os textos usam dois espaços em volta do "·": na fonte de pixel, um basta
        return s;
    }

    // Corta com "..." o que não couber (rede de segurança: o teste P2 garante que os textos do programa cabem inteiros)
    static string Trim(string s, int width)
    {
        if (PixelFont.Width(s) <= width) return s;
        while (s.Length > 0 && PixelFont.Width(s + "...") > width) s = s.Substring(0, s.Length - 1).TrimEnd();
        return s + "...";
    }

    /// <summary>Quebra o texto em linhas que cabem em width: respeita as quebras pedidas (\n) e depois quebra entre palavras.</summary>
    public static List<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        foreach (string part in Clean(text ?? "").Split('\n'))
        {
            string line = "";
            foreach (string word in part.Trim().Split(' '))
            {
                string next = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && PixelFont.Width(next) > width) { lines.Add(line); line = word; } else line = next;
            }
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>O aviso cabe inteiro? Título em 1 linha; texto em 1 linha se houver barra de bateria, senão até 2.</summary>
    public static bool Fits(string title, string sub, bool bar)
    {
        if (PixelFont.Width(Clean(title)) > TextW) return false;
        List<string> l = Wrap(sub, TextW);
        foreach (string s in l) if (PixelFont.Width(s) > TextW) return false;
        return l.Count <= (bar ? 1 : 2);
    }

    /// <summary>Aviso. percent &lt; 0 = sem barra de bateria.</summary>
    public static Canvas Toast(PixelIcon icon, Color accent, string title, string sub, int percent)
    {
        var b = new Canvas(ToastW, ToastH);
        Box(b, Card);
        b.Fill(0, 2, 2, ToastH - 4, accent); // faixa da cor do aviso

        string[] art = Icons[(int)icon];
        b.Sprite(art, 8 + (16 - art[0].Length) / 2, (ToastH - art.Length) / 2, accent, Hole);

        bool bar = percent >= 0;
        int max = bar ? 1 : 2;
        List<string> lines = Wrap(sub, TextW);
        if (lines.Count > max) { lines[max - 1] = lines[max - 1] + " " + string.Join(" ", lines.GetRange(max, lines.Count - max).ToArray()); lines.RemoveRange(max, lines.Count - max); }
        int y = bar ? 8 : lines.Count > 1 ? 6 : 12;
        PixelFont.Draw(b, Trim(Clean(title), TextW), TextX, y, Ink);
        foreach (string s in lines) { y += 12; PixelFont.Draw(b, Trim(s, TextW), TextX, y, Dim); }

        if (bar)
        {
            percent = Math.Min(100, percent);
            int on = Blocks(percent, 20);
            for (int i = 0; i < 20; i++) b.Fill(TextX + i * 6, 33, 5, 4, i < on ? accent : Off);
            string t = percent + "%";
            PixelFont.Draw(b, t, ToastW - 6 - PixelFont.Width(t), 31, Ink);
        }
        return b;
    }
}
