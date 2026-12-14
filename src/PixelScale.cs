// Tamanho da arte em pixels (v1.9). Tudo é desenhado numa grade pequena e ampliado por um número INTEIRO,
// para os "pixels" ficarem sempre quadrados e nítidos: 2x em Full HD, 3x em Quad HD, 4x em 4K.
using System;
using System.Drawing;
using System.Runtime.InteropServices;

public static class PixelScale
{
    public const int Auto = 0, FullHD = 1, QuadHD = 2, UltraHD = 3;

    /// <summary>Ampliação em uso e área útil da tela principal (lidas por Refresh; overlay e avisos usam os mesmos valores).</summary>
    public static int Current = 2;
    public static Rectangle WorkArea;
    /// <summary>Escala do Windows na tela principal, em DPI (96 = 100%, 288 = 300%). Só o menu e o ícone da bandeja usam.</summary>
    public static int Dpi = 96;

    /// <summary>
    /// Ampliação para uma tela de width x height pixels de verdade. No automático vale o lado menor (serve para
    /// ultrawide e monitor em pé): Full HD (e menores) = 2x, 1440 = 3x, 2160 = 4x. Nunca menos que 2x (1x seria ilegível).
    /// </summary>
    public static int Factor(int mode, int width, int height)
    {
        if (mode == FullHD) return 2;
        if (mode == QuadHD) return 3;
        if (mode == UltraHD) return 4;
        int side = Math.Min(width, height);
        if (side <= 0) return 2;
        return Math.Max(2, Math.Min(8, (side + 270) / 540));
    }

    /// <summary>Relê a tela principal. Devolve true se a ampliação, a área útil ou a escala do Windows mudou.</summary>
    public static bool Refresh(int mode)
    {
        Rectangle bounds, work;
        if (!Primary(out bounds, out work)) return false;
        int f = Factor(mode, bounds.Width, bounds.Height);
        int dpi = PrimaryDpi();
        if (f == Current && work == WorkArea && dpi == Dpi) return false;
        Current = f;
        WorkArea = work;
        Dpi = dpi;
        return true;
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);

    // Direto do Windows: o Screen do .NET guarda os valores e pode estar velho logo depois de trocar de tela.
    static bool Primary(out Rectangle bounds, out Rectangle work)
    {
        bounds = work = Rectangle.Empty;
        var mi = new MONITORINFO();
        mi.cbSize = Marshal.SizeOf(mi);
        if (!GetMonitorInfo(MonitorFromPoint(new POINT(), 1 /* DEFAULTTOPRIMARY */), ref mi)) return false;
        bounds = Rectangle.FromLTRB(mi.rcMonitor.L, mi.rcMonitor.T, mi.rcMonitor.R, mi.rcMonitor.B);
        work = Rectangle.FromLTRB(mi.rcWork.L, mi.rcWork.T, mi.rcWork.R, mi.rcWork.B);
        return bounds.Width > 0 && bounds.Height > 0;
    }

    static int PrimaryDpi()
    {
        try
        {
            uint x, y;
            if (GetDpiForMonitor(MonitorFromPoint(new POINT(), 1), 0, out x, out y) == 0 && x > 0) return (int)x;
        }
        catch { } // Windows 7/8.0: sem shcore
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return (int)g.DpiX;
    }

    /// <summary>Tamanho do ícone da bandeja na escala atual: 16 em 100%, 24 em 150%, 48 em 300%.</summary>
    public static int TrayIconSize { get { return Math.Max(16, 16 * Dpi / 96); } }
}
