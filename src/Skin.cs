// Escolhe entre os dois visuais (v1.9): "8-bit" (PixelArt, padrão) e "Legacy" (LegacyArt, o clássico até a v1.8).
// O overlay e os avisos só conversam com esta classe: medidas, cores e imagens já prontas em pixels da tela.
using System;
using System.Collections.Generic;
using System.Drawing;

/// <summary>Cor de um aviso pelo significado; cada visual tem a sua versão.</summary>
public enum Tone { Blue, Red, Green, Amber, Gray }

public static class Skin
{
    public const int EightBit = 0, LegacyStyle = 1;
    public static bool Legacy;

    static int F { get { return PixelScale.Current; } }
    static float K { get { return LegacyArt.Scale(PixelScale.Current); } }
    static int S(int legacy, int pixel) { return Legacy ? (int)Math.Round(legacy * K) : pixel * F; }

    public static int OverlayW { get { return S(LegacyArt.OverlayW, PixelArt.OverlayW); } }
    public static int LineH { get { return S(LegacyArt.LineH, PixelArt.LineH); } }
    /// <summary>Transparência do overlay inteiro (o 8-bit já tem a transparência no fundo, com o texto opaco).</summary>
    public static byte OverlayAlpha { get { return (byte)(Legacy ? 217 : 255); } }

    public static int ToastW { get { return S(LegacyArt.ToastW, PixelArt.ToastW); } }
    public static int ToastH { get { return S(LegacyArt.ToastH, PixelArt.ToastH); } }
    /// <summary>Sobra transparente em volta do cartão (sombra do Legacy).</summary>
    public static int Shadow { get { return S(LegacyArt.Shadow, 0); } }
    public static int Margin { get { return S(LegacyArt.Margin, PixelArt.Margin); } }
    public static int Gap { get { return S(LegacyArt.Gap, PixelArt.Gap); } }
    public static int Slide { get { return S(18, 9); } }

    public static Color Accent(Tone t)
    {
        switch (t)
        {
            case Tone.Blue: return Legacy ? Color.FromArgb(0x3D, 0x8B, 0xFF) : PixelArt.Blue;
            case Tone.Red: return Legacy ? Color.FromArgb(0xFF, 0x5A, 0x5F) : PixelArt.Red;
            case Tone.Green: return Legacy ? Color.FromArgb(0x34, 0xC7, 0x59) : PixelArt.Green;
            case Tone.Amber: return Legacy ? Color.FromArgb(0xF5, 0xA6, 0x23) : PixelArt.Amber;
            default: return Legacy ? Color.FromArgb(0x8A, 0x8F, 0x98) : PixelArt.Gray;
        }
    }

    public static Color Level(int pct, bool plugged) { return Legacy ? LegacyArt.Level(pct, plugged) : PixelArt.Level(pct, plugged); }

    public static Bitmap Overlay(IList<PixelRow> rows)
    {
        return Legacy ? LegacyArt.Overlay(rows, OverlayW, LineH, K) : PixelArt.Overlay(rows).Upscale(F);
    }

    public static Bitmap Toast(PixelIcon icon, Tone tone, string title, string sub, int percent, bool charging)
    {
        return Legacy ? LegacyArt.Toast(icon, Accent(tone), title, sub, percent, charging, ToastW, ToastH, Shadow, K)
                      : PixelArt.Toast(icon, Accent(tone), title, sub, percent).Upscale(F);
    }
}
