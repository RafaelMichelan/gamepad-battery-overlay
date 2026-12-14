// Janela com transparência por pixel: guarda a imagem e entrega ao Windows posição + tamanho + imagem de uma vez.
// Usada pelo overlay e pelos avisos.
using System;
using System.Drawing;
using System.Runtime.InteropServices;

public sealed class LayeredSurface : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

    IntPtr screenDc, memDc, hBmp, oldBmp;
    Size size;

    public LayeredSurface()
    {
        screenDc = GetDC(IntPtr.Zero);
        memDc = CreateCompatibleDC(screenDc);
    }

    /// <summary>Troca a imagem (e libera o Bitmap recebido).</summary>
    public void SetBitmap(Bitmap bmp)
    {
        using (bmp)
        {
            if (memDc == IntPtr.Zero) return; // já liberada
            IntPtr nb = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr prev = SelectObject(memDc, nb);
            if (hBmp == IntPtr.Zero) oldBmp = prev; else DeleteObject(hBmp);
            hBmp = nb;
            size = bmp.Size;
        }
    }

    public bool Present(IntPtr hwnd, int x, int y, byte alpha)
    {
        if (hBmp == IntPtr.Zero) return false;
        var dst = new POINT { X = x, Y = y };
        var sz = new SIZE { cx = size.Width, cy = size.Height };
        var src = new POINT();
        var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
        return UpdateLayeredWindow(hwnd, screenDc, ref dst, ref sz, memDc, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
    }

    public void Dispose()
    {
        if (memDc != IntPtr.Zero) { if (hBmp != IntPtr.Zero) SelectObject(memDc, oldBmp); DeleteDC(memDc); memDc = IntPtr.Zero; }
        if (hBmp != IntPtr.Zero) { DeleteObject(hBmp); hBmp = IntPtr.Zero; }
        if (screenDc != IntPtr.Zero) { ReleaseDC(IntPtr.Zero, screenDc); screenDc = IntPtr.Zero; }
    }
}
