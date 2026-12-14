// Overlay da bateria (DualSense e DualShock 4): janelinha sempre no topo, uma linha por controle,
// com o clique passando através dela, mais o ícone na bandeja com o menu de opções.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

public class OverlayForm : Form
{
    static string RegKey = @"Software\GamepadBatteryOverlay";   // até a v1.5: Software\DualSenseOverlay (migrado, ver Settings.cs)
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunName = "GamepadBatteryOverlay";

    [StructLayout(LayoutKind.Sequential)]
    struct DEV_BROADCAST_DEVICEINTERFACE { public int dbcc_size; public int dbcc_devicetype; public int dbcc_reserved; public Guid dbcc_classguid; public short dbcc_name; }
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr RegisterDeviceNotification(IntPtr h, ref DEV_BROADCAST_DEVICEINTERFACE f, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    static readonly Guid HidGuid = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");

    // ---- estado (acessado só na thread da interface, exceto activePaths) ----
    readonly object sync = new object();
    readonly HashSet<string> activePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // leitores rodando
    readonly Dictionary<string, BatteryState> devices = new Dictionary<string, BatteryState>(StringComparer.OrdinalIgnoreCase); // por caminho HID
    Dictionary<string, BatteryState> current = new Dictionary<string, BatteryState>(); // por controle (MAC)
    readonly Dictionary<string, BatteryState> known = new Dictionary<string, BatteryState>(); // último estado avisado
    readonly Dictionary<string, System.Windows.Forms.Timer> pendingDisconnect = new Dictionary<string, System.Windows.Forms.Timer>();
    readonly HashSet<string> lowWarned = new HashSet<string>();
    readonly List<string> order = new List<string>();   // ordem de conexão = ordem das linhas
    List<BatteryState> lines = new List<BatteryState>();
    volatile int removalGen;

    // ---- opções ----
    string corner;
    bool onlyLow, notify, forceLow, userHidden, allowShow, sounds;
    static bool tempVisibility; // --overlay-visivel e modos de teste: começa visível e não salva o mostrar/ocultar
    static bool mute;          // --mudo: sem som (usado pela suíte de testes)
    ToolStripMenuItem miSounds;
    volatile bool btnToggle;
    static bool simulateLow;   // --teste-bateria-baixa: finge 5% e começa com o overlay desligado

    NotifyIcon tray;
    IntPtr trayIconHandle = IntPtr.Zero;
    ToolStripMenuItem miShow, miOnlyLow, miForceLow, miNotify, miBtn, miStartup;
    readonly ToolStripMenuItem[] cornerItems = new ToolStripMenuItem[4];
    static readonly string[] Corners = { "TR", "TL", "BR", "BL" };
    static string[] CornerNames
    {
        get
        {
            return Lang.En ? new[] { "Top right", "Top left", "Bottom right", "Bottom left" }
                           : new[] { "Superior direito", "Superior esquerdo", "Inferior direito", "Inferior esquerdo" };
        }
    }

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;

        using (var k = Registry.CurrentUser.CreateSubKey(RegKey))
        {
            corner = k.GetValue("Corner") as string ?? "TR";
            onlyLow = ReadInt(k, "OnlyLow", 0) == 1;
            userHidden = !tempVisibility && ReadInt(k, "OverlayHidden", 0) == 1; // "Mostrar overlay" desmarcado na última vez (v1.8)
            notify = ReadInt(k, "Notify", 1) == 1;
            sounds = ReadInt(k, "Sounds", 1) == 1;
            startupNotice = ReadInt(k, "StartupNotice", 1) == 1;
            btnToggle = ReadInt(k, "MuteToggle", 1) == 1;
            Shortcut.Combo = Shortcut.Valid(ReadInt(k, "ShortcutCombo", Shortcut.Sticks)); // PS4 e Xbox: 0 L3+R3, 1 Share+Options, 2 L1+R1+Share
            Shortcut.Hold = ReadInt(k, "ShortcutHold", 0) == 1;
            forceLow = ReadInt(k, "ForceLow", 1) == 1;
            Skin.Legacy = (styleOverride >= 0 ? styleOverride : ReadInt(k, "Style", Skin.EightBit)) == Skin.LegacyStyle; // visual: 0 = 8-bit, 1 = Legacy
            sizeMode = sizeOverride >= 0 ? sizeOverride : ReadInt(k, "Size", PixelScale.Auto); // 0 automático, 1 Full HD, 2 Quad HD, 3 4K
            if (sizeMode < PixelScale.Auto || sizeMode > PixelScale.UltraHD) sizeMode = PixelScale.Auto;
            SoundFx.Legacy = ReadInt(k, "SoundStyle", 0) == 1; // sons: 0 = 8-bit, 1 = Legacy
            PadHid.LegacyScale = ReadInt(k, "BatteryScale", 0) == 1; // 0 = corrigida (0-8), 1 = antiga (0-10)
            Lang.Apply(langOverride ?? (k.GetValue("Language", "") as string)); // "pt", "en" ou vazio (= idioma do Windows)
            rtssMode = rtssModeOverride >= 0 ? rtssModeOverride : ReadInt(k, "Rtss", RtssFullscreenOnly); // 0 desligado, 1 só tela cheia exclusiva, 2 sempre
            if (rtssMode < RtssOff || rtssMode > RtssAlways) rtssMode = RtssFullscreenOnly;
        }

        PixelScale.Refresh(sizeMode);
        BuildTray();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged; // tema claro/escuro: redesenha o ícone

        var topTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        topTimer.Tick += (s, e) => { RefreshScale(false); if (Visible) SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, 0x0013 /* NOSIZE|NOMOVE|NOACTIVATE */); };
        topTimer.Start();

        rtss = new RtssOsd(rtssMappingOverride ?? RtssOsd.DefaultMapping);
        var rtssTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        rtssTimer.Tick += (s, e) => RtssTick();
        rtssTimer.Start();

        CreateHandle(); // precisa existir antes das threads usarem BeginInvoke

        // varredura de garantia (a principal vem do aviso WM_DEVICECHANGE)
        var scanTimer = new System.Windows.Forms.Timer { Interval = 10000 };
        scanTimer.Tick += (s, e) => Scan();
        scanTimer.Start();
        watchdog = new System.Threading.Timer(Watchdog, null, 250, 250);
        SoundFx.Preload(); // gera os sons agora (poucos ms) para o primeiro aviso não atrasar
        new Thread(XboxLoop) { IsBackground = true, Name = "xbox" }.Start();
        new Thread(XboxButtonsLoop) { IsBackground = true, Name = "xbox botões" }.Start();
        Scan();
    }

    // Janela que não rouba foco, não aparece no Alt+Tab e deixa o mouse passar.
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

    protected override void SetVisibleCore(bool value)
    {
        if (!allowShow) value = false; // começa escondido até a primeira leitura
        base.SetVisibleCore(value);
    }

    void Post(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch { } }

    // =====================================================================================
    //  Leitura dos controles: uma thread por controle conectado, lendo sem parar.
    //  A leitura fica bloqueada esperando o próximo pacote, então o custo de CPU é desprezível.
    // =====================================================================================

    void Scan()
    {
        xboxKick.Set(); // Xbox: confere na hora também
        ThreadPool.QueueUserWorkItem(_ =>
        {
            List<PadDevice> list;
            try { list = PadHid.Enumerate(); } catch { return; }
            foreach (PadDevice d in list)
            {
                lock (sync) { if (!activePaths.Add(d.Path)) continue; }
                PadDevice dev = d;
                new Thread(() => ReaderLoop(dev)) { IsBackground = true, Name = "pad " + dev.Tag }.Start();
            }
        });
    }

    // ---- vigia de desconexão: roda 4x por segundo, fora das threads de leitura ----
    class ReaderInfo
    {
        public string Path;
        public PadDevice Dev;
        public IntPtr Thread;          // handle nativo da thread de leitura (para cancelar a leitura)
        public long LastTick;          // último pacote recebido (ms do relógio)
        public int SeenGen;
        public volatile bool Gone;
    }
    readonly List<ReaderInfo> readers = new List<ReaderInfo>();
    static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    System.Threading.Timer watchdog;
    int watchdogBusy;

    [DllImport("kernel32.dll")] static extern IntPtr OpenThread(int access, bool inherit, int id);
    [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern bool CancelSynchronousIo(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    void Watchdog(object _)
    {
        if (Interlocked.Exchange(ref watchdogBusy, 1) == 1) return;
        try
        {
            ReaderInfo[] list;
            lock (sync) list = readers.ToArray();
            long now = clock.ElapsedMilliseconds;
            int gen = removalGen;
            foreach (ReaderInfo r in list)
            {
                if (r.Gone) { CancelSynchronousIo(r.Thread); continue; }
                long silent = now - Interlocked.Read(ref r.LastTick);
                bool removalHint = r.SeenGen != gen;
                if ((removalHint && silent > 250) || silent > 3000)
                {
                    r.SeenGen = gen;
                    if (!PadHid.IsPresent(r.Path)) { r.Gone = true; CancelSynchronousIo(r.Thread); }
                    else if (silent > 3000)
                    {
                        // presente mas mudo: pede o relatório completo de novo (por um handle à parte)
                        using (SafeFileHandle h2 = PadHid.Open(r.Path, false)) if (h2 != null) PadHid.EnableFullReports(h2, r.Dev);
                        Interlocked.Exchange(ref r.LastTick, now);
                    }
                }
            }
        }
        catch { }
        finally { Interlocked.Exchange(ref watchdogBusy, 0); }
    }

    void ReaderLoop(PadDevice d)
    {
        var info = new ReaderInfo
        {
            Path = d.Path, Dev = d, SeenGen = removalGen, LastTick = clock.ElapsedMilliseconds,
            Thread = OpenThread(0x0001 /* THREAD_TERMINATE: exigido por CancelSynchronousIo */, false, GetCurrentThreadId())
        };
        lock (sync) readers.Add(info);
        try
        {
            SafeFileHandle h = PadHid.Open(d.Path, false);
            if (h == null) return;
            PadHid.EnableFullReports(h, d);
            string key = PadHid.GetIdentity(h, d) ?? d.Path;
            using (var fs = new FileStream(h, FileAccess.Read, d.InLen, false))
            {
                byte[] buf = new byte[d.InLen];
                var press = new PressDetector();
                int lastBat = -1;
                BatteryState posted = null, cand = null;
                DateTime candSince = DateTime.MinValue;
                int wrong = 0;
                while (!info.Gone)
                {
                    int n = fs.Read(buf, 0, buf.Length);   // bloqueia até o próximo pacote (sem gastar CPU)
                    Interlocked.Exchange(ref info.LastTick, clock.ElapsedMilliseconds);
                    if (n < d.MinLength || buf[0] != d.ReportId)
                    {
                        if (++wrong % 250 == 0) PadHid.EnableFullReports(h, d); // voltou ao modo simples? pede de novo
                        continue;
                    }

                    // Pacote igual ao último (bateria e atalho iguais): nada a fazer, nem conferir o CRC.
                    // Os controles mandam centenas de pacotes por segundo; isso mantém o uso de CPU perto de zero.
                    int bat = buf[d.BatteryIndex];
                    bool pressed = PadHid.TogglePressed(d, buf);
                    long now = clock.ElapsedMilliseconds;
                    int hold = d.IsDS4 && Shortcut.Hold ? Shortcut.HoldMs : 0; // o Mute do DualSense é sempre no aperto
                    if (bat == lastBat && !press.Pending(pressed, now, hold) && cand == null) continue;
                    if (d.Bluetooth && !PadHid.CheckCrc(buf)) continue;
                    wrong = 0;

                    if (press.Update(pressed, now, hold)) Post(ToggleByButton);
                    lastBat = bat;

                    BatteryState s = PadHid.Decode(d, buf);
                    s.Key = key;
                    if (simulateLow && s.Ok && s.Status == 0) s.Percent = 5;
                    if (posted == null) { posted = s; Post(() => OnReading(s)); continue; }
                    if (s.SameReading(posted)) { cand = null; continue; }
                    // só aceita uma mudança se ela se mantiver por 1 s (evita oscilação entre dois níveis)
                    if (cand == null || !s.SameReading(cand)) { cand = s; candSince = DateTime.UtcNow; continue; }
                    if ((DateTime.UtcNow - candSince).TotalMilliseconds >= 1000)
                    {
                        posted = s; cand = null;
                        Post(() => OnReading(s));
                    }
                }
            }
        }
        catch { }
        finally
        {
            lock (sync) { readers.Remove(info); activePaths.Remove(d.Path); }
            if (info.Thread != IntPtr.Zero) CloseHandle(info.Thread);
            Post(() => OnRemoved(d.Path));
        }
    }

    // =====================================================================================
    //  Controles Xbox: uma thread só, que confere a cada 2 s (e na hora, quando o Windows avisa
    //  que um dispositivo entrou ou saiu). A bateria do Bluetooth é lida a cada 30 s: o próprio
    //  controle só atualiza esse valor de vez em quando. Nada é aberto no controle.
    // =====================================================================================

    const int XboxPollMs = 2000, XboxBatteryMs = 30000;
    readonly AutoResetEvent xboxKick = new AutoResetEvent(false);
    static string langOverride; // --idioma pt|en
    static bool fakeXboxUsb;   // --teste-xbox-usb: finge um Xbox no cabo (para testar o "USB mode")

    void XboxLoop()
    {
        var last = new Dictionary<string, XboxPad>();
        long lastBattery = long.MinValue / 2;
        while (!IsDisposed)
        {
            try
            {
                long now = clock.ElapsedMilliseconds;
                bool readBat = now - lastBattery >= XboxBatteryMs;
                List<XboxPad> pads = XboxHid.Enumerate(readBat, last);
                if (readBat) lastBattery = now;
                xboxSlots = XboxHid.RealXboxSlots();
                if (fakeXboxUsb) pads.Add(new XboxPad { Key = "xbox-usb-teste", Path = "xinput:teste", Pid = 0x0B12, Bluetooth = false, Slot = 9 });
                var next = new Dictionary<string, XboxPad>();
                var states = new List<BatteryState>();
                foreach (XboxPad x in pads)
                {
                    next[x.Key] = x;
                    BatteryState s = x.ToState();
                    if (simulateLow && BatteryRules.ShowsBattery(s)) s.Percent = 5;
                    states.Add(s);
                }
                last = next;
                Post(() => OnXbox(states));
            }
            catch { }
            xboxKick.WaitOne(XboxPollMs);
        }
    }

    // Atalho no Xbox (L3+R3 ou o escolhido na bandeja): lê os botões pelo XInput (só leitura) 20x por segundo, só nas posições
    // que têm um Xbox de verdade. Sem Xbox conectado, só confere de novo a cada 1 s.
    volatile int[] xboxSlots = new int[0];

    void XboxButtonsLoop()
    {
        var prev = new Dictionary<int, PressDetector>();
        while (!IsDisposed)
        {
            int[] slots = xboxSlots;
            if (slots.Length == 0 || !btnToggle) { prev.Clear(); Thread.Sleep(1000); continue; }
            foreach (int slot in slots)
            {
                int b = XboxHid.GetButtons(slot);
                bool pressed = b >= 0 && XboxHid.TogglePressed((ushort)b);
                PressDetector press;
                if (!prev.TryGetValue(slot, out press)) prev[slot] = press = new PressDetector();
                if (press.Update(pressed, clock.ElapsedMilliseconds, Shortcut.Hold ? Shortcut.HoldMs : 0)) Post(ToggleByButton);
            }
            foreach (int k in new List<int>(prev.Keys)) if (Array.IndexOf(slots, k) < 0) prev.Remove(k);
            Thread.Sleep(50);
        }
    }

    void OnXbox(List<BatteryState> list)
    {
        bool changed = false;
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (BatteryState s in list) paths.Add(s.Path);
        foreach (KeyValuePair<string, BatteryState> kv in new List<KeyValuePair<string, BatteryState>>(devices))
            if (kv.Value.IsXbox && !paths.Contains(kv.Key)) { devices.Remove(kv.Key); changed = true; }
        foreach (BatteryState s in list)
        {
            BatteryState old;
            if (!devices.TryGetValue(s.Path, out old) || !old.SameReading(s)) { devices[s.Path] = s; changed = true; }
        }
        if (changed) Rebuild();
    }

    // Aviso instantâneo do Windows quando um dispositivo HID aparece ou some
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var f = new DEV_BROADCAST_DEVICEINTERFACE();
        f.dbcc_size = Marshal.SizeOf(f);
        f.dbcc_devicetype = 5; // DBT_DEVTYP_DEVICEINTERFACE
        f.dbcc_classguid = HidGuid;
        RegisterDeviceNotification(Handle, ref f, 0);
    }

    System.Windows.Forms.Timer scaleTimer;

    protected override void WndProc(ref Message m)
    {
        const int WM_DISPLAYCHANGE = 0x007E, WM_SETTINGCHANGE = 0x001A, WM_DPICHANGED = 0x02E0;
        if (m.Msg == WM_DISPLAYCHANGE || m.Msg == WM_SETTINGCHANGE || m.Msg == WM_DPICHANGED)
        {
            // resolução, escala, tela principal ou barra de tarefas mudou: espera assentar e reajusta
            if (scaleTimer == null)
            {
                scaleTimer = new System.Windows.Forms.Timer { Interval = 300 };
                scaleTimer.Tick += (s, a) => { scaleTimer.Stop(); RefreshScale(false); };
            }
            scaleTimer.Stop(); scaleTimer.Start();
            if (m.Msg == WM_DPICHANGED) return; // o tamanho é nosso: não deixa o Windows redimensionar a janela
        }
        const int WM_DEVICECHANGE = 0x0219, DBT_ARRIVAL = 0x8000, DBT_REMOVE = 0x8004;
        if (m.Msg == WM_DEVICECHANGE && m.LParam != IntPtr.Zero)
        {
            int ev = m.WParam.ToInt32();
            if (ev == DBT_ARRIVAL || ev == DBT_REMOVE)
            {
                string name = Marshal.PtrToStringUni(new IntPtr(m.LParam.ToInt64() + 28)) ?? "";
                string ln = name.ToLowerInvariant();
                if (ln.Contains("054c") || ln.Contains("045e")) // Sony ou Microsoft (Xbox)
                {
                    if (ev == DBT_REMOVE) removalGen++;
                    Scan();
                    // o driver pode demorar um instante para liberar o relatório: tenta de novo logo depois
                    var t = new System.Windows.Forms.Timer { Interval = 1500 };
                    t.Tick += (s, a) => { t.Dispose(); Scan(); };
                    t.Start();
                }
            }
        }
        base.WndProc(ref m);
    }

    // =====================================================================================
    //  Estado dos controles e avisos (thread da interface)
    // =====================================================================================

    void OnReading(BatteryState s) { devices[s.Path] = s; Rebuild(); }
    void OnRemoved(string path) { if (devices.Remove(path)) Rebuild(); }

    void Rebuild()
    {
        queuedToasts = new List<Action>();
        try { RebuildCore(); }
        finally
        {
            var q = queuedToasts;
            queuedToasts = null;
            foreach (Action a in q) a();
        }
    }

    void RebuildCore()
    {
        // Junta USB + Bluetooth do mesmo controle (mesmo MAC) numa coisa só
        var logical = new Dictionary<string, BatteryState>();
        foreach (BatteryState s in devices.Values)
        {
            BatteryState cur;
            if (!logical.TryGetValue(s.Key, out cur) || (!cur.Ok && s.Ok) || (s.Ok && !s.Bluetooth && cur.Bluetooth)) logical[s.Key] = s;
        }
        current = logical;

        foreach (KeyValuePair<string, BatteryState> kv in logical)
        {
            string key = kv.Key;
            BatteryState s = kv.Value, prev;
            known.TryGetValue(key, out prev);
            System.Windows.Forms.Timer pend;
            if (pendingDisconnect.TryGetValue(key, out pend))
            {
                pend.Dispose(); pendingDisconnect.Remove(key); // voltou rápido (ex.: troca USB <-> Bluetooth)
                Transitions(prev, s);
            }
            else if (prev == null)
            {
                if (!order.Contains(key)) order.Add(key);
                if (s.Ok) Toast(PixelIcon.Pad, Tone.Blue, Texts.Connected(s.Name), Texts.ConnectedSub(s),
                    s.NoBattery ? -1 : s.Percent, s.Charging, "pad:" + key, Sfx.Connect);
            }
            else Transitions(prev, s);
            known[key] = s;
            CheckCritical(key, s);
        }

        // Controles que sumiram: confirma depois de 1,5 s antes de avisar
        foreach (string key in new List<string>(known.Keys))
        {
            if (logical.ContainsKey(key) || pendingDisconnect.ContainsKey(key)) continue;
            string k = key;
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += (o, e) =>
            {
                t.Dispose();
                pendingDisconnect.Remove(k);
                if (current.ContainsKey(k)) return;
                BatteryState last;
                if (known.TryGetValue(k, out last))
                    Toast(PixelIcon.Pad, Tone.Red, Texts.Disconnected(last.Name), Texts.DisconnectedSub(last),
                        -1, false, "pad:" + k, Sfx.Disconnect);
                known.Remove(k); order.Remove(k); lowWarned.Remove(k);
                UpdateVisuals();
            };
            pendingDisconnect[k] = t;
            t.Start();
        }
        UpdateVisuals();
    }

    void Transitions(BatteryState prev, BatteryState s)
    {
        if (prev == null || !prev.Ok || !s.Ok || prev.Status == s.Status) return;
        string g = "pad:" + s.Key;
        if (s.Charging)
            Toast(PixelIcon.Bolt, Tone.Green, Texts.Charging, Texts.ChargingSub(s.Name), s.Percent, true, g, Sfx.Charging);
        else if (s.Full)
            Toast(PixelIcon.Battery, Tone.Green, Texts.Full, Texts.FullSub(s.Name), 100, false, g, Sfx.Full);
        else
            Toast(PixelIcon.Pad, Tone.Amber, Texts.Stopped, Texts.StoppedSub(s.Name), s.Percent, false, g, Sfx.Unplug);
    }

    static bool IsCritical(BatteryState s) { return BatteryRules.IsCritical(s); } // sem informação de bateria nunca é crítico

    void CheckCritical(string key, BatteryState s)
    {
        if (IsCritical(s))
        {
            if (lowWarned.Add(key))
                Toast(PixelIcon.Warning, Tone.Red, Texts.Low, Texts.LowSub(s.Name), s.Percent, false, "low:" + key, Sfx.Low);
        }
        else lowWarned.Remove(key);
    }

    // Durante o Rebuild as notificações esperam o overlay ser redimensionado (para aparecerem logo abaixo dele)
    List<Action> queuedToasts;

    // group: notificações do mesmo grupo se substituem em vez de empilhar
    // ("pad:MAC" = estado de um controle, "low:MAC" = bateria crítica, "toggle" = atalho)
    void Toast(PixelIcon icon, Tone tone, string title, string sub, int pct, bool charging, string group, Sfx sfx)
    {
        if (!notify) return;
        Action a = () => { Card(icon, tone, title, sub, pct, charging, group); PlaySfx(sfx); };
        if (queuedToasts != null) queuedToasts.Add(a); else a();
    }

    // Mostra um aviso: cartão na tela normalmente; dentro do jogo (pelo RivaTuner) quando um jogo está em
    // tela cheia exclusiva, onde o cartão não apareceria.
    void Card(PixelIcon icon, Tone tone, string title, string sub, int pct, bool charging, string group)
    {
        if (rtssInGame)
        {
            rtssNotice = "<C=" + (Skin.Accent(tone).ToArgb() & 0xFFFFFF).ToString("X6") + ">" + title + "<C>" + (string.IsNullOrEmpty(sub) ? "" : "  " + sub.Replace('\n', ' '));
            rtssNoticeUntil = DateTime.UtcNow.AddSeconds(5);
            RtssPush();
            return;
        }
        ToastWindow.ShowToast(icon, tone, title, sub, pct, charging, corner, group);
    }

    // =====================================================================================
    //  RivaTuner (RTSS): mostra a bateria dentro do jogo, inclusive em tela cheia exclusiva
    // =====================================================================================

    const int RtssOff = 0, RtssFullscreenOnly = 1, RtssAlways = 2;
    int rtssMode = RtssFullscreenOnly;
    static string rtssMappingOverride;  // --rtss-mapa <nome>: usado pela suíte (RivaTuner simulado)
    static int rtssModeOverride = -1;   // --rtss-modo desligado|tela-cheia|sempre: só nesta execução
    RtssOsd rtss;
    bool rtssWriting;      // nosso texto está no RTSS agora
    bool rtssInGame;       // jogo com posse exclusiva da tela + RTSS mostrando: a janela do overlay fica escondida
    string rtssNotice;
    DateTime rtssNoticeUntil;
    ToolStripMenuItem[] rtssItems;

    // Roda 1x por segundo: vê se há jogo em tela cheia exclusiva e se o RTSS está aberto
    void RtssTick()
    {
        // Só quando o jogo tem a posse exclusiva da tela (o overlay em janela não apareceria). Jogo em tela cheia
        // com as otimizações ligadas, ou DX12, continua com o overlay normal (bug #12).
        bool hidden = Fullscreen.OverlayCannotShow();
        if (RtssRules.ShouldWrite(rtssMode, hidden)) rtssWriting = rtss.UpdateIfChanged(RtssText());
        else if (rtssWriting) { rtss.Release(); rtssWriting = false; }
        bool inGame = RtssRules.HideWindow(rtssWriting, hidden);
        if (inGame != rtssInGame) { rtssInGame = inGame; UpdateVisuals(); }
    }

    string RtssText()
    {
        string notice = rtssNotice != null && DateTime.UtcNow < rtssNoticeUntil ? rtssNotice : null;
        return RtssOsd.Format(lines, notice);
    }

    // Atualiza o texto na hora (sem esperar o próximo segundo) quando algo muda
    void RtssPush()
    {
        if (rtssWriting) rtssWriting = rtss.UpdateIfChanged(RtssText());
    }

    void SetRtssMode(int mode)
    {
        rtssMode = mode;
        Save("Rtss", mode);
        for (int i = 0; i < rtssItems.Length; i++) rtssItems[i].Checked = i == mode;
        RtssTick();
    }

    public void ReleaseRtss()
    {
        if (rtss != null) rtss.Release();
        rtssWriting = false;
    }

    // Som da notificação (se a opção "Sons" estiver ligada e o programa não estiver em modo --mudo)
    void PlaySfx(Sfx k)
    {
        if (sounds && !mute) SoundFx.Play(k);
    }

    // Mostrar/ocultar o overlay (menu e atalho do controle). A escolha fica salva para a próxima vez que abrir (v1.8).
    void ToggleOverlay()
    {
        userHidden = !userHidden;
        miShow.Checked = !userHidden;
        if (!tempVisibility) Save("OverlayHidden", userHidden ? 1 : 0);
        UpdateVisuals();
    }

    ToolStripMenuItem[] comboItems;
    ToolStripMenuItem miHold;

    static string ShortcutMenuText()
    {
        string pads = Shortcut.Combo == Shortcut.Sticks ? Lang.T("L3+R3 no PS4 e Xbox", "L3+R3 on PS4 and Xbox")
                                                        : Lang.T(Shortcut.Ps4Name + " no PS4 · " + Shortcut.XboxName + " no Xbox", Shortcut.Ps4Name + " on PS4 · " + Shortcut.XboxName + " on Xbox");
        return Lang.T("Atalho no controle (Mute no PS5 · ", "Controller shortcut (Mute on PS5 · ") + pads + ")";
    }

    // Escolher os botões também liga o atalho, se estava desligado (quem escolhe quer usar)
    void SetShortcut(int c, bool hold)
    {
        Shortcut.Combo = c; Shortcut.Hold = hold; btnToggle = true;
        Save("ShortcutCombo", c); Save("ShortcutHold", hold ? 1 : 0); Save("MuteToggle", 1);
        for (int i = 0; i < comboItems.Length; i++) comboItems[i].Checked = i == c;
        miHold.Checked = hold; miBtn.Checked = true; miBtn.Text = ShortcutMenuText();
    }

    void ToggleByButton()
    {
        if (!btnToggle) return;
        ToggleOverlay();
        PlaySfx(userHidden ? Sfx.Hide : Sfx.Show);
        if (userHidden)
            Card(PixelIcon.EyeOff, Tone.Gray, Texts.Hidden, Texts.HiddenSub, -1, false, "toggle");
        else
            Card(PixelIcon.EyeOn, Tone.Blue, Texts.Visible, Texts.VisibleSub(current.Count), -1, false, "toggle");
    }

    // =====================================================================================
    //  Overlay
    // =====================================================================================

    void UpdateVisuals()
    {
        var ls = new List<BatteryState>();
        foreach (string key in order)
        {
            BatteryState s;
            if (!current.TryGetValue(key, out s)) continue;
            bool normal = !userHidden && (!onlyLow || BatteryRules.IsLow(s));
            bool forced = forceLow && IsCritical(s);
            if (normal || forced) ls.Add(s);
        }
        lines = ls;
        DrawOverlay();
        allowShow = true;
        bool showWindow = ls.Count > 0 && !rtssInGame; // em jogo com tela cheia exclusiva, quem mostra é o RivaTuner
        if (showWindow && !Visible) { Show(); PlaceWindow(); }
        else if (!showWindow && Visible) Hide();
        ToastWindow.OverlayHeight = showWindow ? OverlayH : 0;
        RtssPush();
        UpdateTray();
    }

    // ---- desenho: a imagem vem pronta do visual escolhido (Skin), no tamanho da tela (PixelScale) ----
    readonly LayeredSurface surface = new LayeredSurface();
    static int styleOverride = -1, sizeOverride = -1;  // --visual 8bit|legacy, --tamanho auto|fullhd|quadhd|4k: só nesta execução
    int sizeMode;

    int OverlayH { get { return Math.Max(1, lines.Count) * Skin.LineH; } }

    void DrawOverlay()
    {
        var rows = new List<PixelRow>();
        foreach (BatteryState s in lines)
            rows.Add(new PixelRow { Tag = s.Tag, Label = s.Ok && !BatteryRules.ShowsBattery(s) ? BatteryRules.NoBatteryLabel(s) : null,
                                    Percent = s.Ok ? s.Percent : -1, Charging = s.Ok && s.Charging, Full = s.Ok && s.Full });
        surface.SetBitmap(Skin.Overlay(rows));
        PlaceWindow();
    }

    void PlaceWindow()
    {
        Rectangle wa = PixelScale.WorkArea;
        int m = Skin.Margin;
        int x = corner.EndsWith("L") ? wa.Left + m : wa.Right - Skin.OverlayW - m;
        int y = corner.StartsWith("B") ? wa.Bottom - OverlayH - m : wa.Top + m;
        surface.Present(Handle, x, y, Skin.OverlayAlpha);
    }

    // Relê a tela principal (trocou do monitor para a TV, mudou a resolução ou a escala) e redesenha se algo mudou
    void RefreshScale(bool force)
    {
        int dpi = PixelScale.Dpi;
        if (!PixelScale.Refresh(sizeMode) && !force) return;
        if (dpi != PixelScale.Dpi) RebuildMenu(); // a letra do menu acompanha a escala da tela nova
        if (current.Count > 0 || Visible) UpdateVisuals(); else UpdateTray();
        ToastWindow.RefreshAll();
    }

    void SetStyle(bool legacy)
    {
        Skin.Legacy = legacy;
        Save("Style", legacy ? Skin.LegacyStyle : Skin.EightBit);
        ToastWindow.CloseAll();
        miStyle8.Checked = !legacy; miStyleLegacy.Checked = legacy;
        RefreshScale(true);
        ShowSample();
    }

    void SetSize(int mode)
    {
        sizeMode = mode;
        Save("Size", mode);
        for (int i = 0; i < sizeItems.Length; i++) sizeItems[i].Checked = i == mode;
        RefreshScale(true);
        ShowSample();
    }

    // Amostra do visual ao trocar, para ver o resultado mesmo sem controle conectado
    void ShowSample()
    {
        ToastWindow.ShowToast(PixelIcon.Pad, Tone.Blue, Texts.Connected("DualSense"), "via Bluetooth", 65, false, corner, "sample");
    }

    void SetSoundStyle(bool legacy)
    {
        SoundFx.Legacy = legacy;
        Save("SoundStyle", legacy ? 1 : 0);
        miSound8.Checked = !legacy; miSoundLegacy.Checked = legacy;
        if (!mute) SoundFx.Play(Sfx.Connect); // amostra ao trocar
    }

    ToolStripMenuItem miStyle8, miStyleLegacy, miSound8, miSoundLegacy;
    ToolStripMenuItem[] sizeItems;

    // =====================================================================================
    //  Bandeja
    // =====================================================================================

    void BuildTray()
    {
        tray = new NotifyIcon { ContextMenuStrip = BuildMenu(), Visible = true };
        UpdateTray();
    }

    // O menu é montado de novo quando o idioma muda (todos os textos passam por Lang.T)
    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(AppInfo.Name + " v" + AppInfo.Version + "  —  " + AppInfo.Author) { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());

        // Organização do menu (v1.7.1): o que mais se usa fica no topo; o resto em grupos.
        //   Mostrar overlay
        //   Overlay ▸        quando aparece, posição, escala da bateria
        //   Notificações ▸   avisos, sons, aviso ao iniciar com o Windows, testar
        //   Controle ▸       atalho no controle, procurar controles
        //   RivaTuner (RTSS) ▸
        //   Idioma / Language ▸
        //   Iniciar com o Windows
        //   Sair
        miShow = new ToolStripMenuItem(Lang.T("Mostrar overlay", "Show overlay"), null, (s, e) => ToggleOverlay()) { Checked = !userHidden };
        menu.Items.Add(miShow);

        // ---- Overlay ----
        var ov = new ToolStripMenuItem(Lang.T("Overlay", "Overlay"));
        miOnlyLow = new ToolStripMenuItem(Lang.T("Só mostrar com bateria baixa (≤20%)", "Only show when battery is low (≤20%)"), null, (s, e) =>
        {
            onlyLow = !onlyLow; miOnlyLow.Checked = onlyLow; Save("OnlyLow", onlyLow ? 1 : 0); UpdateVisuals();
        }) { Checked = onlyLow };
        miForceLow = new ToolStripMenuItem(Lang.T("Sempre mostrar com bateria abaixo de 10%", "Always show when battery is below 10%"), null, (s, e) =>
        {
            forceLow = !forceLow; miForceLow.Checked = forceLow; Save("ForceLow", forceLow ? 1 : 0); UpdateVisuals();
        }) { Checked = forceLow };
        var pos = new ToolStripMenuItem(Lang.T("Posição na tela", "Screen position"));
        string[] names = CornerNames;
        for (int i = 0; i < 4; i++)
        {
            string code = Corners[i];
            cornerItems[i] = new ToolStripMenuItem(names[i], null, (s, e) =>
            {
                corner = code; Save("Corner", code); PlaceWindow();
                foreach (var it in cornerItems) it.Checked = false;
                ((ToolStripMenuItem)s).Checked = true;
            }) { Checked = corner == code };
            pos.DropDownItems.Add(cornerItems[i]);
        }
        // Escala da bateria: a corrigida (0-8) é o padrão; a antiga (0-10) fica para quem quiser voltar
        var scale = new ToolStripMenuItem(Lang.T("Escala da bateria", "Battery scale"));
        miScaleNew = new ToolStripMenuItem(Lang.T("0 a 8 — corrigida (cheio = 100%)", "0 to 8 — corrected (full = 100%)"), null, (s, e) => ApplyScale(false)) { Checked = !PadHid.LegacyScale };
        miScaleOld = new ToolStripMenuItem(Lang.T("0 a 10 — antiga (igual ao DSX)", "0 to 10 — old (same as DSX)"), null, (s, e) => ApplyScale(true)) { Checked = PadHid.LegacyScale };
        scale.DropDownItems.Add(miScaleNew);
        scale.DropDownItems.Add(miScaleOld);
        ov.DropDownItems.Add(miOnlyLow);
        ov.DropDownItems.Add(miForceLow);
        ov.DropDownItems.Add(new ToolStripSeparator());
        var style = new ToolStripMenuItem("Visual");
        miStyle8 = new ToolStripMenuItem(Lang.T("8-bit (padrão)", "8-bit (default)"), null, (s, e) => SetStyle(false)) { Checked = !Skin.Legacy };
        miStyleLegacy = new ToolStripMenuItem(Lang.T("Legacy (o visual clássico)", "Legacy (the classic look)"), null, (s, e) => SetStyle(true)) { Checked = Skin.Legacy };
        style.DropDownItems.Add(miStyle8);
        style.DropDownItems.Add(miStyleLegacy);
        var size = new ToolStripMenuItem(Lang.T("Tamanho", "Size"));
        sizeItems = new[]
        {
            new ToolStripMenuItem(Lang.T("Automático, pela tela (padrão)", "Automatic, by screen (default)"), null, (s, e) => SetSize(PixelScale.Auto)),
            new ToolStripMenuItem("Full HD", null, (s, e) => SetSize(PixelScale.FullHD)),
            new ToolStripMenuItem("Quad HD", null, (s, e) => SetSize(PixelScale.QuadHD)),
            new ToolStripMenuItem("4K", null, (s, e) => SetSize(PixelScale.UltraHD)),
        };
        for (int i = 0; i < sizeItems.Length; i++) sizeItems[i].Checked = i == sizeMode;
        size.DropDownItems.AddRange(sizeItems);
        ov.DropDownItems.Add(style);
        ov.DropDownItems.Add(size);
        ov.DropDownItems.Add(pos);
        ov.DropDownItems.Add(scale);
        menu.Items.Add(ov);

        // ---- Notificações ----
        var nt = new ToolStripMenuItem(Lang.T("Notificações", "Notifications"));
        miNotify = new ToolStripMenuItem(Lang.T("Mostrar notificações (conexão, carga, bateria baixa)", "Show notifications (connection, charging, low battery)"), null, (s, e) =>
        {
            notify = !notify; miNotify.Checked = notify; Save("Notify", notify ? 1 : 0);
        }) { Checked = notify };
        miSounds = new ToolStripMenuItem(Lang.T("Sons das notificações", "Notification sounds"), null, (s, e) =>
        {
            sounds = !sounds; miSounds.Checked = sounds; Save("Sounds", sounds ? 1 : 0);
            if (sounds && !mute) SoundFx.Play(Sfx.Show); // amostra ao ligar
        }) { Checked = sounds };
        var soundStyle = new ToolStripMenuItem(Lang.T("Estilo dos sons", "Sound style"));
        miSound8 = new ToolStripMenuItem(Lang.T("8-bit (padrão)", "8-bit (default)"), null, (s, e) => SetSoundStyle(false)) { Checked = !SoundFx.Legacy };
        miSoundLegacy = new ToolStripMenuItem(Lang.T("Legacy (os sons clássicos)", "Legacy (the classic sounds)"), null, (s, e) => SetSoundStyle(true)) { Checked = SoundFx.Legacy };
        soundStyle.DropDownItems.Add(miSound8);
        soundStyle.DropDownItems.Add(miSoundLegacy);
        var miStartNotice = new ToolStripMenuItem(Lang.T("Aviso ao iniciar com o Windows", "Notice when starting with Windows")) { Checked = startupNotice };
        miStartNotice.Click += (s, e) => { startupNotice = !startupNotice; miStartNotice.Checked = startupNotice; Save("StartupNotice", startupNotice ? 1 : 0); };
        nt.DropDownItems.Add(miNotify);
        nt.DropDownItems.Add(miSounds);
        nt.DropDownItems.Add(soundStyle);
        nt.DropDownItems.Add(miStartNotice);
        nt.DropDownItems.Add(new ToolStripSeparator());
        nt.DropDownItems.Add(new ToolStripMenuItem(Lang.T("Testar notificações", "Test notifications"), null, (s, e) => DemoToasts()));
        menu.Items.Add(nt);

        // ---- Controle ----
        var ct = new ToolStripMenuItem(Lang.T("Controle", "Controller"));
        miBtn = new ToolStripMenuItem(ShortcutMenuText(), null, (s, e) =>
        {
            btnToggle = !btnToggle; miBtn.Checked = btnToggle; Save("MuteToggle", btnToggle ? 1 : 0);
        }) { Checked = btnToggle };
        ct.DropDownItems.Add(miBtn);
        // PS4 e Xbox: alguns jogos usam L3+R3, então os botões podem ser trocados
        var combo = new ToolStripMenuItem(Lang.T("Botões do atalho no PS4 e Xbox", "Shortcut buttons on PS4 and Xbox"));
        comboItems = new ToolStripMenuItem[Shortcut.Count];
        for (int i = 0; i < Shortcut.Count; i++)
        {
            int c = i;
            comboItems[i] = new ToolStripMenuItem(Shortcut.MenuName(i) + (i == Shortcut.Sticks ? Lang.T(" (padrão)", " (default)") : ""), null, (s, e) => SetShortcut(c, Shortcut.Hold)) { Checked = Shortcut.Combo == i };
            combo.DropDownItems.Add(comboItems[i]);
        }
        miHold = new ToolStripMenuItem(Lang.T("Segurar por 1 segundo", "Hold for 1 second"), null, (s, e) => SetShortcut(Shortcut.Combo, !Shortcut.Hold)) { Checked = Shortcut.Hold };
        combo.DropDownItems.Add(new ToolStripSeparator());
        combo.DropDownItems.Add(miHold);
        ct.DropDownItems.Add(combo);
        ct.DropDownItems.Add(new ToolStripMenuItem(Lang.T("Procurar controles agora", "Search for controllers now"), null, (s, e) => Scan()));
        menu.Items.Add(ct);

        // ---- RivaTuner: a bateria dentro do jogo, inclusive em tela cheia exclusiva (precisa do RTSS aberto) ----
        var rt = new ToolStripMenuItem("RivaTuner (RTSS)");
        var rtStatus = new ToolStripMenuItem("") { Enabled = false };
        rtssItems = new[]
        {
            new ToolStripMenuItem(Lang.T("Desligado", "Off"), null, (s, e) => SetRtssMode(RtssOff)),
            new ToolStripMenuItem(Lang.T("Só quando o jogo esconde o overlay (padrão)", "Only when the game hides the overlay (default)"), null, (s, e) => SetRtssMode(RtssFullscreenOnly)),
            new ToolStripMenuItem(Lang.T("Sempre (pode aparecer junto com o overlay)", "Always (may show alongside the overlay)"), null, (s, e) => SetRtssMode(RtssAlways)),
        };
        for (int i = 0; i < rtssItems.Length; i++) rtssItems[i].Checked = i == rtssMode;
        rt.DropDownItems.Add(rtStatus);
        rt.DropDownItems.Add(new ToolStripSeparator());
        rt.DropDownItems.AddRange(rtssItems);
        rt.DropDownOpening += (s, e) => rtStatus.Text = rtss.IsAvailable()
            ? Lang.T("RivaTuner aberto: a bateria aparece dentro do jogo", "RivaTuner running: battery shows inside the game")
            : Lang.T("RivaTuner não encontrado (abra o RTSS para usar)", "RivaTuner not found (open RTSS to use this)");
        menu.Items.Add(rt);

        // ---- Idioma: fica nos dois idiomas, para qualquer pessoa achar ----
        var lang = new ToolStripMenuItem("Idioma / Language");
        lang.DropDownItems.Add(new ToolStripMenuItem("Português (Brasil)", null, (s, e) => SetLanguage("pt")) { Checked = !Lang.En });
        lang.DropDownItems.Add(new ToolStripMenuItem("English", null, (s, e) => SetLanguage("en")) { Checked = Lang.En });
        menu.Items.Add(lang);
        menu.Items.Add(new ToolStripSeparator());

        miStartup = new ToolStripMenuItem(StartupMenuText(), null, (s, e) => ToggleStartup()) { Checked = IsStartup() };
        menu.Opening += (s, e) => { miStartup.Checked = IsStartup(); miStartup.Text = StartupMenuText(); }; // reflete mudanças feitas fora (Gerenciador de Tarefas)
        menu.Items.Add(miStartup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(Lang.T("Sair", "Exit"), null, (s, e) => { tray.Visible = false; Application.Exit(); }));
        Font scaled = MenuFont(PixelScale.Dpi, startDpi);
        if (scaled != null) ApplyFont(menu, scaled);
        return menu;
    }

    void RebuildMenu()
    {
        ContextMenuStrip old = tray.ContextMenuStrip;
        tray.ContextMenuStrip = BuildMenu();
        if (old != null) BeginInvoke(new Action(old.Dispose)); // o menu antigo pode ainda estar fechando
    }

    // O Windows Forms usa para sempre a escala de quando o programa abriu. Se a tela principal mudou depois (monitor
    // a 100% -> TV a 300%), a letra do menu é recalculada para a escala nova.
    static readonly int startDpi = StartDpi();
    static int StartDpi() { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return (int)g.DpiX; }

    public static Font MenuFont(int dpi, int initialDpi)
    {
        if (dpi == initialDpi) return null; // a letra normal já está certa
        Font f = SystemFonts.MenuFont;
        return new Font(f.FontFamily, f.SizeInPoints * dpi / 72f, f.Style, GraphicsUnit.Pixel);
    }

    static void ApplyFont(ToolStripDropDown menu, Font font)
    {
        menu.Font = font;
        foreach (ToolStripItem it in menu.Items)
        {
            it.Font = font;
            var mi = it as ToolStripMenuItem;
            if (mi != null && mi.HasDropDownItems) ApplyFont(mi.DropDown, font);
        }
    }

    // Troca o idioma na hora: salva, remonta o menu e atualiza o overlay e a dica do ícone
    void SetLanguage(string code)
    {
        Lang.Apply(code);
        Save("Language", Lang.Code);
        RebuildMenu();
        UpdateVisuals();
        ToastWindow.ShowToast(PixelIcon.Text, Tone.Blue, Texts.Language, Texts.LanguageSub, -1, false, corner, "toggle");
    }

    void UpdateTray()
    {
        var parts = new List<string>();
        BatteryState lowest = null;
        foreach (string key in order)
        {
            BatteryState s;
            if (!current.TryGetValue(key, out s) || !s.Ok) continue;
            if (s.NoBattery) { parts.Add(s.Tag + " " + BatteryRules.NoBatteryLabel(s)); continue; }
            parts.Add(s.Tag + " " + s.Percent + "%" + (s.Charging ? Lang.T(" (carregando)", " (charging)") : ""));
            if (lowest == null || s.Percent < lowest.Percent) lowest = s;
        }
        string tip = parts.Count > 0 ? string.Join("  ·  ", parts.ToArray()) : Lang.T("Nenhum controle conectado", "No controller connected");
        tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;

        // Ícone: controle + barra de bateria do controle MAIS descarregado (cor do nível). Segue o tema da barra de tarefas.
        int size = PixelScale.TrayIconSize;
        using (Bitmap bmp = TrayIcon.Draw(size, lowest != null ? lowest.Percent : -1, lowest != null ? Skin.Level(lowest.Percent, lowest.Charging || lowest.Full) : Color.Gray, TrayIcon.TaskbarIsLight()))
        {
            IntPtr h = bmp.GetHicon();
            var old = tray.Icon;
            tray.Icon = Icon.FromHandle(h);
            if (old != null) old.Dispose();
            if (trayIconHandle != IntPtr.Zero) DestroyIcon(trayIconHandle);
            trayIconHandle = h;
        }
    }

    void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) { Post(UpdateTray); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        if (disposing) surface.Dispose();
        base.Dispose(disposing);
    }

    ToolStripMenuItem miScaleNew, miScaleOld;

    // Troca a escala e recalcula na hora os controles já conectados (a partir do byte original)
    void ApplyScale(bool legacy)
    {
        PadHid.LegacyScale = legacy;
        Save("BatteryScale", legacy ? 1 : 0);
        miScaleNew.Checked = !legacy;
        miScaleOld.Checked = legacy;
        foreach (BatteryState s in new List<BatteryState>(devices.Values))
        {
            if (s.IsXbox) continue; // a bateria do Xbox já vem em %, a escala não se aplica
            int p, st;
            s.Ok = PadHid.DecodeBattery(s.Model, s.Raw, out p, out st);
            s.Percent = p; s.Status = st;
            if (simulateLow && s.Ok && s.Status == 0) s.Percent = 5;
        }
        Rebuild();
    }

    // Mostra as notificações principais em sequência, para ver como ficam
    void DemoToasts()
    {
        var steps = new Action[]
        {
            () => { ToastWindow.ShowToast(PixelIcon.Pad, Tone.Blue, Texts.Connected("DualSense"), "via Bluetooth", 65, false, corner); PlaySfx(Sfx.Connect); },
            () => { ToastWindow.ShowToast(PixelIcon.Pad, Tone.Blue, Texts.Connected("DualShock 4"), "via Bluetooth", 45, false, corner); PlaySfx(Sfx.Connect); },
            () => { ToastWindow.ShowToast(PixelIcon.Pad, Tone.Blue, Texts.Connected("Xbox Series"), "via USB  ·  USB mode", -1, false, corner); PlaySfx(Sfx.Connect); },
            () => { ToastWindow.ShowToast(PixelIcon.Bolt, Tone.Green, Texts.Charging, Texts.ChargingSub("DualShock 4"), 45, true, corner); PlaySfx(Sfx.Charging); },
            () => { ToastWindow.ShowToast(PixelIcon.Battery, Tone.Green, Texts.Full, Texts.FullSub("DualSense"), 100, false, corner); PlaySfx(Sfx.Full); },
            () => { ToastWindow.ShowToast(PixelIcon.Pad, Tone.Amber, Texts.Stopped, Texts.StoppedSub("DualSense"), 95, false, corner); PlaySfx(Sfx.Unplug); },
            () => { ToastWindow.ShowToast(PixelIcon.Warning, Tone.Red, Texts.Low, Texts.LowSub("DualShock 4"), 5, false, corner); PlaySfx(Sfx.Low); },
            () => { ToastWindow.ShowToast(PixelIcon.Pad, Tone.Red, Texts.Disconnected("DualSense"), Texts.DisconnectedSub(new BatteryState { Ok = true, Percent = 95 }), -1, false, corner); PlaySfx(Sfx.Disconnect); },
        };
        int i = 0;
        var t = new System.Windows.Forms.Timer { Interval = 1800 };
        t.Tick += (s, e) => { if (i < steps.Length) steps[i++](); else t.Dispose(); };
        steps[i++]();
        t.Start();
    }

    // --teste-carga-completa: com o overlay OCULTO, finge um DualSense carregando que completa a carga 2 s depois.
    // O aviso "Carga completa" tem que aparecer mesmo assim (ele não depende do overlay estar visível).
    void SimulateFullCharge()
    {
        Func<int, int, BatteryState> fake = (pct, st) => new BatteryState
        { Key = "teste-carga", Path = "teste:carga", Model = PadModel.DualSense, Name = "DualSense", Tag = "PS5", Ok = true, Percent = pct, Status = st };
        devices["teste:carga"] = fake(87, 1); Rebuild();
        var t = new System.Windows.Forms.Timer { Interval = 2000 };
        t.Tick += (s, e) => { t.Dispose(); devices["teste:carga"] = fake(100, 2); Rebuild(); };
        t.Start();
    }

    // --teste-rajada: aperta o atalho várias vezes seguidas e dispara vários avisos (teste de sobreposição)
    void StressTest()
    {
        var steps = new List<Action>();
        for (int i = 0; i < 12; i++) steps.Add(ToggleByButton);
        steps.Add(() => ToastWindow.ShowToast(PixelIcon.Pad, Tone.Blue, "Teste A", "sem grupo", 50, false, corner));
        steps.Add(() => ToastWindow.ShowToast(PixelIcon.Bolt, Tone.Green, "Teste B", "sem grupo", 60, true, corner));
        steps.Add(() => ToastWindow.ShowToast(PixelIcon.Warning, Tone.Red, "Teste C", "sem grupo", 5, false, corner));
        steps.Add(() => ToastWindow.ShowToast(PixelIcon.Pad, Tone.Amber, "Teste D", "sem grupo", 70, false, corner));
        steps.Add(() => ToastWindow.ShowToast(PixelIcon.Pad, Tone.Gray, "Teste E", "sem grupo", -1, false, corner));
        for (int i = 0; i < 7; i++) steps.Add(ToggleByButton);
        int n = 0;
        var t = new System.Windows.Forms.Timer { Interval = 130 };
        t.Tick += (s, e) => { if (n < steps.Count) steps[n++](); else t.Dispose(); };
        t.Start();
    }

    // Valor ausente ou de outro tipo (editado à mão): usa o padrão, em vez de o programa não abrir
    static int ReadInt(RegistryKey k, string name, int fallback)
    {
        object v = k.GetValue(name);
        return v is int ? (int)v : fallback;
    }

    static void Save(string name, object v)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RegKey)) k.SetValue(name, v);
    }

    // ---- Iniciar com o Windows (v1.7.1): escolha salva + entrada conferida e consertada a cada abertura ----
    static string startupStatus = "";   // resultado do autoconserto desta abertura (vai para o registro de inicializações)

    static bool StartupWanted()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RegKey))
        {
            object v = k.GetValue("StartWithWindows");
            if (v is int) return (int)v == 1;
            // primeira vez na v1.7.1: herda o que já estava ligado (entrada antiga sem o --inicio-windows)
            bool had = StartupEntry.Current(StartupEntry.RunKey, RunName) != null;
            k.SetValue("StartWithWindows", had ? 1 : 0);
            return had;
        }
    }

    static bool IsStartup()
    {
        return StartupEntry.IsActive(StartupEntry.RunKey, StartupEntry.ApprovedKey, RunName, Application.ExecutablePath);
    }

    string StartupMenuText()
    {
        string t = Lang.T("Iniciar com o Windows", "Start with Windows");
        if (StartupWanted() && StartupEntry.DisabledInTaskManager(StartupEntry.ApprovedKey, RunName))
            t += Lang.T("  (desativado no Gerenciador de Tarefas)", "  (disabled in Task Manager)");
        return t;
    }

    void ToggleStartup()
    {
        if (IsStartup())
        {
            StartupEntry.Disable(StartupEntry.RunKey, StartupEntry.ApprovedKey, RunName);
            Save("StartWithWindows", 0);
        }
        else
        {
            StartupEntry.Enable(StartupEntry.RunKey, StartupEntry.ApprovedKey, RunName, Application.ExecutablePath);
            Save("StartWithWindows", 1);
        }
        miStartup.Checked = IsStartup();
        miStartup.Text = StartupMenuText();
    }

    // Registro das últimas 20 aberturas, para saber se o Windows abriu o programa:
    // %LOCALAPPDATA%\GamepadBatteryOverlay\inicializacoes.log
    static string startReason = "", startDetail = "";

    static void LogStart()
    {
        string line = string.Format("{0:yyyy-MM-dd HH:mm:ss}  {1,-34}  v{2}  iniciar com o Windows: {3}  ({4})",
            DateTime.Now, startReason, AppInfo.Version, startupStatus, startDetail);
        Exception last = null;
        for (int attempt = 0; attempt < 5; attempt++) // no boot o disco pode estar ocupado: tenta algumas vezes
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GamepadBatteryOverlay");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "inicializacoes.log");
                var lines = new List<string>(File.Exists(file) ? File.ReadAllLines(file) : new string[0]);
                lines.Add(line);
                if (lines.Count > 20) lines.RemoveRange(0, lines.Count - 20);
                File.WriteAllLines(file, lines.ToArray(), new System.Text.UTF8Encoding(true)); // com marca UTF-8: acentos certos em qualquer visualizador
                return;
            }
            catch (Exception ex) { last = ex; Thread.Sleep(300); }
        }
        // não conseguiu: anota o erro num arquivo de reserva, para dar para descobrir o motivo
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "GamepadBatteryOverlay-erro.log"), line + "  ERRO ao gravar o registro: " + last + Environment.NewLine, new System.Text.UTF8Encoding(true)); }
        catch { }
    }

    // Aviso de que o programa abriu com o Windows (sem controle conectado ele fica só na bandeja, invisível)
    bool startupNotice = true; // "Aviso ao iniciar com o Windows" (bandeja > Notificações)

    void StartedWithWindowsToast()
    {
        if (!notify || !startupNotice) return;
        Card(PixelIcon.Pad, Tone.Blue, Texts.Started, Texts.StartedSub, -1, false, "start");
        PlaySfx(Sfx.Show);
    }

    // A versão antiga (DualSenseOverlay.exe, até a v1.5) aberta junto mostraria tudo em dobro: fecha ela.
    // Só age se o "sinal" de instância da versão antiga existir, ou seja, se ela estiver rodando de verdade.
    static void CloseOldVersion()
    {
        try
        {
            Mutex old;
            if (!Mutex.TryOpenExisting(SettingsMigration.OldMutex, out old)) return;
            old.Dispose();
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(SettingsMigration.OldProcess))
            {
                try { p.Kill(); p.WaitForExit(2000); } catch { }
                p.Dispose();
            }
        }
        catch { }
    }

    [STAThread]
    static void Main(string[] args)
    {
        bool demo = Array.IndexOf(args, "--demo") >= 0;
        simulateLow = Array.IndexOf(args, "--teste-bateria-baixa") >= 0;
        mute = Array.IndexOf(args, "--mudo") >= 0;
        fakeXboxUsb = Array.IndexOf(args, "--teste-xbox-usb") >= 0;
        tempVisibility = simulateLow || Array.IndexOf(args, "--overlay-visivel") >= 0
            || Array.IndexOf(args, "--teste-carga-completa") >= 0 || Array.IndexOf(args, "--teste-rajada") >= 0;
        int ci = Array.IndexOf(args, "--config");    // --config <nome>: outra chave de configurações (suíte de testes)
        bool testConfig = ci >= 0 && ci + 1 < args.Length;
        if (testConfig) RegKey = @"Software\" + args[ci + 1];
        int ri = Array.IndexOf(args, "--rtss-mapa");  // --rtss-mapa <nome>: RivaTuner simulado (suíte de testes)
        if (ri >= 0 && ri + 1 < args.Length) rtssMappingOverride = args[ri + 1];
        int rm = Array.IndexOf(args, "--rtss-modo");  // --rtss-modo desligado|tela-cheia|sempre (não salva)
        if (rm >= 0 && rm + 1 < args.Length)
            rtssModeOverride = args[rm + 1] == "sempre" ? RtssAlways : args[rm + 1] == "desligado" ? RtssOff : RtssFullscreenOnly;
        int vi = Array.IndexOf(args, "--visual");    // --visual 8bit|legacy (não salva)
        if (vi >= 0 && vi + 1 < args.Length) styleOverride = args[vi + 1] == "legacy" ? Skin.LegacyStyle : Skin.EightBit;
        int ti = Array.IndexOf(args, "--tamanho");   // --tamanho auto|fullhd|quadhd|4k (não salva)
        if (ti >= 0 && ti + 1 < args.Length) sizeOverride = Math.Max(0, Array.IndexOf(new[] { "auto", "fullhd", "quadhd", "4k" }, args[ti + 1]));
        int li = Array.IndexOf(args, "--idioma"); // --idioma pt|en: força o idioma só nesta execução (não salva)
        if (li >= 0 && li + 1 < args.Length) langOverride = args[li + 1].ToLowerInvariant();
        int exp = Array.IndexOf(args, "--exportar-sons");
        if (exp >= 0)
        {
            // salva os efeitos sonoros como .wav e sai (sem abrir o programa); com --sons-legacy, os clássicos
            SoundFx.Legacy = Array.IndexOf(args, "--sons-legacy") >= 0;
            SoundFx.Export(exp + 1 < args.Length ? args[exp + 1] : "sons");
            return;
        }
        bool created;
        using (new Mutex(true, "GamepadBatteryOverlay_SingleInstance", out created))
        {
            if (!created) return;
            CloseOldVersion();
            // nome novo na v1.6: traz as configurações e o "Iniciar com o Windows" do nome antigo
            if (!testConfig) SettingsMigration.CopyKey(SettingsMigration.OldRegKey, RegKey);
            SettingsMigration.MoveRunEntry(RunKey, SettingsMigration.OldRunName, RunName, Application.ExecutablePath);
            // Iniciar com o Windows: se o usuário quer, garante que a entrada existe e aponta para este .exe (v1.7.1)
            bool hasArg = Array.IndexOf(args, StartupEntry.AutoArg) >= 0;
            double sinceExplorer = LogonStart.SecondsSinceExplorer(), uptime = LogonStart.UptimeSeconds();
            bool fromWindows = LogonStart.Decide(hasArg, sinceExplorer, uptime);
            string previousEntry;
            startupStatus = StartupEntry.Heal(StartupEntry.RunKey, StartupEntry.ApprovedKey, RunName, Application.ExecutablePath, StartupWanted(), out previousEntry);
            startReason = !fromWindows ? "aberto manualmente" : hasArg ? "aberto pelo Windows" : "aberto pelo Windows (sem a marca)";
            startDetail = string.Format("área de trabalho há {0:0}s, PC ligado há {1:0}s, entrada antes: {2}", sinceExplorer, uptime, previousEntry ?? "(nenhuma)");
            LogStart();
            Application.EnableVisualStyles();
            var form = new OverlayForm();
            if (fromWindows)
            {
                var ws = new System.Windows.Forms.Timer { Interval = 8000 }; // espera a área de trabalho terminar de abrir (no boot ela demora)
                ws.Tick += (s, e) => { ws.Dispose(); form.StartedWithWindowsToast(); };
                ws.Start();
            }
            if (simulateLow) { form.userHidden = true; form.miShow.Checked = false; }
            if (Array.IndexOf(args, "--teste-carga-completa") >= 0)
            {
                form.userHidden = true; form.miShow.Checked = false;
                var tc = new System.Windows.Forms.Timer { Interval = 1500 };
                tc.Tick += (s, e) => { tc.Dispose(); form.SimulateFullCharge(); };
                tc.Start();
            }
            // --teste-ocultar menu|atalho: 1,5 s depois de abrir, clica em "Mostrar overlay" ou aperta o atalho (uma vez)
            int oi = Array.IndexOf(args, "--teste-ocultar");
            if (oi >= 0 && oi + 1 < args.Length)
            {
                bool byMenu = args[oi + 1] == "menu";
                var to = new System.Windows.Forms.Timer { Interval = 1500 };
                to.Tick += (s, e) => { to.Dispose(); if (byMenu) form.miShow.PerformClick(); else form.ToggleByButton(); };
                to.Start();
            }
            if (Array.IndexOf(args, "--teste-rajada") >= 0)
            {
                form.btnToggle = true;
                var st = new System.Windows.Forms.Timer { Interval = 2500 };
                st.Tick += (s, e) => { st.Dispose(); form.StressTest(); };
                st.Start();
            }
            if (demo)
            {
                form.notify = false; // no modo demo, só a sequência de exemplo
                var t = new System.Windows.Forms.Timer { Interval = 800 };
                t.Tick += (s, e) => { t.Dispose(); form.DemoToasts(); };
                t.Start();
            }
            Application.Run(form);
            form.ReleaseRtss(); // ao sair, tira o nosso texto do RivaTuner (não fica nada preso no jogo)
        }
    }
}
