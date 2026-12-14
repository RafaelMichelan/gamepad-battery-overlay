// Aviso na tela: cartão com transparência por pixel, animação de entrada deslizando e saída com fade.
// O desenho vem do visual escolhido (Skin: 8-bit ou Legacy). O clique passa através dele.
using System;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;

public class ToastWindow : Form
{
    const int InMs = 320, HoldMs = 4000, OutMs = 380, QuickOutMs = 160;
    const int MaxToasts = 4;

    // Pilha das notificações na tela (índice 0 = mais perto do overlay). A posição de cada uma é
    // recalculada a cada quadro: quando uma sai ou o overlay muda de altura, as outras deslizam
    // para o lugar certo, sem nunca ficarem uma por cima da outra.
    static readonly List<ToastWindow> stack = new List<ToastWindow>();
    /// <summary>Altura atual do overlay em pixels da tela (0 se oculto): as notificações aparecem logo depois dele.</summary>
    public static int OverlayHeight;

    readonly Timer timer = new Timer { Interval = 15 };
    readonly string group, corner;
    DateTime t0 = DateTime.Now;
    readonly LayeredSurface surface = new LayeredSurface();
    Func<Bitmap> render;   // desenha o conteúdo no visual e no tamanho atuais
    double curY = double.NaN;
    bool closing, leaving;
    DateTime leaveStart;
    int leaveMs;

    /// <summary>
    /// Mostra uma notificação. Se já existir uma do mesmo <paramref name="group"/> na tela, ela é
    /// atualizada no lugar (em vez de empilhar outra) e o tempo de exibição recomeça.
    /// </summary>
    public static void ShowToast(PixelIcon icon, Tone tone, string title, string subtitle, int percent, bool charging, string corner, string group = null)
    {
        if (group != null)
            foreach (ToastWindow existing in stack)
                if (existing.group == group && !existing.leaving)
                {
                    existing.Replace(icon, tone, title, subtitle, percent, charging);
                    return;
                }

        // Limite de notificações: as mais antigas saem rapidinho
        int alive = 0;
        foreach (ToastWindow s in stack) if (!s.leaving) alive++;
        for (int i = 0; i < stack.Count && alive >= MaxToasts; i++)
            if (!stack[i].leaving) { stack[i].BeginLeave(QuickOutMs); alive--; }
        // Em rajadas, as que estão saindo podem se acumular: nunca passa de MaxToasts + 1 cartões na tela
        while (stack.Count > MaxToasts)
        {
            ToastWindow oldest = stack.Find(t => t.leaving) ?? stack[0];
            oldest.Close(); // OnFormClosed tira da pilha
            if (stack.Contains(oldest)) stack.Remove(oldest);
        }

        var toast = new ToastWindow(icon, tone, title, subtitle, percent, charging, corner, group);
        stack.Add(toast);
        toast.Show();
    }

    ToastWindow(PixelIcon icon, Tone tone, string title, string subtitle, int percent, bool charging, string corner, string group)
    {
        this.group = group;
        this.corner = corner;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Size = new Size(Skin.ToastW + 2 * Skin.Shadow, Skin.ToastH + 2 * Skin.Shadow);
        Location = new Point(BaseX(), (int)TargetY() + DirY * Skin.Slide);
        SetContent(icon, tone, title, subtitle, percent, charging);
        timer.Tick += Animate;
    }

    void SetContent(PixelIcon icon, Tone tone, string title, string subtitle, int percent, bool charging)
    {
        render = () => Skin.Toast(icon, tone, title, subtitle, percent, charging);
        Redraw();
    }

    void Redraw()
    {
        surface.SetBitmap(render());
        dirty = true;
    }

    /// <summary>Troca de visual: tira os avisos da tela (as frases de um visual podem não caber no outro).</summary>
    public static void CloseAll()
    {
        foreach (ToastWindow t in stack.ToArray()) t.Close();
        stack.Clear();
    }

    /// <summary>O visual ou o tamanho mudou: redesenha os avisos que estão na tela.</summary>
    public static void RefreshAll()
    {
        foreach (ToastWindow t in stack) { t.curY = double.NaN; t.Redraw(); }
    }

    void Replace(PixelIcon icon, Tone tone, string title, string subtitle, int percent, bool charging)
    {
        SetContent(icon, tone, title, subtitle, percent, charging);
        // continua visível pelo tempo inteiro, sem repetir a animação de entrada
        if ((DateTime.Now - t0).TotalMilliseconds > InMs) t0 = DateTime.Now.AddMilliseconds(-InMs);
    }

    void BeginLeave(int ms)
    {
        if (leaving) return;
        leaving = true;
        leaveStart = DateTime.Now;
        leaveMs = ms;
    }

    int DirY { get { return corner.StartsWith("B") ? 1 : -1; } }

    static int BaseX(string corner)
    {
        Rectangle wa = PixelScale.WorkArea;
        return corner.EndsWith("L") ? wa.Left + Skin.Margin - Skin.Shadow : wa.Right - Skin.Margin - Skin.ToastW - Skin.Shadow;
    }
    int BaseX() { return BaseX(corner); }

    // Posição de destino pela ordem na pilha (logo abaixo do overlay, ou acima nos cantos de baixo)
    double TargetY()
    {
        Rectangle wa = PixelScale.WorkArea;
        int idx = Math.Max(0, stack.IndexOf(this));
        int gap = (OverlayHeight > 0 ? OverlayHeight + Skin.Gap : 0) + idx * (Skin.ToastH + Skin.Gap);
        return corner.StartsWith("B") ? wa.Bottom - Skin.Margin - gap - Skin.ToastH - Skin.Shadow : wa.Top + Skin.Margin + gap - Skin.Shadow;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80000 /* LAYERED */ | 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */ | 0x8 /* TOPMOST */;
            return cp;
        }
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Present(0, (int)TargetY() + DirY * Skin.Slide);
        timer.Start();
    }

    static double EaseOut(double t) { t = Math.Max(0, Math.Min(1, t)); return 1 - Math.Pow(1 - t, 3); }

    void Animate(object sender, EventArgs e)
    {
        // desliza suavemente até a posição da pilha
        double target = TargetY();
        if (double.IsNaN(curY)) curY = target;
        else
        {
            double d = target - curY;
            curY = Math.Abs(d) < 0.5 ? target : curY + d * 0.22;
        }

        double ms = (DateTime.Now - t0).TotalMilliseconds;
        if (!leaving && ms >= InMs + HoldMs) BeginLeave(OutMs);

        double alpha = 1, offset = 0;
        if (ms < InMs)
        {
            double p = EaseOut(ms / InMs);
            alpha = p;
            offset = DirY * Skin.Slide * (1 - p);
        }
        if (leaving)
        {
            double p = Math.Min(1, (DateTime.Now - leaveStart).TotalMilliseconds / leaveMs);
            if (p >= 1) { Close(); return; }
            alpha = Math.Min(alpha, 1 - p);
            offset += DirY * Skin.Slide / 3 * p;
        }
        Present((byte)(255 * alpha), (int)Math.Round(curY + offset));
    }

    int lastAlpha = -1, lastY = int.MinValue, lastX = int.MinValue;
    bool dirty = true;   // conteúdo trocado (Replace): precisa redesenhar mesmo parado

    void Present(byte alpha, int y)
    {
        if (closing || IsDisposed) return;
        int x = BaseX();
        if (!dirty && alpha == lastAlpha && y == lastY && x == lastX) return; // nada mudou: não redesenha
        dirty = false; lastAlpha = alpha; lastY = y; lastX = x;
        surface.Present(Handle, x, y, alpha);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        closing = true;
        timer.Stop();
        timer.Dispose();
        surface.Dispose();
        stack.Remove(this);
        base.OnFormClosed(e);
        Dispose();
    }
}
