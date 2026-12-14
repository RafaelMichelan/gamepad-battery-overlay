// Textos dos avisos, nos dois idiomas. O visual 8-bit tem menos espaço, então usa frases mais curtas (com a mesma
// informação); o Legacy mantém as frases de sempre. A suíte confere que todos cabem, com qualquer controle (teste P2).
using System.Collections.Generic;

public static class Texts
{
    // curto = 8-bit, longo = Legacy
    static string V(string shortText, string longText) { return Skin.Legacy ? longText : shortText; }

    public static string Connected(string name) { return name + Lang.T(" conectado", " connected"); }
    public static string ConnectedSub(BatteryState s)
    {
        return "via " + s.Conn + (s.NoBattery ? "  ·  " + BatteryRules.NoBatteryLabel(s)
            : s.Charging ? Lang.T("  ·  carregando", "  ·  charging") : s.Full ? Lang.T("  ·  carga completa", "  ·  fully charged") : "");
    }

    public static string Disconnected(string name) { return name + Lang.T(" desconectado", " disconnected"); }
    public static string DisconnectedSub(BatteryState s)
    {
        if (s.NoBattery) return Lang.T(V("Estava em ", "Estava via "), "Was on ") + s.Conn + "  ·  " + BatteryRules.NoBatteryLabel(s);
        return Lang.T(V("Última leitura: ", "Última leitura de bateria: "), "Last battery reading: ") + s.Percent + "%";
    }

    public static string Charging { get { return Lang.T("Carregando", "Charging"); } }
    public static string ChargingSub(string name) { return name + Lang.T(V("  ·  cabo ligado", "  ·  cabo conectado"), V("  ·  plugged in", "  ·  cable connected")); }

    public static string Full { get { return Lang.T("Carga completa", "Fully charged"); } }
    public static string FullSub(string name) { return name + Lang.T(V("  ·  solte o cabo", "  ·  já pode desconectar o cabo"), V("  ·  unplug cable", "  ·  you can unplug the cable")); }

    public static string Stopped { get { return Lang.T("Carregamento parado", "Charging stopped"); } }
    public static string StoppedSub(string name) { return name + Lang.T(V("  ·  na bateria", "  ·  usando a bateria"), V("  ·  on battery", "  ·  running on battery")); }

    public static string Low { get { return Lang.T("Bateria muito baixa", "Battery very low"); } }
    public static string LowSub(string name)
    {
        return V(Lang.T("Carregue o ", "Charge the ") + name, name + Lang.T("  ·  carregue o controle", "  ·  charge the controller"));
    }

    public static string Hidden { get { return Lang.T("Overlay oculto", "Overlay hidden"); } }
    public static string HiddenSub
    {
        get
        {
            if (Shortcut.Combo == Shortcut.Sticks)
                return Shortcut.Hold ? Lang.T("Mute (PS5) ou segurar L3+R3\n(PS4/Xbox) mostra de novo", "Mute (PS5) or hold L3+R3\n(PS4/Xbox) shows it again")
                                     : Lang.T("Mute (PS5) ou L3+R3\n(PS4/Xbox) mostra de novo", "Mute (PS5) or L3+R3\n(PS4/Xbox) shows it again");
            string hold = Shortcut.Hold ? Lang.T("segurar ", "hold ") : "";
            return "Mute, " + hold + Shortcut.Ps4Name + Lang.T("\nou ", "\nor ") + Shortcut.XboxName + Lang.T(" mostra de novo", " shows it again");
        }
    }
    public static string Visible { get { return Lang.T("Overlay visível", "Overlay visible"); } }
    public static string VisibleSub(int n)
    {
        return n + (n == 1 ? Lang.T(" controle conectado", " controller connected") : Lang.T(" controles conectados", " controllers connected"));
    }

    public static string Started { get { return V("Gamepad Battery Overlay", Lang.T("Gamepad Battery Overlay ativo", "Gamepad Battery Overlay is running")); } }
    public static string StartedSub
    {
        get
        {
            return V(Lang.T("Ativo  ·  iniciou com o Windows\nÍcone na bandeja (setinha ^)", "Running  ·  started with Windows\nTray icon (^ arrow)"),
                     Lang.T("Iniciado com o Windows  ·  ícone na bandeja (setinha ^)", "Started with Windows  ·  tray icon (^ arrow)"));
        }
    }

    public static string Language { get { return Lang.T("Idioma: Português (Brasil)", "Language: English"); } }
    public static string LanguageSub { get { return Lang.T("Os textos do programa mudaram", V("Program texts have changed", "The program's texts have changed")); } }

    /// <summary>Todas as combinações possíveis no idioma atual, para a suíte: { título, texto, "1" se o aviso tem barra de bateria }.</summary>
    public static List<string[]> All(string[] names)
    {
        var r = new List<string[]>();
        foreach (string name in names)
        {
            foreach (bool bt in new[] { false, true })
            {
                for (int st = 0; st < 3; st++)
                    r.Add(new[] { Connected(name), ConnectedSub(new BatteryState { Ok = true, Percent = 100, Status = st, Bluetooth = bt }), "1" });
                var none = new BatteryState { Ok = true, NoBattery = true, Bluetooth = bt };
                r.Add(new[] { Connected(name), ConnectedSub(none), "0" });
                r.Add(new[] { Disconnected(name), DisconnectedSub(none), "0" });
            }
            r.Add(new[] { Disconnected(name), DisconnectedSub(new BatteryState { Ok = true, Percent = 100 }), "0" });
            r.Add(new[] { Charging, ChargingSub(name), "1" });
            r.Add(new[] { Full, FullSub(name), "1" });
            r.Add(new[] { Stopped, StoppedSub(name), "1" });
            r.Add(new[] { Low, LowSub(name), "1" });
        }
        r.Add(new[] { Hidden, HiddenSub, "0" });
        foreach (int n in new[] { 0, 1, 10 }) r.Add(new[] { Visible, VisibleSub(n), "0" });
        r.Add(new[] { Started, StartedSub, "0" });
        r.Add(new[] { Language, LanguageSub, "0" });
        return r;
    }
}
