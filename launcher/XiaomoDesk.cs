using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Management;

// 4.4 全局字体：优先 微软雅黑 UI，找不到就按顺序回退。
// Win7 / 精简系统 / 字体替换包上没有 "Microsoft YaHei UI" 时会自动退到 微软雅黑，
// 避免 GDI+ 乱选字体导致中文变宽、行距错乱。所有窗体和控件共用这一份。
internal static class UIFont
{
    private static string fam = null;

    // 4.4.4：把界面字号整体抬 6%。窗口是 1480×920 固定布局，字在原尺寸下偏小，
    // 抬一点点不影响按钮/行高，只是看着不再"挤在角落里"。
    public static float Scale = 1.06f;

    public static string Family()
    {
        if (fam != null) return fam;
        string[] prefer = { "Microsoft YaHei UI", "微软雅黑", "Microsoft YaHei", "PingFang SC", "Segoe UI", "Microsoft Sans Serif" };
        try
        {
            System.Collections.Generic.HashSet<string> have =
                new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            using (System.Drawing.Text.InstalledFontCollection col = new System.Drawing.Text.InstalledFontCollection())
                foreach (System.Drawing.FontFamily ff in col.Families) have.Add(ff.Name);
            foreach (string n in prefer) { if (have.Contains(n)) { fam = n; break; } }
        }
        catch { }
        if (fam == null)
        {
            try { fam = System.Drawing.SystemFonts.DefaultFont.FontFamily.Name; } catch { fam = "Microsoft Sans Serif"; }
        }
        return fam;
    }

    public static System.Drawing.Font Make(float pt)
    {
        return Make(pt, System.Drawing.FontStyle.Regular);
    }

    public static System.Drawing.Font Make(float pt, System.Drawing.FontStyle style)
    {
        try { pt = pt * Scale; } catch { }
        try { return new System.Drawing.Font(Family(), pt, style, System.Drawing.GraphicsUnit.Point); }
        catch
        {
            try { return new System.Drawing.Font(System.Drawing.FontFamily.GenericSansSerif, pt, style); }
            catch { return new System.Drawing.Font(System.Drawing.FontFamily.GenericSansSerif, 10f); }
        }
    }
}

// ===== 4.4 引擎绑定适配层 =====
// “一换引擎键位就乱”的根因：启动器把键位文件路径、文件格式、环境变量名写死成
// Victory 那一套（bindings.ini + VICTORY_MNK_BINDINGS）。核心一换（Darner / foxhound），
// 三者全变，启动器仍然照旧写，引擎读不到又不报错，玩家看到的就是“改了没用 / 键位乱”。
//
// 这里按引擎二进制里的字符串判断身份，只做它真正支持的事：
//   Victory / Darner：名字式 bindings.ini，环境变量 VICTORY_MNK_BINDINGS
//   foxhound        ：controls.txt（<功能> <VK> <VK>），环境变量 VICTORY_CONTROLS_FILE
//   认不出来        ：什么都不写、不注入，日志说清楚。宁可不改，也不写错。
internal static class EngineBinds
{
    public const int Victory = 0;
    public const int Foxhound = 1;
    public const int Unknown = 2;

    private static int kind = -1;
    private static string probed = "";

    // 启动器找到引擎 exe 后调一次；路径变了就重新探测。
    public static void SetExe(string path)
    {
        if (path == null) path = "";
        if (path != probed) { probed = path; kind = -1; }
    }

    public static int Kind()
    {
        if (kind >= 0) return kind;
        string p = probed;
        if (p == "") p = FindExe();
        kind = Probe(p);
        return kind;
    }

    private static string FindExe()
    {
        try
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            string[] names = { "victory.exe", "darner.exe", "Foxhound.exe", "foxhound.exe" };
            foreach (string n in names)
            {
                string p = Path.Combine(dir, n);
                if (File.Exists(p)) return p;
            }
        }
        catch { }
        return "";
    }

    private static int Probe(string exe)
    {
        try
        {
            if (exe != null && exe != "")
            {
                string fn = Path.GetFileName(exe).ToLowerInvariant();
                // 文件名就是线索的先看名字
                if (fn.IndexOf("foxhound") >= 0) return Foxhound;
                if (fn == "darner.exe") return Victory;
                if (File.Exists(exe))
                {
                    byte[] b = File.ReadAllBytes(exe);
                    // foxhound 只认 VICTORY_CONTROLS_FILE（见 gameinput::controls）
                    if (Has(b, "VICTORY_CONTROLS_FILE")) return Foxhound;
                    // Victory / Darner 认 VICTORY_MNK_BINDINGS（mnk.rs）
                    if (Has(b, "VICTORY_MNK_BINDINGS")) return Victory;
                    if (Has(b, "DARNER_")) return Victory;
                }
            }
        }
        catch { }
        // 认不出来就认不出来。不靠“本机装过谁”去猜——
        // 猜错的代价是把键位写到没人读的地方，比不写更糟。
        return Unknown;
    }

    private static bool Has(byte[] b, string s)
    {
        byte[] n = Encoding.ASCII.GetBytes(s);
        int end = b.Length - n.Length;
        for (int i = 0; i <= end; i++)
        {
            if (b[i] != n[0]) continue;
            int j = 1;
            while (j < n.Length && b[i + j] == n[j]) j++;
            if (j == n.Length) return true;
        }
        return false;
    }

    // 该引擎认的键位文件。
    public static string BindsPath()
    {
        if (Kind() == Foxhound)
        {
            // 与 foxhound 自己的 Store.Dir 一致
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "foxhound", "controls.txt");
        }
        string home = Environment.GetEnvironmentVariable("VICTORY_HOME");
        string root = (home != null && home.Trim() != "") ? home.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
        return Path.Combine(root, "bindings.ini");
    }

    // 注入用的环境变量名；null = 这个引擎没有可写的键位入口。
    public static string EnvName()
    {
        int k = Kind();
        if (k == Foxhound) return "VICTORY_CONTROLS_FILE";
        if (k == Victory) return "VICTORY_MNK_BINDINGS";
        return null;
    }

    // foxhound 的 controls.txt：格式与它 launcher 的 ControlSet.Save 完全一致。
    // 唯一的改动是 lt/rt 不再带鼠标键——引擎不吞鼠标事件，绑上就是“右键既倒车又切武器”。
    public static string DefaultControlsText()
    {
        StringBuilder b = new StringBuilder();
        b.Append("# written by the launcher; edit in the launcher, not here\n");
        b.Append("menu 1B 00\n");
        b.Append("view 09 00\n");
        b.Append("a 0D 20\n");
        b.Append("b 08 00\n");
        b.Append("x 58 00\n");
        b.Append("y 59 00\n");
        b.Append("up 26 00\n");
        b.Append("down 28 00\n");
        b.Append("left 25 00\n");
        b.Append("right 27 00\n");
        b.Append("lb 51 00\n");
        b.Append("rb 45 00\n");
        b.Append("ls 46 10\n");
        b.Append("rs 48 00\n");
        b.Append("lt 5A 00\n");
        b.Append("rt 43 00\n");
        b.Append("move_up 57 00\n");
        b.Append("move_down 53 00\n");
        b.Append("move_left 41 00\n");
        b.Append("move_right 44 00\n");
        b.Append("look_up 49 00\n");
        b.Append("look_down 4B 00\n");
        b.Append("look_left 4A 00\n");
        b.Append("look_right 4C 00\n");
        b.Append("mouse 1\n");
        b.Append("sensitivity 0.135\n");
        b.Append("invert_y 0\n");
        b.Append("deadzone 0.2\n");
        return b.ToString();
    }

    private static readonly string[] IniNames =
    {
        "Menu", "View", "A", "B", "X", "Y", "DpadUp", "DpadDown", "DpadLeft", "DpadRight",
        "LB", "RB", "LS", "RS", "LT", "RT",
        "MoveUp", "MoveDown", "MoveLeft", "MoveRight",
        "LookUp", "LookDown", "LookLeft", "LookRight"
    };
    private static readonly string[] FoxNames =
    {
        "menu", "view", "a", "b", "x", "y", "up", "down", "left", "right",
        "lb", "rb", "ls", "rs", "lt", "rt",
        "move_up", "move_down", "move_left", "move_right",
        "look_up", "look_down", "look_left", "look_right"
    };

    // 键名 -> VK（和 foxhound 的 KeyName 对齐）
    public static int ReadVk(string name)
    {
        if (name == null) return 0;
        string s = name.Trim();
        if (s == "") return 0;
        if (s.Length == 1)
        {
            char c = char.ToUpperInvariant(s[0]);
            if (c >= 'A' && c <= 'Z') return (int)c;
            if (c >= '0' && c <= '9') return (int)c;
        }
        string t = s.ToLowerInvariant();
        switch (t)
        {
            case "mouse1": return 0x01;
            case "mouse2": return 0x02;
            case "mouse3": return 0x04;
            case "mouse4": return 0x05;
            case "mouse5": return 0x06;
            case "backspace": return 0x08;
            case "tab": return 0x09;
            case "enter": case "return": return 0x0D;
            case "shift": return 0x10;
            case "ctrl": case "control": return 0x11;
            case "alt": return 0x12;
            case "capslock": return 0x14;
            case "esc": case "escape": return 0x1B;
            case "space": return 0x20;
            case "pageup": return 0x21;
            case "pagedown": return 0x22;
            case "end": return 0x23;
            case "home": return 0x24;
            case "left": return 0x25;
            case "up": return 0x26;
            case "right": return 0x27;
            case "down": return 0x28;
            case "insert": return 0x2D;
            case "delete": return 0x2E;
        }
        if (t.Length >= 2 && t[0] == 'f')
        {
            int n;
            if (int.TryParse(t.Substring(1), out n) && n >= 1 && n <= 12) return 0x6F + n;
        }
        return 0;
    }

    // bindings.ini -> controls.txt。鼠标左右中键从槽位里剥掉：
    // foxhound 不消费鼠标按钮，绑上去必然和游戏自己的右键（切武器）双触发。
    public static string FromIni(string ini)
    {
        Dictionary<string, string> v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string[] lines = ini.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            string t = line;
            int h = t.IndexOf('#');
            if (h >= 0) t = t.Substring(0, h);
            int eq = t.IndexOf('=');
            if (eq <= 0) continue;
            string k = t.Substring(0, eq).Trim();
            if (k != "" && !v.ContainsKey(k)) v[k] = t.Substring(eq + 1).Trim();
        }

        StringBuilder b = new StringBuilder();
        b.Append("# converted from bindings.ini by the launcher\n");
        for (int i = 0; i < IniNames.Length; i++)
        {
            string val;
            int k1 = 0, k2 = 0;
            if (v.TryGetValue(IniNames[i], out val))
            {
                string[] toks = val.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (toks.Length > 0) k1 = ReadVk(toks[0]);
                if (toks.Length > 1) k2 = ReadVk(toks[1]);
            }
            if (k1 == 0x01 || k1 == 0x02 || k1 == 0x04) k1 = 0;
            if (k2 == 0x01 || k2 == 0x02 || k2 == 0x04) k2 = 0;
            // 剥掉后两个槽位都空了：给这对扳机一个能用的键盘键，别让车不能开
            if (k1 == 0 && k2 == 0)
            {
                if (FoxNames[i] == "rt") k1 = 0x43;      // C
                else if (FoxNames[i] == "lt") k1 = 0x5A; // Z
            }
            b.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                "{0} {1:X2} {2:X2}\n", FoxNames[i], k1, k2);
        }
        b.Append("mouse 1\n");
        string sens;
        if (v.TryGetValue("Sensitivity", out sens) && sens != "")
            b.Append("sensitivity " + sens + "\n");
        else
            b.Append("sensitivity 0.135\n");
        b.Append("invert_y 0\n");
        b.Append("deadzone 0.2\n");
        return b.ToString();
    }

    // 已经是 controls.txt 的文件也要洗一遍：foxhound 出厂默认是 lt 5A 02 / rt 43 01，
    // 那两个 02 / 01 就是鼠标右键 / 左键，引擎不吞鼠标事件，所以右键会既倒车又切武器。
    // 只动鼠标键的槽位，别的键一个不碰。
    public static string SanitizeControls(string text)
    {
        StringBuilder b = new StringBuilder();
        string[] lines = text.Split(new char[] { '\n' });
        for (int n = 0; n < lines.Length; n++)
        {
            string line = lines[n].TrimEnd('\r');
            string t = line.Trim();
            if (t == "" || t.StartsWith("#"))
            {
                if (n < lines.Length - 1 || t != "") b.Append(line + "\n");
                continue;
            }
            string[] w = t.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (w.Length < 2 || Array.IndexOf(FoxNames, w[0]) < 0)
            {
                b.Append(line + "\n");
                continue;
            }
            int k1 = 0, k2 = 0;
            int.TryParse(w[1], System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out k1);
            if (w.Length > 2)
                int.TryParse(w[2], System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out k2);
            bool changed = false;
            if (k1 == 0x01 || k1 == 0x02 || k1 == 0x04) { k1 = 0; changed = true; }
            if (k2 == 0x01 || k2 == 0x02 || k2 == 0x04) { k2 = 0; changed = true; }
            if (changed && k1 == 0 && k2 == 0)
            {
                if (w[0] == "lt") k1 = 0x5A;      // Z
                else if (w[0] == "rt") k1 = 0x43; // C
            }
            if (!changed) { b.Append(line + "\n"); continue; }
            b.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                "{0} {1:X2} {2:X2}\n", w[0], k1, k2);
        }
        return b.ToString();
    }

    // controls.txt 里 move_up/down/left/right 全空 = 键盘彻底废掉（游戏只剩手柄，
    // 所有提示都是 A）。这种情况多半是转换时源文件不完整造成的，不能再信它。
    public static bool IsBroken(string text)
    {
        if (text == null) return true;
        int ok = 0;
        string[] lines = text.Split(new char[] { '\n' });
        for (int i = 0; i < lines.Length; i++)
        {
            string t = lines[i].Trim();
            if (t == "" || t.StartsWith("#")) continue;
            string[] w = t.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (w.Length < 2) continue;
            if (w[0] != "move_up" && w[0] != "move_down" && w[0] != "move_left" && w[0] != "move_right") continue;
            int k;
            int.TryParse(w[1], System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out k);
            if (k != 0) ok++;
        }
        return ok < 2;   // 四个方向键里至少要有两个，否则认定为坏文件
    }

    // 换引擎后第一次跑：没有 controls.txt 就按默认建；如果里面还是 ini 格式，
    // 先备份再转换成 controls.txt。已经是 controls.txt 的，洗掉鼠标键槽位。
    // 这样“换核心”不会再让玩家从头配一遍，也不会把右键双触发的旧默认原样带过来。
    public static void EnsureControls(string path)
    {
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (dir != null && dir != "") Directory.CreateDirectory(dir);
            if (!File.Exists(path))
            {
                File.WriteAllText(path, DefaultControlsText(), new UTF8Encoding(false));
                return;
            }
            string text = File.ReadAllText(path, Encoding.UTF8);
            string want;
            if (text.IndexOf('=') >= 0) want = FromIni(text);   // 旧 ini 迁过来
            else want = SanitizeControls(text);                 // 已是 controls，洗鼠标键
            // 转出来是坏的（方向键全空）就退回默认键位，不能把键盘全废掉丢给玩家
            if (IsBroken(want)) want = DefaultControlsText();
            if (string.Equals(want, text, StringComparison.Ordinal)) return;
            string bak = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Copy(path, bak, true);
            File.WriteAllText(path, want, new UTF8Encoding(false));
        }
        catch { }
    }

    // 启动器的动作名（RT / DpadUp …）-> controls.txt 的功能名
    public static string FoxName(string iniName)
    {
        int i = Array.IndexOf(IniNames, iniName);
        return i >= 0 ? FoxNames[i] : null;
    }

    public static string ReadFoxBind(string file, string name)
    {
        string fn = FoxName(name);
        if (fn == null) return "";
        try
        {
            foreach (string l in File.ReadAllLines(file, Encoding.UTF8))
            {
                string t = l.Trim();
                if (t == "" || t.StartsWith("#")) continue;
                string[] w = t.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length < 2 || w[0] != fn) continue;
                int vk = 0;
                int.TryParse(w[1], System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out vk);
                return vk == 0 ? "（空）" : KeyText(vk);
            }
        }
        catch { }
        return "";
    }

    public static bool WriteFoxBind(string file, string name, string value)
    {
        string fn = FoxName(name);
        if (fn == null) return false;
        int vk = ReadVk(value);
        // foxhound 只读、不吞鼠标按钮；绑上去就会和游戏自己的右键（切武器）双触发。
        if (vk >= 0x01 && vk <= 0x06) return false;
        try
        {
            List<string> lines = File.Exists(file)
                ? new List<string>(File.ReadAllLines(file, Encoding.UTF8))
                : new List<string>();
            bool done = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string t = lines[i].Trim();
                if (t == "" || t.StartsWith("#")) continue;
                string[] w = t.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length < 2 || w[0] != fn) continue;
                lines[i] = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} {1:X2} 00", fn, vk);
                done = true;
                break;
            }
            if (!done)
                lines.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} {1:X2} 00", fn, vk));
            string dir = Path.GetDirectoryName(file);
            if (dir != null && dir != "") Directory.CreateDirectory(dir);
            File.WriteAllLines(file, lines.ToArray(), new UTF8Encoding(false));
            return true;
        }
        catch { return false; }
    }

    private static string KeyText(int vk)
    {
        if (vk >= 'A' && vk <= 'Z') return ((char)vk).ToString();
        if (vk >= '0' && vk <= '9') return ((char)vk).ToString();
        switch (vk)
        {
            case 0x08: return "Backspace";
            case 0x09: return "Tab";
            case 0x0D: return "Enter";
            case 0x10: return "Shift";
            case 0x11: return "Ctrl";
            case 0x12: return "Alt";
            case 0x1B: return "Esc";
            case 0x20: return "Space";
            case 0x25: return "Left";
            case 0x26: return "Up";
            case 0x27: return "Right";
            case 0x28: return "Down";
        }
        if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
        return "0x" + vk.ToString("X2");
    }
}

public class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // 切日光/黑夜会重开一份自己，这次带 --no-splash：直接进主界面，不再重播开屏视频。
        bool noSplash = false;
        if (args != null) foreach (string a in args) if (a == "--no-splash") noSplash = true;
        try { if (!noSplash && Launcher.SplashOn()) Launcher.PlaySplash(); } catch { }
        Application.Run(new Launcher());
        // 4.4.4：主窗体关掉后直接强制退出。插帧/FSR 那种句柄回收慢的情况下，
        // 后台线程或残留句柄会让进程在任务管理器里"关不掉的卡死"，这里一刀收干净。
        Environment.Exit(0);
    }
}

public class Launcher : Form
{
    private class Mode
    {
        public string Key;
        public string Name;
        public string Desc;
        public Mode(string k, string n, string d) { Key = k; Name = n; Desc = d; }
    }

    // ---- 状态 ----
    private readonly List<Mode> modes = new List<Mode>();
    private int page = 0;                 // 0 启动 1 设置 2 存档
    private int selected = 0;
    private int hover = -1;
    private int railHover = -1;
    private bool dragging = false;
    private Point dragOffset;
    private static bool ThemeLight { get { return lightMode; } }
    private static string ThemePath() { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "theme.txt"); }
    private static bool ReadLightFlag()
    {
        try { string f = ThemePath(); if (File.Exists(f)) return File.ReadAllText(f).Trim().ToLower().Contains("light"); } catch { }
        return false;
    }
    private static void WriteLightFlag()
    {
        try { File.WriteAllText(ThemePath(), lightMode ? "light" : "dark", new UTF8Encoding(false)); } catch { }
    }

    private string exeDir;
    private string gameDir = "";
    private string cacheDir = "";
    private string dataDir = "";
    private string victoryVer = "";
    private string gpuName = "";
    private string status = "";
    // 4.3.20 首页四段状态：0=准备 1=预编译 2=运行 3=退出
    private int flowStage = 0;
    private string flowNote = "等待启动";
    // 4.3.20 救命兼容档：960×540 + 关闭着色器库文件映射（0x887A0006 设备挂起）
    private bool rescueOn = false;
    // 4.3.23：救命档分辨率再降一档（引擎允许 640..7680 × 360..4320）
    private const string RescueMode = "960x540";

    // 4.3.27：引擎退回 2026.12.01（Victory）。Darner 那套来回写、镜像环境变量、
    // 纹理质量开关全部跳过 —— 老引擎不认 TEXTURE_QUALITY，开关是后来那版才有的。
    // 4.3.29：改回跑 victory.exe。darner 是 GPL 源码自编版，缺引擎出厂的那批调优开关
    // （RELAY / JOIN_PARTS / PIPELINE_BOOK / TEXTURE_SOFT_MB 等），同档位下比 victory 低 10fps 左右。
    // 4.4.3：新引擎（2026.12 起改名 darner）只读 darner-settings.txt，键名前缀 DARNER_。
    // 之前写死 false，导致启动器所有档位都只写进 victory-settings.txt，引擎压根看不到，
    // 一直跑它自己的默认 series-s / 540 / performance / 纹理 low —— 这才是"什么画质都 12 帧、
    // 显存和占用上不去"的真因。现在按引擎实际形态自动判定。
    private static readonly bool DarnerEngine = DetectDarnerEngine();

    private static bool DetectDarnerEngine()
    {
        try
        {
            string home = Environment.GetEnvironmentVariable("VICTORY_HOME");
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string root = (home != null && home.Trim() != "") ? home.Trim() : Path.Combine(la, "victory");
            if (File.Exists(Path.Combine(root, "darner-settings.txt"))) return true;
            if (Directory.Exists(Path.Combine(la, "darner"))) return true;
        }
        catch { }
        return false;
    }
    private string logFile = "";
    private string logsDir = "";
    private readonly List<string> logPaths = new List<string>();

    // AI 识别
    private double ramGb = 0;
    // 显存总量（GB）：决定纹理预算是"一次全上"还是"按需加载"，别再按 8G 卡的思路给 16G 卡省
    private double vramGb = 0;
    private int pagefileMb = 0;
    private int gpuTier = -1;
    private string planRes = "";
    private string planResLabel = "";
    private string planFg = "";
    private string planFgType = "";
    private string planDlss = "quality";
    private string planText = "";
    private string planShort = "";
    private bool planNeedPagefile = false;

    private Rectangle[] rowRects = new Rectangle[0];
    // 预编译（预渲染）进度：跑起来以后右侧这里是“翻译 x/25992、管线 y/z”，
    // 关掉窗口下次接着编（victory 自己记着做过哪些，不会从头来）
    private bool preRunning;
    // fox 的预编译是两段：先 shaders 翻译，再 warm 把用过的管线编进驱动缓存。
    // 少了第二段，游戏里每碰到新场景就当场编译，表现就是一路卡。
    private bool preWarmStage;
    private Process preProc;                             // 当前预编译进程，计时器直接看它，避免 WaitPre 卡住界面
    private string preStage = "";
    private long preDone, preTotal;
    private string preRate = "", preEta = "", preTail = "";
    private DateTime preStarted = DateTime.MinValue;
    private DateTime preLast = DateTime.MinValue;      // 最后一条进度是什么时候收到的
    private System.Windows.Forms.Timer preTick;        // 预编译中每秒重画一次，已用时间才不会停住
    // F1 / 启动器双向同步：盯 victory-settings.txt 的修改时间，F1 改了就把界面拉回同一份值
    private System.Windows.Forms.Timer settingsSync;
    private DateTime settingsStamp = DateTime.MinValue;
    private bool syncingSettings;
    private DateTime prePanelUntil = DateTime.MinValue;
    private bool preFinished;
    private bool preFromGame;                          // 这条进度条是“进游戏预热”，不是按钮预编译
    private Rectangle btnStart;
    private Rectangle btnKill;
    private bool killHover;
    private Rectangle btnRestart;
    private bool restartHover;
    // 左下角两个缓存按钮：清空着色器缓存、重新翻译着色器（走和进游戏同一套参数）
    private Rectangle btnClearCache;
    private Rectangle btnReloadShaders;
    private Rectangle btnRescue;
    private bool clearHover;
    private bool reloadHover;
    private bool rescueHover;
    private int lastGamePid;                            // 最近一次启动的 victory 进程，修改器 attach 用
    private int trainerPid;                             // 已经注入成功的 PID，修改器页用来显示状态
    private StringBuilder runTail;
    private string runLogFile;
    private bool memTipShown;
    // 操作方式二选一：0 = 键盘鼠标，1 = 手柄
    private Rectangle segInput;
    private int segHover = -1;
    private int inputMode = 0;
    private Rectangle[] topIcons = new Rectangle[3];
    private Rectangle[] railIcons = new Rectangle[7];

    // 设置页
    private Panel pnlSettings;
    private Rectangle btnBinds;
    private bool bindsHover;
    private Rectangle btnTopTip;
    private bool topTipHover;
    private TextBox tbGame, tbCache, tbData, tbTexRoom, tbStage, tbVram;
    private string texRoom = "";
    // 显存预算（MB）：空=自动按卡算（约 90%），填了就按填的来
    private string vramBudget = "";
    private string stageMs = "";
    // 纹理加载（VICTORY_LEVELS_ON_DEMAND）：空=自动，0=全部加载，1=按需
    private ComboBox cbLevels;
    private string levels = "";
    // 额外开关：一行一个 NAME=value，自动补 VICTORY_ 前缀（存 exe 旁边的 extra-switches.txt）
    private string extraSwitches = "";
    // 上游自带的输入录制/回放（VICTORY_INPUT_RECORD / VICTORY_INPUT_REPLAY），
    // 只在「录制输入」「回放输入」这一局里生效，启动完就清空
    private string inputRecordPath = "";
    private string inputReplayPath = "";
    // 自定义画质页的「实验开关」下拉（键 = VICTORY_ 全名，值 = 1/0，空=跟随引擎）
    private List<ComboBox> cusExpCombos;
    private static readonly string[] ExpKeys = new string[] {
        "VICTORY_WAVE_FOLDED", "VICTORY_ALIAS_TARGETS", "VICTORY_LAZY_TWINS",
        "VICTORY_SLOTS_BITMAP", "VICTORY_NAN_SCRUB"
    };
    private Label lblToml, lblWarnS;
    private Button btnSplash;
    private Panel pnlHomeTools;
    private ListBox lbLogs;
    private Label lblLogCount;
    // 画质页
    private Panel pnlVideo;
    private ComboBox cbRes, cbDlss, cbFg, cbFgType;
    private TextBox tbVideoFps;
    private Label lblVideoInfo;
    // 自定义画质页（第 5 页）：把引擎里的逐项开关直接摆出来，一行一项
    private Panel pnlCustom;
    // 日志 / 终端页（第 6 页）：收引擎每一行，红=危险 橙=警告，游戏结束自动给本局结论
    private Panel pnlLog;
    private RichTextBox rtbRun;
    private Label lblDiag, lblRunHead;
    private System.Windows.Forms.Timer tmrLog;
    private bool logWasRunning;
    private bool runAnalyzed;
    private ComboBox[] cusBoxes;
    private int[] cusStart;
    private List<Rectangle> cusCards;
    private List<Rectangle> cusRowBands;
    private Label lblCusTip;
    // 修改器页（终端下面）：只写命令文件，由注入的 Lua 脚本同步进游戏
    private Panel pnlTrainer;
    private Label lblTrainerState;
    private Label lblCheatState;
    private ComboBox cbWanted, cbMaxWanted;
    private Button btnTrainerInvincible;
    private bool trainerInvincible;
    // 存档页
    private Panel pnlSaves;
    private ComboBox cbTitle;
    private TextBox tbInfo, tbLog;
    private TreeView tvFiles;
    private Label lblDataPath;

    // 这几个是运行中会变的：窗口能拉大，布局跟着重算（最小 820×500，不会缩坏）
    private int W = 1480;
    private int H = 920;
    private const int CX = 204;     // 内容左边界（左边留出中文导航栏）
    private const int CY = 112;     // 内容上边界
    private const int RailX = 16;   // 导航栏左边
    private const int RailW = 172;  // 导航栏宽度
    private int CW = 1228;          // 内容宽
    private int CH = 738;           // 内容高
    // 设置页是按绝对坐标摆的，窗口一缩就整片溢出（右边「选择…」被切、文字挤在一起）。
    // 这里记住上一次排版用的内容尺寸，窗口变化时按差值重排一遍。
    private int setCW = 1228;
    private int setCH = 738;

    // R★ 主题：紫 + 白打底，R 星做点缀
    // R★ 主题：紫 + 白打底，R 星做点缀。
    // 两套皮肤共用同一份代码：lightMode=false 是黑夜版（深紫底），true 是日光版（白底）。
    private static bool lightMode;
    private static readonly Color RStarPurple = Color.FromArgb(139, 92, 246);
    private Color Accent1 { get { return lightMode ? Color.FromArgb(124, 77, 255) : Color.FromArgb(186, 160, 255); } }
    private Color Accent2 { get { return lightMode ? Color.FromArgb(96, 58, 216) : Color.FromArgb(124, 77, 255); } }
    private static Color Ink { get { return lightMode ? Color.FromArgb(32, 21, 54) : Color.FromArgb(246, 244, 255); } }
    private static Color Dim { get { return lightMode ? Color.FromArgb(110, 96, 140) : Color.FromArgb(178, 168, 210); } }
    private static readonly Color DeepInk = Color.FromArgb(28, 14, 52);      // 白底上的深紫字
    private static Color Soft { get { return lightMode ? Color.FromArgb(228, 220, 248) : Color.FromArgb(52, 34, 96); } }
    private static Color PanelBg { get { return lightMode ? Color.FromArgb(243, 239, 252) : Color.FromArgb(30, 18, 58); } }

    // 玻璃叠色：黑夜版是“白 + 透明度”，日光版是“深紫 + 透明度”，同一处代码两种皮肤都能用
    private static Color G(int a)
    {
        return lightMode ? Color.FromArgb(Math.Max(4, (int)(a * 0.40f)), 58, 56, 74) : Color.FromArgb(a, 255, 255, 255);
    }
    private static Color GB(int a)
    {
        return lightMode ? Color.FromArgb(Math.Min(210, (int)(a * 1.7f)), 106, 102, 126) : Color.FromArgb(a, 255, 255, 255);
    }

    public Launcher()
    {
        exeDir = Path.GetDirectoryName(Application.ExecutablePath);
        lightMode = ReadLightFlag();   // 皮肤要在建控件之前定下来：标签颜色是建的时候写的
        Text = "小寞启动器V4.4";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        // 小屏 / 高缩放（125%·150%）的笔记本上，窗口如果比桌面还大，右边和底部的按钮就落在屏幕外面，
        // 鼠标点到的地方和看见的地方对不上，表现就是“按钮点不动 / 点错”。
        // 这里先按桌面工作区夹一次尺寸，再允许缩到 820x500（布局本身是自适应的）。
        int initW = W, initH = H;
        try
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            initW = Math.Min(W, Math.Max(820, wa.Width - 24));
            initH = Math.Min(H, Math.Max(500, wa.Height - 56));
        }
        catch { }
        ClientSize = new Size(initW, initH);
        MinimumSize = new Size(820, 500);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = lightMode ? Color.FromArgb(246, 243, 252) : Color.FromArgb(16, 9, 32);

        // 4 个挡位：每个都是一整套合法配置（主机档 + 分辨率 + DLSS + 插帧一起写），
        // 不会再出现“挡位写了 Series S、画质页写了 1440P、F1 里还显示旧值”这种事。
        modes.Add(new Mode("quick", "一键启动", "按画质页那套设定进游戏（推荐）"));
        modes.Add(new Mode("smooth", "低画质运行", "Series X · 1080P 渲染放大到 1440P（DLSS 均衡）· 纹理全开 · 不插帧"));
        modes.Add(new Mode("balanced", "均衡 1440P", "Series X · 1440P · DLSS 画质 · 纹理全开 · 不插帧"));
        modes.Add(new Mode("quality", "画质优先", "Series X · 4K · DLSS 画质 · 纹理全开 · 不插帧"));

        LoadGamePath();
        LoadConfig();
        LoadTexRoom();
        LoadStage();
        LoadLevels();
        LoadExtra();
        DetectInfo();
        selected = 0;   // 默认一键启动（按画质页的设定）
        CreateLog();
        RebuildRects();
        BuildHomeTools();
        BuildSettingsPage();
        BuildSavesPage();
        BuildVideoPage();
        BuildCustomPage();
        BuildLogPage();
        BuildTrainerPage();
        // 自定义画质的滚轮也走消息过滤器：不管焦点在哪个控件上，鼠标停在列表里就能滚
        try { Application.AddMessageFilter(new CusWheelFilter(this)); } catch { }
        LoadUiState();
        NormalizeSettingsFile();
        StartSettingsSync();
        // 4.3.21：整窗拖放注册在部分机器上会抛“DragDrop 注册失败”，先把整窗/深层注册停掉；
        // 目录输入框自己的拖放仍在（tbGame 那几处），不影响选目录。
        // HookDrop(this); HookDrop(pnlSettings); HookDrop(pnlCustom); HookDropDeep(this);
        SetPage(0);
        RebuildRects();

        using (GraphicsPath p = RoundRect(new RectangleF(0, 0, W, H), 16))
            Region = new Region(p);

        status = "已选择：【" + modes[selected].Name + "】 正在识别你的配置…";
    }

    // ================= 路径 / 配置 =================
    // 配置写在启动器自己旁边（不写游戏目录）：这样启动器可以放在任何地方，
    // 游戏目录只读也能用。引擎启动时的工作目录就是这里，读得到这份 toml。
    private string TomlPath()
    {
        return Path.Combine(exeDir, "victory.toml");
    }

    // 启动器旁边这份是主配置；再往游戏目录写一份副本。
    // 有人直接从游戏目录里的启动器/旧快捷方式起，工作目录不同，只写旁边那份引擎就读不到。
    private string[] TomlTargets()
    {
        List<string> t = new List<string>();
        string primary = TomlPath();
        if (primary != "") t.Add(primary);
        if (gameDir != "" && Directory.Exists(gameDir))
        {
            string copy = Path.Combine(gameDir, "victory.toml");
            bool same = false;
            foreach (string x in t) if (SamePath(x, copy)) { same = true; break; }
            if (!same) t.Add(copy);
        }
        return t.ToArray();
    }

    private string TomlSource()
    {
        string best = "";
        DateTime bestTime = DateTime.MinValue;
        foreach (string f in TomlTargets())
        {
            try
            {
                if (!File.Exists(f)) continue;
                DateTime w = File.GetLastWriteTimeUtc(f);
                if (best == "" || w > bestTime) { best = f; bestTime = w; }
            }
            catch { }
        }
        return best;
    }

    private static string DefCache()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "cache");
    }

    private static string DefData()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "data");
    }

    private void LoadGamePath()
    {
        string f = Path.Combine(exeDir, "gamepath.txt");
        if (File.Exists(f))
        {
            string t = File.ReadAllText(f, Encoding.UTF8).Trim().Trim('\uFEFF');
            if (t.Length > 0) gameDir = t;
        }
    }

    // 真正的问题不是“游戏目录里没有 exe”，而是启动器自己没找到游戏：
    // 认目录时只认 exe 旁边那份 gamepath.txt，文件夹一挪就两眼一抹黑。
    // 这里四处找：启动器旁边/父目录/子目录 → 各个盘的常见层级 → 记住上次的路径。
    private static bool IsGameDir(string d)
    {
        return d != "" && Directory.Exists(d) && File.Exists(Path.Combine(d, "game_scarlett_master.exe"));
    }

    private static readonly string[] SkipDirs = { "windows", "winre", "system32", "winsxs", "$recycle.bin", "system volume information", "node_modules", "target", ".git", "appdata" };

    private static void AddTree(List<string> c, string root, int depth)
    {
        if (!Directory.Exists(root)) return;
        c.Add(root);
        if (depth <= 0) return;
        string[] subs;
        try { subs = Directory.GetDirectories(root); } catch { return; }
        foreach (string sub in subs)
        {
            string name = Path.GetFileName(sub).ToLower();
            bool skip = false;
            foreach (string s in SkipDirs) if (name == s) { skip = true; break; }
            if (skip) continue;
            c.Add(sub);
            if (depth > 1) AddTree(c, sub, depth - 1);
        }
    }

    private bool AutoFindGame()
    {
        List<string> c = new List<string>();
        if (gameDir != "") c.Add(gameDir);
        AddTree(c, exeDir, 2);
        string up = exeDir;
        for (int i = 0; i < 3; i++)
        {
            up = Path.GetDirectoryName(up);
            if (up == null || up == "") break;
            AddTree(c, up, 1);
        }
        string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
        AddTree(c, local, 1);
        foreach (string d in c)
        {
            if (IsGameDir(d)) return Remember(d);
        }
        // 还没找到：扫各盘的浅层目录（找到就停，不会整盘死扫）
        try
        {
            foreach (DriveInfo dr in DriveInfo.GetDrives())
            {
                if (dr.DriveType != DriveType.Fixed || !dr.IsReady) continue;
                string root = dr.RootDirectory.FullName;
                int depth = root.StartsWith("C:", StringComparison.OrdinalIgnoreCase) ? 2 : 3;
                List<string> more = new List<string>();
                AddTree(more, root, depth);
                foreach (string d in more)
                {
                    if (IsGameDir(d)) return Remember(d);
                }
            }
        }
        catch { }
        return false;
    }

    private bool Remember(string d)
    {
        gameDir = d;
        try { File.WriteAllText(Path.Combine(exeDir, "gamepath.txt"), d, new UTF8Encoding(false)); }
        catch { }
        Log("自动找到游戏目录：" + d);
        return true;
    }

    // 到底缺什么，说清楚：缺游戏本体、缺 victory.exe、还是目录压根不存在。
    private string ReadyStatus()
    {
        if (gameDir == "") return "还没找到游戏目录，点右上角齿轮手动选";
        if (!Directory.Exists(gameDir)) return "游戏目录不存在：" + gameDir;
        if (!File.Exists(Path.Combine(gameDir, "game_scarlett_master.exe")))
            return "这个目录里没有 game_scarlett_master.exe：" + gameDir;
        if (VictorySource() == "") return "缺 victory.exe：启动器旁边和游戏目录里都没有";
        return "已检测到游戏（victory.exe " + VersionOf(VictorySource()) + "）";
    }

    // 启动器自带那份优先；没有就用游戏目录里那份，不是非得放两份。
    // 4.4：核心可能叫 victory.exe / darner.exe / foxhound 的 Foxhound.exe，
    // 找到哪个就把哪个交给 EngineBinds 去判断它认哪套键位。
    // 引擎选择：游戏目录（或启动器目录）的 engine.txt 写 fox 就走 fox v0.8.2，
    // 写 darner 或不写就走根目录的 Darner 2026.12.01.02。一行字切换，不动别的。
    private string EngineChoice()
    {
        // 4.3.31：只剩 victory.exe（fox）一套引擎。darner 分支已移除，
        // engine.txt 里写什么都不再影响选择，避免又跑到 2026.12.02.20 那个自编版。
        return "fox";
    }

    private string VictorySource()
    {
        if (EngineChoice() == "darner")
        {
            string[] dn = new string[]
            {
                Path.Combine("engine-darner", "victory.exe"),
                Path.Combine("engine-darner", "darner.exe"),
                "darner.exe"
            };
            foreach (string n in dn)
            {
                string a = Path.Combine(gameDir, n);
                if (File.Exists(a)) { EngineBinds.SetExe(a); return a; }
                string b = Path.Combine(exeDir, n);
                if (File.Exists(b)) { EngineBinds.SetExe(b); return b; }
            }
        }
        // 主引擎：根目录那份 victory.exe 就是 fox v0.8.2
        string[] names = { "victory.exe", "Foxhound.exe", "foxhound.exe" };
        foreach (string n in names)
        {
            string bundled = Path.Combine(exeDir, n);
            if (File.Exists(bundled)) { EngineBinds.SetExe(bundled); return bundled; }
        }
        foreach (string n in names)
        {
            string inGame = Path.Combine(gameDir, n);
            if (File.Exists(inGame)) { EngineBinds.SetExe(inGame); return inGame; }
        }
        EngineBinds.SetExe("");
        return "";
    }

    private void LoadConfig()
    {
        cacheDir = DefCache();
        dataDir = DefData();
        string t = TomlSource();
        if (t != "" && File.Exists(t))
        {
            try
            {
                foreach (string line in File.ReadAllLines(t, Encoding.UTF8))
                {
                    string s = line.Trim();
                    if (s.StartsWith("#") || s.StartsWith("[")) continue;
                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = s.Substring(0, eq).Trim();
                    string v = s.Substring(eq + 1).Trim().Trim('\'').Trim('"');
                    if (v == "") continue;
                    if (k == "game_dir") gameDir = v;
                    else if (k == "cache_dir") cacheDir = v;
                    else if (k == "data_dir") dataDir = v;
                }
            }
            catch { }
        }
        if (gameDir == "" || !Directory.Exists(gameDir)) LoadGamePath();
        // 启动器自己那份路径优先：就算游戏/引擎把 victory.toml 重写了，也按这份补回去
        LoadPathsCopy();
        // victory.toml 里可能还留着上一个 Windows 账户的 cache_dir（比如 C:\Users\Administrator\... 
        // 但当前登录的是另一个账户）。路径在、却写不进去，引擎就会每次启动都报着色器缓存写失败、重编。
        NormalizeLocalDirs();
        if (gameDir == "" || !Directory.Exists(gameDir)) LoadGamePath();
        if (!IsGameDir(gameDir)) AutoFindGame();
        try { WriteTomlPaths(); } catch { }
        // 4.3.20：救命档状态从设置文件读回来，重启启动器后按钮不会显示错
        try { rescueOn = RescueChecked(ReadPairs(SettingsPath())); } catch { rescueOn = false; }
        MigrateRescueResolution();
        // 4.4：尽早确认引擎身份（Victory / Darner / foxhound / 未知），
        // 后面的按键绑定页和启动注入都要按它来选文件格式和环境变量。
        try { VictorySource(); } catch { }
    }
    // 4.3.27：老引擎下救命档分辨率固定 960×540，与「低画质运行」靠 rescue.flag 区分。
    // 按钮小到鼠标点不中（表现为“菜单里怎么点都没反应”）。启动时把分辨率抬到 1080P，
    // 低纹理 / 关库映射这两项保留，救命档的其它行为不变。
    private void MigrateRescueResolution()
    {
        if (!rescueOn) return;
        try
        {
            Dictionary<string, string> cur = ReadPairs(SettingsPath());
            string mode = cur.ContainsKey("VICTORY_DISPLAY_MODE") ? cur["VICTORY_DISPLAY_MODE"].Trim() : "";
            if (string.Equals(mode, RescueMode, StringComparison.OrdinalIgnoreCase)) return;
            Dictionary<string, string> set = new Dictionary<string, string>();
            set["VICTORY_DISPLAY_MODE"] = RescueMode;
            ApplySettings(set, new List<string>(), false);
            Log("救命档分辨率 " + mode + " → " + RescueMode + "（旧值会让游戏菜单缩到点不中）");
        }
        catch { }
    }

    // 4.3.27：老引擎（2026.12.01）没有 TEXTURE_QUALITY，救命档没法靠“低纹理”与
    // 「低画质运行」区分（两者都是 960×540 + 关库映射）。改成在启动器目录放 rescue.flag 当标记。
    private static string RescueFlagPath()
    {
        try { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "rescue.flag"); }
        catch { return ""; }
    }

    // 救命档只认这两项同时成立，避免 F1 里只改了一半时按钮误显示为“开”
    private static bool RescueChecked(Dictionary<string, string> s)
    {
        if (!DarnerEngine)
        {
            string fp = RescueFlagPath();
            return fp != "" && File.Exists(fp);
        }
        if (s == null) return false;
        string mode = s.ContainsKey("VICTORY_DISPLAY_MODE") ? s["VICTORY_DISPLAY_MODE"].Trim() : "";
        string map = s.ContainsKey("VICTORY_LIBRARY_MAP") ? s["VICTORY_LIBRARY_MAP"].Trim() : "";
        string tex = s.ContainsKey("VICTORY_TEXTURE_QUALITY") ? s["VICTORY_TEXTURE_QUALITY"].Trim() : "";
        if (string.Equals(mode, RescueMode, StringComparison.OrdinalIgnoreCase)
            && string.Equals(map, "0", StringComparison.OrdinalIgnoreCase))
            return true;
        // 旧版 4.3.22 / 4.3.23 的救命档是 960×540 / 800×450：只有同时带低纹理才算，避免「低画质运行」的 960×540 误亮
        return (string.Equals(mode, "960x540", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode, "800x450", StringComparison.OrdinalIgnoreCase))
            && string.Equals(map, "0", StringComparison.OrdinalIgnoreCase)
            && string.Equals(tex, "low", StringComparison.OrdinalIgnoreCase);
    }

    private static bool DirWritable(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return false;
        try
        {
            string full = Path.GetFullPath(dir.Trim().Trim('"'));
            Directory.CreateDirectory(full);
            string probe = Path.Combine(full, ".write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    private void NormalizeLocalDirs()
    {
        string defC = DefCache(), defD = DefData();
        if (!DirWritable(cacheDir))
        {
            Log("缓存目录不可写，改回当前账户默认：" + cacheDir + " → " + defC);
            cacheDir = defC;
        }
        if (!DirWritable(dataDir))
        {
            Log("数据目录不可写，改回当前账户默认：" + dataDir + " → " + defD);
            dataDir = defD;
        }
    }

    private bool GameReady()
    {
        return IsGameDir(gameDir) && VictorySource() != "";
    }

    private static string VersionOf(string path)
    {
        if (!File.Exists(path)) return "";
        try
        {
            string ascii = Encoding.ASCII.GetString(File.ReadAllBytes(path));
            Match m = Regex.Match(ascii, @"20\d\d\.\d\d\.\d\d\.\d\d");
            if (m.Success) return m.Value;
            // 有些版本号写成 2026.11.27-17（带短横线、只有三段），也要认得出来
            m = Regex.Match(ascii, @"20\d\d\.\d\d\.\d\d(?:[.\-]\d{1,2})?");
            if (m.Success) return m.Value.Replace('-', '.');
            // 自己编的 exe 里没有版本号：用文件时间，显示成 2026.11.30.01 这样
            DateTime t = File.GetLastWriteTime(path);
            return t.ToString("yyyy.MM.dd.HH");
        }
        catch { }
        return "";
    }

    // 不再往游戏目录里塞 victory.exe：引擎可以从启动器自己这个文件夹跑，
    // 只要 victory.toml 里有 game_dir，再把游戏本体路径当参数传进去就行。

    // D3D12Core.dll 在引擎旁边（压缩包根目录）或者在 D3D12 子目录里都算有：
    // 新版包直接把它放在根目录，解压到哪都能用，不用再管子文件夹。
    private static bool HasD3D12(string dir)
    {
        try
        {
            if (File.Exists(Path.Combine(dir, "D3D12Core.dll"))) return true;
            return File.Exists(Path.Combine(dir, "D3D12", "D3D12Core.dll"));
        }
        catch { return false; }
    }

    private bool EnsureVictory(out string note)
    {
        string bundled = VictorySource();
        if (bundled == "")
        {
            note = "找不到 victory.exe：把它放在启动器旁边（和这个 exe 同一层）";
            return false;
        }
        string where = Path.GetDirectoryName(bundled);
        note = "用 " + (where == exeDir ? "启动器旁边的" : "游戏目录里的") + " victory.exe " + VersionOf(bundled) + "，不动游戏目录";
        if (!HasD3D12(where))
            note += "（缺 D3D12\\D3D12Core.dll，Win10 上会起不来）";
        return true;
    }

    private void DetectInfo()
    {
        victoryVer = VersionOf(Path.Combine(exeDir, "victory.exe"));
        try
        {
            string logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "logs");
            if (Directory.Exists(logs))
            {
                FileInfo newest = null;
                foreach (string path in Directory.GetFiles(logs, "*.log"))
                {
                    FileInfo fi = new FileInfo(path);
                    if (newest == null || fi.LastWriteTimeUtc > newest.LastWriteTimeUtc) newest = fi;
                }
                if (newest != null)
                {
                    string head = ReadHead(newest.FullName, 200000);
                    Match m2 = Regex.Match(head, "adapter=\"([^\"]+)\"");
                    if (m2.Success) gpuName = m2.Groups[1].Value;
                }
            }
        }
        catch { }
    }

    // ---- 硬件识别 + AI 推荐 ----
    private void DetectHardware()
    {
        try
        {
            ManagementObjectSearcher cs = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (ManagementObject mo in cs.Get())
            {
                object v = mo["TotalPhysicalMemory"];
                if (v != null) ramGb = Convert.ToDouble(v) / 1073741824.0;
            }
        }
        catch { }
        try
        {
            List<string> found = new List<string>();
            ManagementObjectSearcher gs = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (ManagementObject mo in gs.Get())
            {
                string n = (mo["Name"] == null ? "" : mo["Name"].ToString()).Trim();
                if (n == "") continue;
                string low = n.ToLower();
                if (low.Contains("virtual") || low.Contains("basic") || low.Contains("remote")) continue;
                found.Add(n);
            }
            // 优先独显：NVIDIA > Radeon RX > 日志里认到的 > 第一个（避免抓到核显）
            string pick = "";
            foreach (string n in found) if (n.ToLower().Contains("nvidia") || n.ToLower().Contains("geforce")) { pick = n; break; }
            if (pick == "") foreach (string n in found) if (n.ToLower().Contains("radeon rx") || n.ToLower().Contains("arc")) { pick = n; break; }
            if (pick == "" && gpuName != "" && gpuName.ToLower().Contains("rtx")) pick = gpuName;
            if (pick == "" && found.Count > 0) pick = found[0];
            if (pick != "") gpuName = pick;
        }
        catch { }
        try
        {
            int sum = 0;
            ManagementObjectSearcher ps = new ManagementObjectSearcher("SELECT AllocatedBaseSize FROM Win32_PageFileUsage");
            foreach (ManagementObject mo in ps.Get())
            {
                object v = mo["AllocatedBaseSize"];
                if (v != null) sum += Convert.ToInt32(v);
            }
            pagefileMb = sum;
        }
        catch { }
        // 显存：先问 nvidia-smi（WMI 的 AdapterRAM 在 4G 以上会截断），拿不到再退回 WMI
        try
        {
            ProcessStartInfo si = new ProcessStartInfo("nvidia-smi.exe", "--query-gpu=memory.total --format=csv,noheader,nounits");
            si.UseShellExecute = false;
            si.RedirectStandardOutput = true;
            si.CreateNoWindow = true;
            using (Process p = Process.Start(si))
            {
                string line = p.StandardOutput.ReadLine();
                p.WaitForExit(3000);
                if (line != null)
                {
                    double mb;
                    if (double.TryParse(line.Trim(), out mb) && mb > 0) vramGb = mb / 1024.0;
                }
            }
        }
        catch { }
        if (vramGb <= 0)
        {
            // WMI 的 AdapterRAM 是 32 位，4GB 以上会被截成 4GB；12GB 卡于是被误判成 8GB 档，
            // 自定义画质里 4X/6X 一保存就被压回 2X。先读显卡驱动的 64 位 qwMemorySize。
            try
            {
                Microsoft.Win32.RegistryKey cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                double best = 0;
                if (cls != null)
                {
                    foreach (string sub in cls.GetSubKeyNames())
                    {
                        try
                        {
                            Microsoft.Win32.RegistryKey k = cls.OpenSubKey(sub);
                            if (k == null) continue;
                            object qw = k.GetValue("HardwareInformation.qwMemorySize");
                            if (qw != null)
                            {
                                double g = Convert.ToUInt64(qw) / 1073741824.0;
                                if (g > best) best = g;
                            }
                            k.Close();
                        }
                        catch { }
                    }
                    cls.Close();
                }
                if (best > 0) vramGb = best;
            }
            catch { }
        }
        if (vramGb <= 0)
        {
            try
            {
                ManagementObjectSearcher vs = new ManagementObjectSearcher("SELECT AdapterRAM FROM Win32_VideoController");
                double best = 0;
                foreach (ManagementObject mo in vs.Get())
                {
                    object v = mo["AdapterRAM"];
                    if (v == null) continue;
                    double g = Convert.ToDouble(v) / 1073741824.0;
                    if (g > best) best = g;
                }
                vramGb = best;
            }
            catch { }
        }
        gpuTier = TierOf(gpuName);
    }

    // 4.3.7：插帧倍数按显存封顶。
    // 朋友的 RTX 5060 8GB 日志：F1 里存了 6X，整局 Streamline 每帧报
    // "Exceeded VRAM budget"（47 分钟 23795 次），贴图排队等显存、单帧超 100ms，画面一顿一顿。
    // 显存不到 9.6GB（8GB 档）的机器，4X/6X 一律压回 2X。
    // 12GB 卡不要再套 11.5GB 阈值：4070 Ti 的驱动有的报 11.2–11.9GB，按 11.5 卡会被误压成 2X。
    private int MaxFramegen()
    {
        return (vramGb > 0 && vramGb < 9.6) ? 2 : 6;
    }

    // 12G 卡（4070 Ti / 3080 12G）的坑：Series X 的 1440P 纹理池 + 2X 插帧会一路
    // “Exceeded VRAM budget”，跑十分钟后掉到 8-10 帧，存档也会因为内存/显存被顶住写不进去。
    // 12G 必须按 1080 渲染 → 1440 输出 + 纹理 62%，不能跟 16G 卡用同一套。
    private bool TightVram12()
    {
        return vramGb > 0 && vramGb < 13.0;
    }

    private string ClampFramegen(string value)
    {
        return ClampFramegen(value, "");
    }

    // FSR 3 / FSR 4 帧生成最高只有 2X；3X/4X/5X/6X 是 DLSS MFG（40/50 系）才有的。
    // 选了 AMD 补帧还留着 3X，引擎实际只做 2X，界面和文件对不上，所以在这里按类型钳住。
    private string ClampFramegen(string value, string fgType)
    {
        int n;
        if (string.IsNullOrEmpty(value) || !int.TryParse(value.Trim(), out n)) return value;
        int max = MaxFramegen();
        bool fsr = (fgType == "fsr" || fgType == "fsr4");
        if (fsr && max > 2) max = 2;
        return (n > max) ? max.ToString() : value;
    }

    private static int TierOf(string name)
    {
        if (name == null) return 0;
        Match m = Regex.Match(name, @"RTX\s*([2-5])\d{3}", RegexOptions.IgnoreCase);
        if (m.Success) return int.Parse(m.Groups[1].Value) * 10;
        if (Regex.IsMatch(name, @"GTX\s*16", RegexOptions.IgnoreCase)) return 16;
        if (Regex.IsMatch(name, @"RX\s*[6-9]\d{3}", RegexOptions.IgnoreCase)) return 0; // AMD FSR
        return 0;
    }

    private void ComputePlan()
    {
        if (gpuTier < 0) DetectHardware();

        if (gpuTier == 50 || gpuTier == 40)
        {
            planFg = "2";
            planFgType = "dlss";
            planDlss = TightVram12() ? "balanced" : "quality";
            // 4.3.8：50/40 系不能一刀切 1440P。8G 的 5060 / 4060 与 16G 的 5060 Ti 同待遇，
            // 8G 卡跑 1440P 原生本来就贴着显存上限（引擎 #788：5060 8GB 连续 out of VRAM）。
            // 4.3.19：12G 卡也别 1440 原生 + 2X；改成 1080 渲染 → 1440 输出。
            if (vramGb > 0 && vramGb < 13.0)
            {
                planRes = "1080to1440";
                planResLabel = "1080P 渲染 → 1440P";
            }
            else
            {
                planRes = "1440";
                planResLabel = "1440P";
            }
        }
        else if (gpuTier == 30 || gpuTier == 20)
        {
            planFg = "2";
            planFgType = "auto";   // DLSS 插帧不行就自动走 AMD FSR
            planDlss = TightVram12() ? "balanced" : "quality";
            planRes = "1080to1440";
            planResLabel = "1080P 渲染 → 1440P";
        }
        else
        {
            planFg = "2";
            planFgType = "fsr";
            planDlss = TightVram12() ? "balanced" : "quality";
            planRes = "1080to1440";
            planResLabel = "1080P 渲染 → 1440P";
        }

        // 32G 内存 + 10G 页文件也会把 6.5GB 的虚拟机申请顶掉，存档写一半就断。
        // 16G 机器仍按 60GB；32G 机器至少 48GB 才够这游戏 + 插帧 + 存档。
        planNeedPagefile = ramGb > 0 &&
            ((ramGb <= 16.5 && pagefileMb < 60 * 1024) ||
             (ramGb > 16.5 && ramGb <= 40.0 && pagefileMb < 48 * 1024));

        StringBuilder sb = new StringBuilder();
        sb.Append(gpuName == "" ? "显卡未识别" : gpuName);
        if (ramGb > 0) sb.Append(" · " + ramGb.ToString("0.0") + "GB 内存");
        sb.Append(" → " + planResLabel + " + " + planFg + "X 插帧");
        if (gpuTier == 30 || gpuTier == 20) sb.Append("（DLSS 不行自动换 AMD FSR）");
        if (gpuTier == 0) sb.Append("（非 RTX：走 AMD FSR）");
        if (vramGb > 0 && vramGb < 9.5) sb.Append("（8G 显存：纹理 74% 按需）");
        else if (TightVram12()) sb.Append("（12G 显存：1080 渲染 + 纹理 62% 安全档）");
        planText = sb.ToString();
        string g = gpuName.Replace("NVIDIA ", "").Replace("GeForce ", "").Replace("AMD ", "").Replace("(TM) ", "").Replace("(R) ", "");
        planShort = (g == "" ? "显卡未识别" : g) + (ramGb > 0 ? " · " + ramGb.ToString("0.0") + "GB" : "") + " → " + planResLabel + " + " + planFg + "X";
        Log("AI 识别：" + planText + "；物理内存 " + ramGb.ToString("0.0") + "GB，虚拟内存 " + (pagefileMb / 1024) + "GB"
            + (vramGb > 0 ? "，显存 " + vramGb.ToString("0.0") + "GB（贴图策略按它自动选）" : "")
            + (planNeedPagefile ? "，建议把虚拟内存加到 64GB" : ""));
    }

    // 这些键是“按模式”的：切模式时没写到的必须删掉，否则会残留上个模式的设置
    // （比如先点性能模式留下 S_RES=720，再切 AI 就会带着 720 一起跑）。
    // 操作方式这几个键：启动器说了算，F1 里怎么改都会被启动器按回去
    private static readonly string[] InputKeys = new string[] {
        "VICTORY_MNK", "VICTORY_NATIVE_MOUSE", "VICTORY_MOUSE_CAPTURE", "VICTORY_CONTROLS", "VICTORY_MNK_BINDINGS",
        "VICTORY_PADS_ONLY", "VICTORY_PROMPTS", "VICTORY_MENU_PAD"
    };

    private static readonly string[] ModeKeys = new string[] {
        "VICTORY_MENU_FPS", "VICTORY_FRAME_INTERVAL_MS", "VICTORY_MENU_DLSS", "VICTORY_MENU_FG_TYPE",
        "VICTORY_MENU_CONSOLE", "VICTORY_MENU_RES", "VICTORY_MENU_S_RES", "VICTORY_MENU_FRAMEGEN",
        "VICTORY_AMBIENT", "VICTORY_AMBIENT_AIR", "VICTORY_AMBIENT_SPECULAR",
        "VICTORY_TEXTURE_ROOM_PERCENT", "VICTORY_LEVELS_ON_DEMAND", "VICTORY_PICKED_MB", "VICTORY_KEEP_SNAPSHOTS_MB",
        // 4.3.21 K 同款低配档：只放在 Series S/救命档，切回 1440/4K 或 AI 推荐时一并清掉
        "VICTORY_VRAM_BUDGET_MB", "VICTORY_DISPLAY_MODE", "VICTORY_LIBRARY_MAP", "VICTORY_RELAY",
        "VICTORY_POOL_SMALL", "VICTORY_TEXTURE_CATCHUP", "VICTORY_PIPELINE_WORKERS", "VICTORY_TITLE_FPS"
    };

    private static List<string> ModeRemove(Dictionary<string, string> set)
    {
        List<string> remove = new List<string>();
        foreach (string k in ModeKeys) if (!set.ContainsKey(k)) remove.Add(k);
        return remove;
    }

    private void ApplyAiPlan()
    {
        if (planRes == "") ComputePlan();
        Dictionary<string, string> set = new Dictionary<string, string>();
        List<string> remove = new List<string>();
        AddInputSettings(set, remove);
        set["VICTORY_MENU_FPS"] = "1000";
        set["VICTORY_FRAME_INTERVAL_MS"] = "0";
        set["VICTORY_MENU_CONSOLE"] = "series-x";
        set["VICTORY_MENU_RES"] = planRes;
        set["VICTORY_MENU_DLSS"] = planDlss;
        // 4.3.31 实测：这台机器上 2X 插帧会把基础帧从 25 拖到 13，AI 推荐也不再默认开。
        set["VICTORY_MENU_FRAMEGEN"] = "0";
        set["VICTORY_MENU_FG_TYPE"] = planFgType;
        // 贴图：8G/10G 由 AI 给一套安全值；12G 以上不写覆盖值，让引擎走默认 80% + 插帧预留，
        // 避免把「70% 且没有插帧预留」这种省显存设置带进 1440P + 2X，越跑越爆。
        Dictionary<string, string> curTex = ReadPairs(SettingsPath());
        foreach (string k in new string[] { "VICTORY_PICKED_MB", "VICTORY_KEEP_SNAPSHOTS_MB" })
            if (curTex.ContainsKey(k)) set[k] = curTex[k];
        string aiRoom = "", aiLv = "";
        if (vramGb > 0 && vramGb < 9.5) { aiRoom = "74"; aiLv = "1"; }
        else if (vramGb > 0 && vramGb < 11.5) { aiRoom = "76"; aiLv = "1"; }
        else if (TightVram12()) { aiRoom = "62"; aiLv = "1"; }
        if (aiRoom != "")
        {
            set["VICTORY_TEXTURE_ROOM_PERCENT"] = aiRoom;
            set["VICTORY_LEVELS_ON_DEMAND"] = aiLv;
        }

        remove.AddRange(ModeRemove(set));
        // 点“AI 推荐”就是明确要这套，旧分辨率/旧纹理不能再把它顶回去。
        ApplySettings(set, remove, true);
        if (aiRoom != "")
        {
            try
            {
                Dictionary<string, string> aiTex = new Dictionary<string, string>();
                aiTex["VICTORY_TEXTURE_ROOM_PERCENT"] = aiRoom;
                aiTex["VICTORY_LEVELS_ON_DEMAND"] = aiLv;
                ApplySettings(aiTex, new List<string>(), true);
                SyncTexFields(aiRoom, aiLv);
            }
            catch { }
        }
        else
        {
            // 自动档：把启动器里的文本框也清空，别让界面还显示旧的 70/74。
            try { SyncTexFields("", "1"); } catch { }
        }
        Log("AI 推荐写入：" + planText + "（RES=" + planRes + "，DLSS=" + planDlss + "，FRAMEGEN=" + ClampFramegen(planFg) + "，FG_TYPE=" + planFgType
            + (aiRoom != "" ? "，纹理 " + aiRoom + "%/按需" : "，纹理由引擎自动（80% + 插帧预留）") + "）");
    }

    // 内存不足提示：只给建议，不拦人。64GB 开不到就按空闲空间给一个够得着的数，
    // 玩家点「是」照样直接进游戏（慢一点、崩的概率高一点，那是他的选择）。
    private void RefreshPagefile()
    {
        try
        {
            int sum = 0;
            ManagementObjectSearcher ps = new ManagementObjectSearcher("SELECT AllocatedBaseSize FROM Win32_PageFileUsage");
            foreach (ManagementObject mo in ps.Get())
            {
                object v = mo["AllocatedBaseSize"];
                if (v != null) sum += Convert.ToInt32(v);
            }
            pagefileMb = sum;
        }
        catch { }
    }

    private bool ShowMemoryTip()
    {
        // 16G 机器页文件不到 60GB、32G 机器不到 48GB 都要提醒。
        // 4.3.19：31.8GB + 10GB 页文件就是日志里那台 4070 Ti；6.5GB 申请被拒、存档写一半断掉。
        bool small = ramGb > 0 && ramGb <= 16.5;
        bool mid = ramGb > 16.5 && ramGb <= 40.0;
        if (!small && !mid) return true;
        if (small && pagefileMb >= 60 * 1024) return true;
        if (mid && pagefileMb >= 48 * 1024) return true;
        long wantMb = small ? 65536 : 49152;
        try
        {
            // 按游戏所在盘的空闲空间给建议：留 8GB 余量，最低给 16GB，够不着就不硬推 64GB。
            DriveInfo d = new DriveInfo(Path.GetPathRoot(gameDir));
            double freeGb = d.AvailableFreeSpace / 1073741824.0;
            long fitMb = (long)(Math.Floor(freeGb - 8) * 1024);
            if (fitMb < wantMb) wantMb = Math.Max(small ? 16384 : 32768, fitMb);
        }
        catch { }
        string pf = pagefileMb > 0 ? ("当前约 " + (pagefileMb / 1024) + "GB") : "当前没读到";
        DialogResult r = MessageBox.Show(this,
            "物理内存 " + ramGb.ToString("0.0") + "GB，虚拟内存" + pf + "。\r\n" +
            "这游戏吃内存，页文件偏小会更容易闪退、进世界更慢，存档也可能写一半就断。\r\n\r\n" +
            "能开到 " + (small ? "64GB" : "48GB") + " 最稳；盘上空闲不够的话，开到 " + (wantMb / 1024) + "GB 也管用。\r\n" +
            "不想动系统设置也没关系，点「是」照样能进游戏，只是慢一点、崩的概率高一点。\r\n\r\n" +
            "怎么开：右键「此电脑」→ 属性 → 高级系统设置 → 性能「设置」→ 高级 → 虚拟内存「更改」\r\n" +
            "  取消「自动管理」→ 选空闲够的盘 → 自定义 初始/最大 都填 " + wantMb + " MB → 点「设置」→ 确定 → 重启。\r\n\r\n" +
            "现在继续启动吗？",
            "内存偏小（不设也能进）", MessageBoxButtons.YesNo, MessageBoxIcon.Information,
            MessageBoxDefaultButton.Button1);
        Log("内存提示：物理 " + ramGb.ToString("0.0") + "GB，建议页文件 " + (wantMb / 1024) + "GB，用户选择 " + (r == DialogResult.Yes ? "继续启动" : "先不启动"));
        return r == DialogResult.Yes;
    }

    private static string ReadHead(string path, int bytes)    {
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            int n = (int)Math.Min(bytes, fs.Length);
            byte[] buf = new byte[n];
            fs.Read(buf, 0, n);
            return Encoding.UTF8.GetString(buf);
        }
    }

    private void RebuildRects()
    {
        rowRects = new Rectangle[modes.Count];
        // 两列网格：一列 8 行太长，右边空；两列 4 行更像“选一个模式”的卡片墙
        // 4.3.27：矮窗（<640）把卡片压薄，给下面的状态行腾地方，否则状态字会压在卡片上
        bool tightRows = H < 640;
        int gapX = 18, gapY = tightRows ? 10 : 18, h = tightRows ? 62 : 80;
        int cardTop = tightRows ? 122 : 124;
        int colW = (CW - gapX) / 2;
        for (int i = 0; i < modes.Count; i++)
        {
            int c = i % 2, r = i / 2;
            rowRects[i] = new Rectangle(CX + c * (colW + gapX), cardTop + r * (h + gapY), colW, h);
        }
        btnStart = new Rectangle(CX, H - 88, CW, 60);
        int ug = 12, n = 5, uw = (CW - ug * (n - 1)) / n, uy = H - 150;
        btnClearCache = new Rectangle(CX, uy, uw, 46);
        btnReloadShaders = new Rectangle(CX + uw + ug, uy, uw, 46);
        btnKill = new Rectangle(CX + (uw + ug) * 2, uy, uw, 46);
        btnRestart = new Rectangle(CX + (uw + ug) * 3, uy, uw, 46);
        btnRescue = new Rectangle(CX + (uw + ug) * 4, uy, uw, 46);
        // 4.3.27：窄窗（<1024）顶栏塞不下标题 + 打赏 + 键位设置 + 操作开关，
        // 以前这些控件从右往左排，会直接压在“小寞启动器”标题上（尤其 125%/150% 缩放的小屏本）。
        // 窄窗时把这三个控件挪到第二行，从内容左边界开始排，标题缩一号。
        bool narrowTop = W < 1024;
        topIcons[0] = new Rectangle(W - 130, 30, 32, 32);
        if (narrowTop)
        {
            btnTopTip = new Rectangle(CX, 62, 96, 32);
            btnBinds = new Rectangle(CX + 104, 62, 96, 32);
            segInput = new Rectangle(CX + 104 + 96 + 10, 62, 200, 32);
        }
        else
        {
            segInput = new Rectangle(W - 186 - 244, 28, 244, 36);
            btnBinds = new Rectangle(W - 186 - 244 - 126, 29, 106, 34);
            btnTopTip = new Rectangle(btnBinds.X - 116, 29, 106, 34);
        }
        topIcons[1] = new Rectangle(W - 92, 30, 32, 32);
        topIcons[2] = new Rectangle(W - 54, 30, 32, 32);
        // 导航：整条都能点，不只是图标
        for (int i = 0; i < railIcons.Length; i++)
            railIcons[i] = new Rectangle(RailX + 8, 158 + i * 60, RailW - 16, 52);
    }

    // ================= 页面切换 =================
    private void SetPage(int p)
    {
        // 切页前先把改动落盘：自定义导航栏不一定抢焦点，输入框的 Leave 不保证会触发。
        if (tbCache != null && tbCache.Text.Trim() != "" && !SamePath(tbCache.Text.Trim(), cacheDir))
            ApplyCachePathFromUi(true);
        if (tbData != null && tbData.Text.Trim() != "" && !SamePath(tbData.Text.Trim(), dataDir))
            ApplyDataPathFromUi(true);
        page = p;
        if (pnlSettings != null) pnlSettings.Visible = (p == 1);
        if (pnlSaves != null) pnlSaves.Visible = (p == 2);
        if (pnlVideo != null) pnlVideo.Visible = (p == 3);
        if (pnlCustom != null) pnlCustom.Visible = (p == 4);
        if (pnlLog != null) pnlLog.Visible = (p == 5);
        if (pnlTrainer != null) pnlTrainer.Visible = (p == 6);
        if (pnlHomeTools != null)
        {
            pnlHomeTools.Visible = (p == 0);
            pnlHomeTools.BringToFront();
        }
        if (p == 1) { RelayoutSettings(); RefreshSettingsUi(); RefreshLogUi(); }
        if (p == 2) RefreshSavesUi();
        if (p == 3) RefreshVideoUi();
        if (p == 4) { RefreshVideoUi(); RefreshCustomUi(); }
        if (p == 5) RefreshRunView(false);
        if (p == 6) RefreshTrainerUi();
        Invalidate();
    }

    // ================= 控件工厂 =================
    // 全局字号系数：整页的字都放大一点（R★ 版页面留白多了，小字在 1180 宽下太细）
    private const float FontScale = 1.16f;

    private static Label MakeLabel(string text, int x, int y, int w, int h, bool bold, float size, Color color)
    {
        Label l = new Label();
        l.Text = text;
        l.AutoSize = false;
        l.Location = new Point(x, y);
        l.Size = new Size(w, Math.Max(h, (int)(size * FontScale * 1.85f)));
        l.Font = UI(size * FontScale, bold ? FontStyle.Bold : FontStyle.Regular);
        l.ForeColor = color;
        return l;
    }

    private static TextBox MakeBox(int x, int y, int w, int h, bool readOnly, bool multi)
    {
        TextBox tb = new TextBox();
        tb.Location = new Point(x, y);
        tb.Size = new Size(w, h);
        tb.BackColor = lightMode ? Color.FromArgb(251, 250, 254) : Color.FromArgb(42, 28, 78);
        tb.ForeColor = Ink;
        tb.BorderStyle = BorderStyle.FixedSingle;
        RoundControl(tb, 6f);
        tb.Font = UI(10.5f);
        tb.ReadOnly = readOnly;
        if (multi)
        {
            tb.Multiline = true;
            tb.ScrollBars = ScrollBars.Vertical;
            tb.WordWrap = true;
        }
        return tb;
    }

    // ============ 液态玻璃：卡片、圆角、滚轮 ============
    // 一块玻璃卡片：投影 + 半透明渐变面 + 1px 亮边 + 顶部高光
    private static void GlassCard(Graphics g, RectangleF rc, float radius, int strength)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath sp = RoundRect(new RectangleF(rc.X, rc.Y + 6, rc.Width, rc.Height), radius))
        using (SolidBrush sb = new SolidBrush(Color.FromArgb(lightMode ? 18 : 60, 0, 0, 0)))
            g.FillPath(sb, sp);
        using (GraphicsPath p = RoundRect(rc, radius))
        {
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(rc.X, rc.Y - 2, rc.Width, rc.Height + 4),
                lightMode ? Color.FromArgb(252, 252, 253) : Color.FromArgb(strength, 255, 255, 255),
                lightMode ? Color.FromArgb(245, 244, 247) : Color.FromArgb((int)(strength * 0.28f), 255, 255, 255), 90f))
                g.FillPath(b, p);
            using (Pen edge = new Pen(GB(78), 1f))
                g.DrawPath(edge, p);
            using (Pen hi = new Pen(GB(150), 1f))
            {
                float y = rc.Y + 1.2f, x0 = rc.X + radius * 0.6f, x1 = rc.Right - radius * 0.6f;
                if (x1 > x0) g.DrawLine(hi, x0, y, x1, y);
            }
        }
    }

    // 子控件自己也开双缓冲：玻璃面板是半透明的，不双缓冲时父窗一刷就看见底
    // 输入类控件（文本框 / 列表框 / 树 / 终端）本身是方角的：给它们裁一个圆角，
    // 页面卡片现在是实色底，圆角外直接露出卡片底色，看着才跟按钮是一套的。
    private static void RoundControl(Control c, float r)
    {
        Action apply = delegate
        {
            if (c.Width <= 0 || c.Height <= 0) return;
            try { c.Region = new Region(RoundRect(new RectangleF(0, 0, c.Width, c.Height), r)); }
            catch { }
        };
        c.SizeChanged += delegate { apply(); };
        apply();
    }
    // 输入框外框：系统 TextBox 的 FixedSingle 是方角深灰 1px，裁圆角以后四个角会留下被切掉的
    // 硬边（日光版看着像“黑框”）。改成无边框 TextBox + 自绘圆角外框，边框和内边距都跟按钮一套。
    private static void PaintSoftFrame(object sender, PaintEventArgs pe, Color edge)
    {
        Panel p = sender as Panel;
        if (p == null) return;
        Graphics g = pe.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        RectangleF rc = new RectangleF(0.5f, 0.5f, p.Width - 1.5f, p.Height - 1.5f);
        using (GraphicsPath path = RoundRect(rc, 8f))
        using (Pen pen = new Pen(edge, 1f))
            g.DrawPath(pen, path);
    }

    private static void DressInput(Control parent, TextBox tb)
    {
        if (parent == null || tb == null || tb.Parent == null) return;
        int x = tb.Left, y = tb.Top, w = tb.Width, h = tb.Height;
        Color idle = lightMode ? Color.FromArgb(214, 208, 232) : Color.FromArgb(90, 255, 255, 255);
        Color focus = lightMode ? Color.FromArgb(150, 116, 246) : Color.FromArgb(180, 170, 255);
        Panel frame = new Panel();
        frame.Location = new Point(x - 1, y - 1);
        frame.Size = new Size(w + 2, h + 2);
        frame.BackColor = lightMode ? Color.White : Color.FromArgb(42, 28, 78);
        frame.Tag = idle;
        frame.Paint += delegate(object s, PaintEventArgs pe) { PaintSoftFrame(s, pe, (Color)((Panel)s).Tag); };
        RoundControl(frame, 8f);
        parent.Controls.Add(frame);
        parent.Controls.Remove(tb);
        tb.BorderStyle = BorderStyle.None;
        tb.BackColor = frame.BackColor;
        tb.Location = new Point(8, Math.Max(0, (frame.Height - tb.Height) / 2));
        tb.Width = Math.Max(20, w - 16);
        frame.Controls.Add(tb);
        tb.Enter += delegate { frame.Tag = focus; frame.Invalidate(); };
        tb.Leave += delegate { frame.Tag = idle; frame.Invalidate(); };
    }

    private static void DressList(Control parent, ListBox lb)
    {
        if (parent == null || lb == null || lb.Parent == null) return;
        int x = lb.Left, y = lb.Top, w = lb.Width, h = lb.Height;
        Color idle = lightMode ? Color.FromArgb(214, 208, 232) : Color.FromArgb(90, 255, 255, 255);
        Panel frame = new Panel();
        frame.Location = new Point(x - 1, y - 1);
        frame.Size = new Size(w + 2, h + 2);
        frame.BackColor = lb.BackColor;
        frame.Tag = idle;
        frame.Paint += delegate(object s, PaintEventArgs pe) { PaintSoftFrame(s, pe, (Color)((Panel)s).Tag); };
        RoundControl(frame, 8f);
        parent.Controls.Add(frame);
        parent.Controls.Remove(lb);
        lb.BorderStyle = BorderStyle.None;
        lb.Location = new Point(1, 1);
        lb.Size = new Size(w - 2, h - 2);
        RoundControl(lb, 6f);
        frame.Controls.Add(lb);
    }

    private static void DressTree(Control parent, TreeView tv)
    {
        if (parent == null || tv == null || tv.Parent == null) return;
        int x = tv.Left, y = tv.Top, w = tv.Width, h = tv.Height;
        Color idle = lightMode ? Color.FromArgb(214, 208, 232) : Color.FromArgb(90, 255, 255, 255);
        Panel frame = new Panel();
        frame.Location = new Point(x - 1, y - 1);
        frame.Size = new Size(w + 2, h + 2);
        frame.BackColor = tv.BackColor;
        frame.Tag = idle;
        frame.Paint += delegate(object s, PaintEventArgs pe) { PaintSoftFrame(s, pe, (Color)((Panel)s).Tag); };
        RoundControl(frame, 8f);
        parent.Controls.Add(frame);
        parent.Controls.Remove(tv);
        tv.BorderStyle = BorderStyle.None;
        tv.Location = new Point(1, 1);
        tv.Size = new Size(w - 2, h - 2);
        RoundControl(tv, 6f);
        frame.Controls.Add(tv);
    }

    private static void SetDb(Control c)
    {
        try
        {
            System.Reflection.PropertyInfo pi = c.GetType().GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (pi != null) pi.SetValue(c, true, null);
        }
        catch { }
    }

    // 页面卡片用“实色底”而不是半透明白：半透明的话，子控件（按钮）圆角处只能铺一个
    // 近似色，每个角都会露出一块深色方块。实色之后，按钮的底色 = 卡片底色 = 完全无缝。
    private static Color CardSolid { get { return lightMode ? Color.FromArgb(250, 247, 254) : Color.FromArgb(45, 32, 74); } }

    private void MakeGlassPanel(Panel p)
    {
        SetDb(p);
        p.BackColor = CardSolid;
        p.Paint += delegate(object s, PaintEventArgs pe)
        {
            Graphics g = pe.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF rc = new RectangleF(0.5f, 0.5f, p.Width - 1.5f, p.Height - 1.5f);
            using (GraphicsPath path = RoundRect(rc, 18f))
            {
                using (Pen edge = new Pen(lightMode ? Color.FromArgb(228, 223, 240) : GB(78), 1f))
                    g.DrawPath(edge, path);
                using (Pen hi = new Pen(GB(110), 1f))
                {
                    float y = rc.Y + 1.2f, x0 = rc.X + 11f, x1 = rc.Right - 11f;
                    if (x1 > x0) g.DrawLine(hi, x0, y, x1, y);
                }
            }
        };
        p.Resize += delegate
        {
            try { p.Region = new Region(RoundRect(new RectangleF(0, 0, p.Width, p.Height), 18f)); } catch { }
        };
        try { p.Region = new Region(RoundRect(new RectangleF(0, 0, p.Width, p.Height), 18f)); } catch { }
    }

    // 下拉框不吃滚轮：滚轮只滚页面。以前滚轮停在“改配置”的下拉框上，
    // 列表会跟着一格一格往下选中（等于偷偷改了设置）。
    private sealed class NoWheelCombo : ComboBox
    {
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020A && !DroppedDown)
            {
                Launcher lf = FindForm() as Launcher;
                if (lf != null)
                {
                    int delta = (short)(((long)m.WParam.ToInt64()) >> 16);
                    lf.ScrollCusBy(delta / 120);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }
    }

    // 滚轮接管：自定义画质页靠 CusWheelFilter 处理，别的页用系统默认滚动

    private sealed class CusWheelFilter : IMessageFilter
    {
        private Launcher f;
        public CusWheelFilter(Launcher owner) { f = owner; }
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != 0x020A || f == null) return false;
            if (f.pnlCustom == null || !f.pnlCustom.Visible || f.cusView == null || f.cusView.IsDisposed) return false;
            int delta = (short)(((long)m.WParam.ToInt64()) >> 16);
            if (delta == 0) return false;
            if (f.ScrollCusBy(delta / 120)) { m.Result = IntPtr.Zero; return true; }
            return false;
        }
    }

    private Button MakeBtn(string text, int x, int y, int w, int h, int tone)
    {
        RButton b = new RButton();
        b.Text = text;
        b.Location = new Point(x, y);
        b.Size = new Size(w, h);
        Color top, bottom;
        if (tone == 0)          // 主操作：黑夜版亮紫；日光版白底墨字（不填色，只留描边）
        {
            if (lightMode)
            {
                top = Color.FromArgb(255, 255, 255); bottom = Color.FromArgb(241, 237, 250);
                b.Hot1 = Color.FromArgb(255, 255, 255); b.Hot2 = Color.FromArgb(247, 244, 254);
                b.ForeColor = Color.FromArgb(44, 32, 72);
            }
            else
            {
                top = Color.FromArgb(150, 116, 246); bottom = Color.FromArgb(104, 62, 208);
                b.Hot1 = Color.FromArgb(168, 134, 255); b.Hot2 = Color.FromArgb(120, 78, 226);
                b.ForeColor = Color.White;
            }
        }
        else if (tone == 2)     // 危险：黑夜版暗红；日光版统一中性浅底墨字，不铺色
        {
            if (lightMode)
            {
                top = Color.FromArgb(252, 251, 253); bottom = Color.FromArgb(240, 237, 244);
                b.Hot1 = Color.FromArgb(255, 255, 255); b.Hot2 = Color.FromArgb(247, 245, 251);
                b.ForeColor = Color.FromArgb(44, 32, 72);
            }
            else
            {
                top = Color.FromArgb(168, 64, 102); bottom = Color.FromArgb(118, 34, 66);
                b.Hot1 = Color.FromArgb(190, 80, 118); b.Hot2 = Color.FromArgb(140, 44, 80);
                b.ForeColor = Color.White;
            }
        }
        else                    // 次要：黑夜版深紫；日光版白玻璃 + 墨字
        {
            if (lightMode)
            {
                top = Color.FromArgb(252, 251, 253); bottom = Color.FromArgb(239, 236, 244);
                b.Hot1 = Color.FromArgb(255, 255, 255); b.Hot2 = Color.FromArgb(246, 244, 250);
                b.ForeColor = Color.FromArgb(44, 32, 72);
            }
            else
            {
                top = Color.FromArgb(76, 60, 136); bottom = Color.FromArgb(50, 38, 96);
                b.Hot1 = Color.FromArgb(94, 76, 164); b.Hot2 = Color.FromArgb(64, 50, 118);
                b.ForeColor = Color.White;
            }
        }
        b.Fill1 = top; b.Fill2 = bottom;
        b.Font = UI(10f, FontStyle.Bold);
        return b;
    }

    // 主页三个工具卡的底板：不铺实色，直接把窗体那一层斜向渐变画出来，
    // 否则整块面板会像一条深色带子，三个卡再圆角也还是“黑边”。
    private sealed class HomeToolsPanel : Panel
    {
        public Launcher Host;
        public HomeToolsPanel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.FromArgb(28, 15, 55);
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Host == null) { base.OnPaintBackground(e); return; }
            Graphics g = e.Graphics;
            GraphicsState st = g.Save();
            g.TranslateTransform(-Left, -Top);
            using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(0, 0, Host.W, Host.H),
                Launcher.lightMode ? Color.FromArgb(255, 254, 255) : Color.FromArgb(46, 24, 88),
                Launcher.lightMode ? Color.FromArgb(232, 229, 237) : Color.FromArgb(10, 6, 22), 60f))
                g.FillRectangle(b, Left, Top, Width, Height);
            g.Restore(st);
        }
    }

    // 自绘按钮：整块自己画（圆角 + 渐变 + 白字），圆角外直接铺父容器的底色。
    // 以前用 BackColor=Transparent 让 WinForms 去“模拟透明”，父容器是半透明玻璃面板时
    // 它只会拿面板的 BackColor 平铺，于是每个角都露出一块深色方块 = 用户说的“黑边”。
    // 现在页面面板一律用实色底，按钮先铺满这个实色，再画圆角，角上颜色就完全对得上。
    private sealed class RButton : Button
    {
        public Color Fill1, Fill2, Hot1, Hot2;
        // 主页工具卡用：大按钮下面再给一行小字说明；普通按钮留空就还是原来的单行居中
        public string SubText = "";
        // 主页工具卡：圆角外不铺实色，按自己所在的位置把窗体那层渐变补上
        public HomeToolsPanel BgPanel;
        private readonly Font subFont = UI(8.4f);
        private bool hot;

        public RButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            // 父容器是 Transparent 时 OnParentChanged 不会给底色，RButton 会退回系统黑灰；
            // 圆角外就露出一圈深色方框（画质页三个「应用」按钮的黑边就是这个）。
            BackColor = CardSolid;
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (Parent != null && Parent.BackColor.A == 255) BackColor = Parent.BackColor;
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (BgPanel != null && BgPanel.Host != null)
            {
                // 跟底板用同一把渐变刷、同一套坐标：圆角外的像素和窗体背景完全对上，
                // 不会因为没铺底而露出一圈黑边。
                GraphicsState st = g.Save();
                int ax = BgPanel.Left + Left, ay = BgPanel.Top + Top;
                g.TranslateTransform(-ax, -ay);
                using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(0, 0, BgPanel.Host.W, BgPanel.Host.H),
                    Launcher.lightMode ? Color.FromArgb(255, 254, 255) : Color.FromArgb(46, 24, 88),
                    Launcher.lightMode ? Color.FromArgb(232, 229, 237) : Color.FromArgb(10, 6, 22), 60f))
                    g.FillRectangle(b, ax, ay, Width, Height);
                g.Restore(st);
            }
            else if (BackColor.A == 255) g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            RectangleF rc = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath p = RoundRect(rc, Math.Min(Height >= 60 ? 14f : 10f, Height / 2f - 2f)))
            {
                using (LinearGradientBrush b = new LinearGradientBrush(rc,
                    hot ? Hot1 : Fill1, hot ? Hot2 : Fill2, 90f))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(lightMode ? Color.FromArgb(203, 197, 222) : Color.FromArgb(hot ? 130 : 70, 255, 255, 255), 1f))
                    g.DrawPath(pen, p);
            }
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                if (SubText != "")
                {
                    using (SolidBrush b = new SolidBrush(Enabled ? ForeColor : Color.FromArgb(150, 140, 180)))
                        g.DrawString(Text, Font, b, new RectangleF(8, 8, Width - 16, 30), sf);
                    using (SolidBrush b2 = new SolidBrush(lightMode ? Color.FromArgb(118, 111, 140) : Color.FromArgb(205, 194, 236)))
                        g.DrawString(SubText, subFont, b2, new RectangleF(8, 44, Width - 16, 24), sf);
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(Enabled ? ForeColor : Color.FromArgb(150, 140, 180)))
                        g.DrawString(Text, Font, b, new RectangleF(0, -1, Width, Height), sf);
                }
            }
        }
    }

    private void BuildSettingsPage()
    {
        pnlSettings = new Panel();
        pnlSettings.Location = new Point(CX, CY);
        pnlSettings.Size = new Size(CW, CH);
        MakeGlassPanel(pnlSettings);
        pnlSettings.Visible = false;
        Controls.Add(pnlSettings);

        Label t1 = MakeLabel("缓存与存档位置", 24, CY_FIX(10), 400, 30, true, 13f, Ink);
        pnlSettings.Controls.Add(t1);
        Label t2 = MakeLabel("启动器目录和游戏目录各写一份 victory.toml；保存后下次启动生效。", 24, 46, 700, 20, false, 9f, Dim);
        pnlSettings.Controls.Add(t2);

        // 三行目录：输入框拉到页面右边，按钮统一贴右（以前固定在 740，右边空一大块）
        int boxW = CW - 120 - 282;
        Label g = MakeLabel("游戏目录", 24, 84, 90, 24, false, 10f, Ink);
        tbGame = MakeBox(120, 80, boxW, 28, false, false);
        Button bg2 = MakeBtn("选 exe…", CW - 274, 79, 118, 30, 1); bg2.Name = "AR";
        bg2.Click += delegate { PickGameExeFromSettings(); };
        Button bg1 = MakeBtn("选择…", CW - 142, 79, 118, 30, 1); bg1.Name = "AR";
        bg1.Click += delegate { PickGameDirFromSettings(); };
        pnlSettings.Controls.Add(g);
        pnlSettings.Controls.Add(tbGame);
        pnlSettings.Controls.Add(bg2);
        pnlSettings.Controls.Add(bg1);

        Label c = MakeLabel("缓存目录", 24, 126, 90, 24, false, 10f, Ink);
        tbCache = MakeBox(120, 122, boxW, 28, false, false);
        Button bc1 = MakeBtn("选择…", CW - 142, 121, 118, 30, 1); bc1.Name = "AR";
        bc1.Click += delegate { PickInto(tbCache, "选择着色器缓存目录（换目录等于换空缓存，要重新翻译）"); };
        pnlSettings.Controls.Add(c);
        pnlSettings.Controls.Add(tbCache);
        pnlSettings.Controls.Add(bc1);

        Label d = MakeLabel("存档目录", 24, 168, 90, 24, false, 10f, Ink);
        tbData = MakeBox(120, 164, boxW, 28, false, false);
        Button bd1 = MakeBtn("选择…", CW - 142, 163, 118, 30, 1); bd1.Name = "AR";
        bd1.Click += delegate { PickInto(tbData, "选择存档目录（存档、设置档都放这里）"); };
        pnlSettings.Controls.Add(d);
        pnlSettings.Controls.Add(tbData);
        pnlSettings.Controls.Add(bd1);
        DressInput(pnlSettings, tbGame);
        DressInput(pnlSettings, tbCache);
        DressInput(pnlSettings, tbData);
        // 手输路径也自动落盘：焦点离开输入框时，不再等用户去找保存按钮。
        tbCache.Leave += delegate
        {
            string t = tbCache.Text.Trim();
            if (t != "" && !SamePath(t, cacheDir)) ApplyCachePathFromUi(true);
        };
        tbData.Leave += delegate
        {
            string t = tbData.Text.Trim();
            if (t != "" && !SamePath(t, dataDir)) ApplyDataPathFromUi(true);
        };

        Button save = MakeBtn("目录确定保存", 24, 206, 240, 38, 0);
        save.Click += delegate { SaveConfigFromSettings(); };
        Button reset = MakeBtn("恢复默认位置", 276, 206, 156, 38, 1);
        reset.Click += delegate { tbCache.Text = DefCache(); tbData.Text = DefData(); SaveConfigFromSettings(); };
        Button open = MakeBtn("打开配置所在目录", 444, 206, 182, 38, 1);
        open.Click += delegate
        {
            if (gameDir != "" && Directory.Exists(gameDir)) Process.Start("explorer.exe", gameDir);
        };
        pnlSettings.Controls.Add(save);
        pnlSettings.Controls.Add(reset);
        pnlSettings.Controls.Add(open);

        Button bindsBtn = MakeBtn("键位设置…", 710, 206, 132, 38, 0);
        bindsBtn.Click += delegate { OpenBindsWindow(); };
        pnlSettings.Controls.Add(bindsBtn);

        // 打赏作者：放在键位设置旁边，二维码图放启动器旁边（打赏码.png）
        Button tipBtn = MakeBtn("打赏", 638, 206, 64, 38, 1);
        tipBtn.Click += delegate { OpenTipWindow(); };
        pnlSettings.Controls.Add(tipBtn);

        lblToml = MakeLabel("", 24, 250, CW - 48, 20, false, 8.8f, Dim);
        pnlSettings.Controls.Add(lblToml);

        lblWarnS = MakeLabel("", 24, 268, CW - 48, 44, false, 8.8f, lightMode ? Color.FromArgb(102, 96, 118) : Color.FromArgb(228, 178, 120));
        pnlSettings.Controls.Add(lblWarnS);

        pnlSettings.Controls.Add(MakeLabel("提示：三个框都能直接拖 game_scarlett_master.exe 或文件夹进来；点「选择…」开的是启动器自己的选择窗。",
            24, 316, CW - 48, 18, false, 8.6f, Dim));

        // ---- 启动动画（主题视频）：开/关 + 预览 ----
        pnlSettings.Controls.Add(MakeLabel("启动动画", 24, 354, 90, 24, false, 10f, Ink));
        btnSplash = MakeBtn(SplashOn() ? "开" : "关", 120, 350, 96, 30, 0);
        btnSplash.Click += delegate
        {
            bool now = !SplashOn();
            SetSplash(now);
            btnSplash.Text = now ? "开" : "关";
            status = now ? "启动动画：开（打开启动器先播主题动画）" : "启动动画：关（直接进启动器）";
            Log("启动动画：" + (now ? "开" : "关"));
            Invalidate();
        };
        Button preview = MakeBtn("预览动画", 228, 350, 108, 30, 1);
        preview.Click += delegate
        {
            string v = SplashVideo();
            if (v == "") { status = "没找到视频：把 主题动画.mp4 放在启动器旁边"; Invalidate(); return; }
            try { using (SplashForm f = new SplashForm(v)) f.ShowDialog(this); }
            catch (Exception ex) { status = "预览失败：" + ex.Message; Invalidate(); }
        };
        pnlSettings.Controls.Add(btnSplash);
        pnlSettings.Controls.Add(preview);
        pnlSettings.Controls.Add(MakeLabel("关掉秒进启动器；开着重播、右下角【跳过】。视频名：主题动画.mp4（放启动器旁边）",
            348, 342, CW - 372, 40, false, 8.6f, Dim));

        // ---- 启动日志 ----
        pnlSettings.Controls.Add(MakeLabel("启动日志（每次打开一个，最多保留 5 个，超过就删最早的那个）", 24, 400, 620, 22, false, 9.5f, Ink));

        lbLogs = new ListBox();
        lbLogs.Location = new Point(24, 426);
        lbLogs.Size = new Size(CW - 24 - 320, CH - 426 - 12);
        lbLogs.BackColor = lightMode ? Color.FromArgb(246, 243, 252) : Color.FromArgb(40, 27, 74);
        lbLogs.ForeColor = Ink;
        lbLogs.BorderStyle = BorderStyle.FixedSingle;
        lbLogs.Font = UI(9.5f);
        lbLogs.SelectedIndexChanged += delegate { };
        RoundControl(lbLogs, 8f);
        pnlSettings.Controls.Add(lbLogs);
        DressList(pnlSettings, lbLogs);

        Button ol1 = MakeBtn("打开日志目录", CW - 300, 426, 138, 32, 1);
        ol1.Click += delegate
        {
            Directory.CreateDirectory(logsDir);
            Process.Start("explorer.exe", logsDir);
        };
        Button ol2 = MakeBtn("打开选中的日志", CW - 300, 464, 138, 32, 1);
        ol2.Click += delegate { OpenSelectedLog(); };
        pnlSettings.Controls.Add(ol1);
        pnlSettings.Controls.Add(ol2);

        lblLogCount = MakeLabel("", CW - 152, 432, 140, 64, false, 8.8f, Dim);
        pnlSettings.Controls.Add(lblLogCount);

        // 三个路径框都支持把 exe / 目录直接拖进来（以前只有拖地址才管用，按钮点了没反应）
        // 4.3.21：拖放注册会抛“DragDrop 注册失败”，先全部停掉；目录仍可点按钮选。
        // HookDrop(tbGame);
        // HookDrop(tbCache);
        // HookDrop(tbData);
        setCW = CW;
        setCH = CH;
        setDesignCW = CW;
        setDesignCH = CH;
        // 记录建页时的几何 → 以后窗口怎么拉都按这套锚点重算
        setSlots.Clear();
        foreach (Control ctl in pnlSettings.Controls)
        {
            SetSlot s = new SetSlot();
            s.C = ctl; s.Left = ctl.Left; s.Top = ctl.Top; s.Width = ctl.Width; s.Height = ctl.Height;
            // 设计稿右边缘留了 24px 内边距，所以“贴右”按 48px 判定；
            // 右下角那组（打开日志/日志数量）跟着右边一起走，否则窄窗口会压到日志框上
            s.RightAnchor = ctl.Name == "AR" || (ctl.Left + ctl.Width) >= setCW - 48
                || (ctl.Top >= 400 && (ctl.Left + ctl.Width) >= setCW * 0.75);
            s.StretchW = ctl.Width >= setCW / 2;
            s.BottomAnchor = (ctl.Top + ctl.Height) >= setCH - 20;
            s.StretchH = s.BottomAnchor && ctl.Height >= 100;
            setSlots.Add(s);
        }
    }

    // 便于阅读的空调用（占位，不参与逻辑）
    private static int CY_FIX(int y) { return y; }

    // 设置页自适应：按建页时记下的原始几何 + 锚点重算，可重复调用（不是累加差值，
    // 所以窗口被连续拖动也不会漂）。贴右的按钮跟着右边走，跨半页的输入框/说明拉伸，
    // 贴底的日志框跟着高度长。
    private class SetSlot
    {
        public Control C;
        public int Left, Top, Width, Height;
        public bool RightAnchor, StretchW, BottomAnchor, StretchH;
    }
    private List<SetSlot> setSlots = new List<SetSlot>();
    private int setDesignCW = 1228;  // 建页时的内容宽（锚点基准，不随后续 resize 变）
    private int setDesignCH = 738;

    private void LayoutSettingsTo(int cw, int ch)
    {
        if (pnlSettings == null) return;
        // 差值必须对着“建页时”的尺寸算：拿上一次的尺寸累加会在切页重排时把控件弹回原位
        int dcw = cw - setDesignCW, dch = ch - setDesignCH;
        foreach (SetSlot s in setSlots)
        {
            int l = s.Left, w = s.Width, t = s.Top, h = s.Height;
            if (s.StretchW) w = Math.Max(140, w + dcw);
            else if (s.RightAnchor) l += dcw;
            if (s.BottomAnchor) { if (s.StretchH) h = Math.Max(80, h + dch); else t += dch; }
            if (l < 0) l = 0;
            if (l + w > cw) w = Math.Max(60, cw - l);
            s.C.Location = new Point(l, t);
            s.C.Size = new Size(w, h);
        }
    }

    private void RelayoutSettings()
    {
        if (pnlSettings == null || setSlots.Count == 0) return;
        LayoutSettingsTo(CW, CH);
    }

    private void OpenSelectedLog()
    {
        int i = lbLogs.SelectedIndex;
        if (i < 0 || i >= logPaths.Count) return;
        try { Process.Start("notepad.exe", logPaths[i]); }
        catch { }
    }

    private void PickInto(TextBox box, string tip)
    {
        string p = PickFolderSmart(tip, box.Text.Trim());
        if (p == "") return;
        box.Text = p;
        // 选完直接落盘：以前只改输入框、要再点一次保存，切页/重启就弹回旧值。
        if (box == tbCache)
        {
            if (ApplyCachePathFromUi(true)) status = "缓存目录已保存：" + cacheDir;
        }
        else if (box == tbData)
        {
            if (ApplyDataPathFromUi(true)) status = "存档目录已保存：" + dataDir;
        }
        else status = "已选择：" + p;
        Invalidate();
    }

    // 缓存输入框里的路径立刻写进 toml/paths，不再只改界面。
    private bool ApplyCachePathFromUi(bool quiet)
    {
        string raw = (tbCache == null ? "" : tbCache.Text.Trim().Trim('"'));
        if (raw == "") return false;
        string full;
        try
        {
            full = Path.GetFullPath(raw);
            Directory.CreateDirectory(full);
        }
        catch (Exception ex)
        {
            status = "缓存目录不可用：" + raw;
            Log("缓存目录不可用 " + raw + "：" + ex.Message);
            if (!quiet) MessageBox.Show(this, "这个缓存目录建不出来：\r\n" + raw + "\r\n\r\n" + ex.Message,
                "缓存目录不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        cacheDir = full;
        if (tbCache != null) tbCache.Text = full;
        try { WriteTomlPaths(); SavePathsCopy(); }
        catch (Exception ex) { Log("保存缓存路径失败：" + ex.Message); }
        RefreshSettingsUi();
        Log("缓存目录已应用：" + full);
        if (!quiet) status = "缓存目录已保存：" + full;
        Invalidate();
        return true;
    }

    private bool ApplyDataPathFromUi(bool quiet)
    {
        string raw = (tbData == null ? "" : tbData.Text.Trim().Trim('"'));
        if (raw == "") return false;
        string full;
        try
        {
            full = Path.GetFullPath(raw);
            Directory.CreateDirectory(full);
        }
        catch (Exception ex)
        {
            status = "存档目录不可用：" + raw;
            Log("存档目录不可用 " + raw + "：" + ex.Message);
            if (!quiet) MessageBox.Show(this, "这个存档目录建不出来：\r\n" + raw + "\r\n\r\n" + ex.Message,
                "存档目录不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        dataDir = full;
        if (tbData != null) tbData.Text = full;
        try { WriteTomlPaths(); SavePathsCopy(); }
        catch (Exception ex) { Log("保存存档路径失败：" + ex.Message); }
        RefreshSettingsUi();
        Log("存档目录已应用：" + full);
        if (!quiet) status = "存档目录已保存：" + full;
        Invalidate();
        return true;
    }

    private void PickGameDirFromSettings()
    {
        // 一步到位：直接开自绘的选择窗（能看见 game_*.exe，双击它就等于选目录）。
        // 不在前面再弹一次系统文件框——多一步最容易让人以为“点了没反应”。
        string p = PickFolderSmart("选游戏目录（双击 game_*.exe 也行）", gameDir);
        if (p == "") return;
        // 用户可能双击到了 exe 所在的目录，也可能点进了子目录；ApplyGameDir 会再往里找一层
        ApplyGameDir(p, "选了目录");
    }

    private void PickGameExeFromSettings()
    {
        string f = PickExeSmart();
        if (f != "") ApplyGameExe(f);
    }

    // 选/拖到 game_scarlett_master.exe 后：目录 = exe 所在目录，顺手把缓存/存档补成默认
    private void ApplyGameExe(string file)
    {
        if (file == "" || !File.Exists(file)) return;
        // 只认真正的游戏本体，别把 victory.exe / 启动器 exe 当成游戏
        if (!Path.GetFileName(file).Equals("game_scarlett_master.exe", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this,
                "这个不是游戏本体：" + Path.GetFileName(file) + "\r\n" +
                "请选 game_scarlett_master.exe。",
                "选错了 exe");
            return;
        }
        string dir = Path.GetDirectoryName(file);
        ApplyGameDir(dir, "识别到 " + Path.GetFileName(file));
    }

    private void ApplyGameDir(string dir, string why)
    {
        if (dir == "" || !Directory.Exists(dir)) return;
        // 用户选到的可能是游戏目录的上一层（F:\gta6、E:\666 之类），
        // 往下多找几层，别再“选了个文件夹但没认到 exe”。
        string found = FindGameDirUnder(dir, 3);
        if (found == "")
        {
            MessageBox.Show(this,
                "这个文件夹里（以及下面 3 层）都没有 game_scarlett_master.exe。\r\n\r\n" +
                "选到的是数据包 / 备份，不是能启动的 PC 游戏目录。\r\n" +
                "点「选 exe…」直接选游戏本体 game_scarlett_master.exe。",
                "不是游戏目录");
            status = "这个目录里没有 game_scarlett_master.exe：" + dir;
            Invalidate();
            Log("选目录失败：没有 game_scarlett_master.exe → " + dir);
            return;
        }
        dir = found;
        gameDir = dir;
        try { File.WriteAllText(Path.Combine(exeDir, "gamepath.txt"), gameDir, new UTF8Encoding(false)); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "游戏目录已识别，但 gamepath.txt 写不进去：\r\n" + ex.Message, "保存失败");
            Log("gamepath.txt 写入失败：" + ex.Message);
        }
        // 4.3.23：目录一改就同步 victory.toml 和 paths.txt。
        // 以前只写 gamepath.txt，下次启动 LoadPathsCopy() 拿旧的 paths.txt（按最新修改时间挑）
        // 把目录顶回去 —— 这就是「首页和设置页都选过、重启又变回去」的根因。
        try
        {
            WriteTomlPaths();
            SavePathsCopy();
        }
        catch (Exception ex) { Log("目录写入 toml/paths 失败：" + ex.Message); }
        LoadConfig();
        if (tbGame != null) tbGame.Text = gameDir;
        if (tbCache != null && (tbCache.Text.Trim() == "" || !Directory.Exists(tbCache.Text.Trim()))) tbCache.Text = cacheDir;
        if (tbData != null && (tbData.Text.Trim() == "" || !Directory.Exists(tbData.Text.Trim()))) tbData.Text = dataDir;
        RefreshSettingsUi();
        RefreshSavesUi();
        status = "游戏目录：" + gameDir + "（" + why + "）";
        Log("游戏目录已改为：" + gameDir + "（" + why + "）");
        Invalidate();
    }

    // 从用户选的目录开始，向下找 game_scarlett_master.exe（最多 depth 层）。
    // 这样选 F:\gta6、E:\666 这种“上一级”也能认到真正的游戏目录。
    private static string FindGameDirUnder(string dir, int depth)
    {
        if (IsGameDir(dir)) return dir;
        if (depth <= 0) return "";
        string[] subs;
        try { subs = Directory.GetDirectories(dir); } catch { return ""; }
        foreach (string sub in subs)
        {
            string name = Path.GetFileName(sub).ToLower();
            bool skip = false;
            foreach (string s in SkipDirs) if (name == s) { skip = true; break; }
            if (skip) continue;
            string r = FindGameDirUnder(sub, depth - 1);
            if (r != "") return r;
        }
        return "";
    }

    private void RefreshSettingsUi()
    {
        if (pnlSettings == null) return;
        tbGame.Text = gameDir;
        tbCache.Text = cacheDir;
        if (tbTexRoom != null) tbTexRoom.Text = texRoom;
        if (tbStage != null) tbStage.Text = stageMs;
        tbData.Text = dataDir;
        string t = TomlPath();
        lblToml.Text = t == "" ? "配置文件：先选游戏目录" : ("配置文件：" + t + (File.Exists(t) ? "（已存在）" : "（还没有，保存时创建）"));
        lblWarnS.Text = "说明：换目录后新目录里没有着色器，第一次进游戏要重新翻译（十来分钟）。\r\n" +
            "旧存档不会跟过去，先手动复制。只改这里不动 victory.exe，也不删任何东西。";
    }

    private void SaveConfigFromSettings()
    {
        string g = tbGame.Text.Trim();
        string c = tbCache.Text.Trim();
        string d = tbData.Text.Trim();
        if (g == "" || !File.Exists(Path.Combine(g, "game_scarlett_master.exe")))
        {
            MessageBox.Show(this, "游戏目录里没有 game_scarlett_master.exe，选错了吧。", "目录不对", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (c == "" || d == "")
        {
            MessageBox.Show(this, "缓存目录和存档目录都要填。", "还差一项", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            Directory.CreateDirectory(c);
            Directory.CreateDirectory(d);
            gameDir = g;
            File.WriteAllText(Path.Combine(exeDir, "gamepath.txt"), gameDir, new UTF8Encoding(false));
            // 注意：引擎启动时的工作目录是启动器目录，读的是这里的 victory.toml。
            // 以前这里错写成“游戏目录\victory.toml”，于是缓存/存档改完下次启动又变回默认。
            cacheDir = c;
            dataDir = d;
            WriteTomlPaths();
            SavePathsCopy();
            RefreshSettingsUi();
            RefreshSavesUi();
            string t = TomlPath();
            // 保存完让引擎自己报一遍，免得“改了路径其实没生效”这种只能靠下次进游戏才发现。
            string actual = ProbeEngineCacheDir();
            if (actual != "" && !SamePath(actual, EffectiveCacheDir()))
            {
                status = "配置已保存，但引擎报告的缓存目录是 " + actual;
                Log("警告：保存后引擎仍报缓存目录 " + actual + "，期望 " + EffectiveCacheDir());
                MessageBox.Show(this, "配置已写入，但引擎读到的缓存目录对不上：\r\n\r\n" +
                    "· 期望：" + EffectiveCacheDir() + "\r\n· 实际：" + actual +
                    "\r\n\r\n把这两行发我，我按这个改。", "缓存目录没对上", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            status = "配置已保存：" + t + (actual == "" ? "" : "（引擎确认缓存 " + actual + "）");
            Log("已写入 paths：" + gameDir + " | 缓存 " + c + " | 存档 " + d + (actual == "" ? "" : " | 引擎报告 " + actual));
            MessageBox.Show(this, "已写入：\r\n" + t + "\r\n\r\n下次点启动游戏就按这个走。" +
                (actual == "" ? "" : "\r\n引擎确认缓存目录：" + actual), "保存好了", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存失败：" + ex.Message, "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // 把三个路径写进 victory.toml（主配置 + 游戏目录副本）。
    // 只动 [paths] 里那三行，别的段落/别的键原样保留，免得把用户自己的调整冲掉。
    private void WriteTomlPaths()
    {
        string primary = TomlPath();
        WriteTomlFile(primary);
        foreach (string t in TomlTargets())
        {
            if (SamePath(t, primary)) continue;
            try { WriteTomlFile(t); }
            catch (Exception ex) { Log("写配置副本失败 " + t + "：" + ex.Message); }
        }
    }

    private void WriteTomlFile(string t)
    {
        string before = File.Exists(t) ? File.ReadAllText(t, Encoding.UTF8) : "";
        List<string> lines = new List<string>();
        string[] has = new string[] { "game_dir", "cache_dir", "data_dir" };
        int pathsAt = -1;
        if (before != "") lines.AddRange(File.ReadAllLines(t, Encoding.UTF8));
        for (int i = 0; i < lines.Count; i++)
        {
            string s = lines[i].Trim();
            if (s == "[paths]") { pathsAt = i; continue; }
            int eq = s.IndexOf('=');
            if (eq <= 0) continue;
            string k = s.Substring(0, eq).Trim();
            if (Array.IndexOf(has, k) >= 0) { lines.RemoveAt(i); i--; if (pathsAt > i) pathsAt--; }
        }
        List<string> put = new List<string>();
        put.Add("game_dir = '" + gameDir.Replace("'", "''") + "'");
        put.Add("cache_dir = '" + cacheDir.Replace("'", "''") + "'");
        put.Add("data_dir = '" + dataDir.Replace("'", "''") + "'");
        if (pathsAt < 0)
        {
            lines.Insert(0, "[paths]");
            lines.InsertRange(1, put);
        }
        else
        {
            lines.InsertRange(pathsAt + 1, put);
        }
        string after = string.Join("\r\n", lines.ToArray()) + "\r\n";
        if (after == before) return;   // 没变化就别写、也别备份，免得每次启动多一个 .bak
        try { if (File.Exists(t)) File.Copy(t, t + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true); } catch { }
        File.WriteAllText(t, after, new UTF8Encoding(false));
    }

    // 启动器自己留一份路径，启动时以它为准再补回 victory.toml。
    // 同样写两份：启动器旁边 + 游戏目录，换着地方起也不会读回默认。
    private string PathsIniPath() { return Path.Combine(exeDir, "paths.txt"); }

    private string[] PathsTargets()
    {
        List<string> t = new List<string>();
        string primary = PathsIniPath();
        if (primary != "") t.Add(primary);
        if (gameDir != "" && Directory.Exists(gameDir))
        {
            string copy = Path.Combine(gameDir, "paths.txt");
            bool same = false;
            foreach (string x in t) if (SamePath(x, copy)) { same = true; break; }
            if (!same) t.Add(copy);
        }
        return t.ToArray();
    }

    private string PathsSource()
    {
        string best = "";
        DateTime bestTime = DateTime.MinValue;
        foreach (string f in PathsTargets())
        {
            try
            {
                if (!File.Exists(f)) continue;
                DateTime w = File.GetLastWriteTimeUtc(f);
                if (best == "" || w > bestTime) { best = f; bestTime = w; }
            }
            catch { }
        }
        return best;
    }

    private void SavePathsCopy()
    {
        string body = "game_dir=" + gameDir + "\r\ncache_dir=" + cacheDir + "\r\ndata_dir=" + dataDir + "\r\n";
        foreach (string f in PathsTargets())
        {
            try { File.WriteAllText(f, body, new UTF8Encoding(false)); }
            catch (Exception ex) { Log("写路径副本失败 " + f + "：" + ex.Message); }
        }
    }

    private void LoadPathsCopy()
    {
        string f = PathsSource();
        if (f == "" || !File.Exists(f)) return;
        Dictionary<string, string> d = ReadPairs(f);
        if (d.ContainsKey("game_dir") && d["game_dir"].Trim() != "") gameDir = d["game_dir"].Trim();
        if (d.ContainsKey("cache_dir") && d["cache_dir"].Trim() != "") cacheDir = d["cache_dir"].Trim();
        if (d.ContainsKey("data_dir") && d["data_dir"].Trim() != "") dataDir = d["data_dir"].Trim();
    }

    // ================= 按键绑定（bindings.ini）=================
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    // 和游戏里那张三列键位表同一套名字、同一份文件，改完游戏立刻按新键。
    private static readonly string[] BindNames =
    {
        "MoveUp", "MoveDown", "MoveLeft", "MoveRight", "RT", "LT", "A", "B", "X", "Y",
        "LB", "RB", "LS", "RS", "Menu", "View", "DpadUp", "DpadDown", "DpadLeft", "DpadRight",
        "LookUp", "LookDown", "LookLeft", "LookRight", "Sensitivity"
    };
    private static readonly string[] BindLabels =
    {
        "前进", "后退", "左移", "右移", "射击RT", "瞄准LT", "确认A", "返回B", "键X", "上下车Y",
        "LB", "RB", "LS", "RS", "菜单", "视图", "十字上", "十字下", "十字左", "十字右",
        "视角上", "视角下", "视角左", "视角右", "灵敏度"
    };
    // 列（0 步行/空中，1 驾驶，2 面板/调参）和行
    private static readonly int[] BindCol = { 0, 0, 0, 0, 1, 1, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 1, 1, 2, 2, 2, 2, 2, 2, 2 };
    private static readonly int[] BindRow = { 0, 1, 2, 3, 0, 1, 4, 5, 6, 7, 2, 3, 4, 5, 0, 1, 6, 7, 2, 3, 5, 6, 7, 8, 4 };
    private static readonly string[] BindCols = { "步行 / 空中", "驾驶", "面板 / 调参" };

    private string BindsFile()
    {
        // 4.4：foxhound 只认 controls.txt（VICTORY_CONTROLS_FILE），格式也完全不同。
        // 不在这里分流，启动器就会把 ini 写到没人读的地方，看起来就是“键位改不了”。
        if (EngineBinds.Kind() == EngineBinds.Foxhound) return EngineBinds.BindsPath();
        // 引擎认 VICTORY_MNK_BINDINGS；启动器“按键绑定”页必须改同一个文件，
        // 否则玩家在启动器里改完，游戏读的却是另一个路径，看起来就是“改好又被重置”。
        try
        {
            Dictionary<string, string> cur = ReadPairs(SettingsPath());
            string p = cur.ContainsKey("VICTORY_MNK_BINDINGS") ? cur["VICTORY_MNK_BINDINGS"].Trim().Trim('"') : "";
            if (p != "")
            {
                if (!Path.IsPathRooted(p))
                {
                    string home = Environment.GetEnvironmentVariable("VICTORY_HOME");
                    string root = (home != null && home.Trim() != "") ? home.Trim()
                        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
                    p = Path.Combine(root, p);
                }
                return p;
            }
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "bindings.ini");
    }

    private static string DefaultBinds()
    {
        // 4.4：foxhound 是另一种格式，而且 lt/rt 不能带鼠标键（右键会双触发）。
        if (EngineBinds.Kind() == EngineBinds.Foxhound) return EngineBinds.DefaultControlsText();
        // 4.3.31：默认表回到「W/S/A/D 移动 + IJKL 视角 + U/O/P/0xDB 十字」这套，
        // 手机上 DpadUp(U)。之前那版把 MoveUp 写成 O、和 DpadUp 撞在一起，按 O 会边走边掏手机。
        return
            "# 改完保存即可；一个动作可以写多个键，用逗号隔开。Mouse1 = 左键，Mouse2 = 右键。\r\n" +
            "Sensitivity = 0.135\r\n" +
            "MoveUp = W\r\nMoveDown = S\r\nMoveLeft = A\r\nMoveRight = D\r\n" +
            "LookUp = I\r\nLookDown = K\r\nLookLeft = J\r\nLookRight = L\r\n" +
            "RT = Mouse1\r\nLT = Mouse2\r\n" +
            "A = Shift, Enter\r\nB = Backspace\r\nX = Space\r\nY = F\r\n" +
            "LB = Tab\r\nRB = R, Q\r\nLS = Ctrl\r\nRS = Mouse3\r\n" +
            "Menu = Esc\r\nView = V\r\n" +
            "DpadUp = U\r\nDpadDown = O\r\nDpadLeft = P\r\nDpadRight = 0xDB\r\n";
    }

    // 旧版默认把 IJKL 同时写进 Dpad 和 Look，还让 B 和 RB 共用 R。
    // 引擎是每 8ms 轮询所有绑定，同一个键会同时按下两个手柄键：
    // J 一边转镜头一边开武器轮、R 一边返回一边换弹，看起来就是“键盘重复”。
    // 这里只修这两类历史冲突，别的一律不动。
    private static bool RepairDuplicateBinds(string file)
    {
        try
        {
            string[] lines = File.ReadAllLines(file, Encoding.UTF8);
            Dictionary<string, string> vals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string ln in lines)
            {
                string t = ln.Split('#')[0];
                int eq = t.IndexOf('=');
                if (eq <= 0) continue;
                string nm = t.Substring(0, eq).Trim();
                string vl = t.Substring(eq + 1).Trim();
                if (nm != "" && !vals.ContainsKey(nm)) vals[nm] = vl;
            }

            HashSet<string> look = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] lookNames = { "LookUp", "LookDown", "LookLeft", "LookRight" };
            foreach (string nm in lookNames)
            {
                string v;
                if (!vals.TryGetValue(nm, out v)) continue;
                foreach (string k in BindTokens(v)) look.Add(k);
            }

            bool changed = false;
            string[] dpadNames = { "DpadUp", "DpadDown", "DpadLeft", "DpadRight" };
            string[] dpadFallback = { "O", "P", "U", "N" };
            for (int i = 0; i < dpadNames.Length; i++)
            {
                string v;
                if (!vals.TryGetValue(dpadNames[i], out v)) continue;
                string[] toks = BindTokens(v);
                List<string> kept = new List<string>();
                foreach (string k in toks) if (!look.Contains(k)) kept.Add(k);
                if (kept.Count == toks.Length) continue;
                if (kept.Count == 0) kept.Add(dpadFallback[i]);
                vals[dpadNames[i]] = string.Join(", ", kept.ToArray());
                changed = true;
            }

            string rbVal;
            string bVal;
            if (vals.TryGetValue("RB", out rbVal) && vals.TryGetValue("B", out bVal))
            {
                List<string> rb = new List<string>(BindTokens(rbVal));
                string[] bt = BindTokens(bVal);
                List<string> kept = new List<string>();
                foreach (string k in bt) if (!rb.Contains(k)) kept.Add(k);
                if (kept.Count != bt.Length)
                {
                    if (kept.Count == 0) kept.Add("Backspace");
                    vals["B"] = string.Join(", ", kept.ToArray());
                    changed = true;
                }
            }

            if (!changed) return false;
            List<string> outLines = new List<string>();
            foreach (string ln in lines)
            {
                string t = ln.Split('#')[0];
                int eq = t.IndexOf('=');
                if (eq <= 0) { outLines.Add(ln); continue; }
                string nm = t.Substring(0, eq).Trim();
                if (vals.ContainsKey(nm))
                    outLines.Add(nm + " = " + vals[nm]);
                else
                    outLines.Add(ln);
            }
            try { File.Copy(file, file + ".bak-dedup", true); } catch { }
            File.WriteAllText(file, string.Join("\r\n", outLines.ToArray()).TrimEnd() + "\r\n", new UTF8Encoding(false));
            return true;
        }
        catch { return false; }
    }

    private static string[] BindTokens(string v)
    {
        string[] raw = v.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
        List<string> toks = new List<string>();
        foreach (string s in raw)
        {
            string t = s.Trim();
            if (t != "") toks.Add(t);
        }
        return toks.ToArray();
    }

    private static string KeyFileName(int vk)
    {
        if (vk >= 'A' && vk <= 'Z') return ((char)vk).ToString();
        if (vk >= '0' && vk <= '9') return ((char)vk).ToString();
        switch (vk)
        {
            case 1: return "Mouse1";
            case 2: return "Mouse2";
            case 4: return "Mouse3";
            case 5: return "Mouse4";
            case 6: return "Mouse5";
            case 8: return "Backspace";
            case 9: return "Tab";
            case 13: return "Enter";
            case 16: return "Shift";
            case 17: return "Ctrl";
            case 18: return "Alt";
            case 27: return "Esc";
            case 32: return "Space";
            case 37: return "Left";
            case 38: return "Up";
            case 39: return "Right";
            case 40: return "Down";
            default: return "0x" + vk.ToString("X2");
        }
    }

    private static string ReadBind(string file, string name)
    {
        // foxhound 的 controls.txt 不是 Name = Key，走专门的读法。
        if (EngineBinds.Kind() == EngineBinds.Foxhound) return EngineBinds.ReadFoxBind(file, name);
        try
        {
            foreach (string l in File.ReadAllLines(file))
            {
                string line = l.Split('#')[0];
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(line.Substring(0, eq).Trim(), name, StringComparison.OrdinalIgnoreCase))
                    return line.Substring(eq + 1).Trim();
            }
        }
        catch { }
        return "";
    }

    private static bool WriteBind(string file, string name, string value)
    {
        // foxhound 的 controls.txt 是 <功能> <VK> <VK>，而且不接受鼠标键（会双触发）。
        if (EngineBinds.Kind() == EngineBinds.Foxhound) return EngineBinds.WriteFoxBind(file, name, value);
        try
        {
            List<string> lines = File.Exists(file) ? new List<string>(File.ReadAllLines(file)) : new List<string>();
            bool done = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i];
                if (line.TrimStart().StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(line.Substring(0, eq).Trim(), name, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = name + " = " + value;
                    done = true;
                }
            }
            if (!done) lines.Add(name + " = " + value);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllLines(file, lines.ToArray(), new UTF8Encoding(false));
            return true;
        }
        catch { return false; }
    }

    private void OpenBindsWindow()
    {
        string file = BindsFile();
        if (!File.Exists(file))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, DefaultBinds(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "建不了 bindings.ini：" + ex.Message, "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }

        Form f = new Form();
        f.Text = EngineBinds.Kind() == EngineBinds.Foxhound
            ? "按键绑定 · controls.txt（foxhound）"
            : "按键绑定 · bindings.ini";
        f.StartPosition = FormStartPosition.CenterParent;
        f.FormBorderStyle = FormBorderStyle.FixedSingle;
        f.MaximizeBox = false;
        f.MinimizeBox = false;
        f.BackColor = lightMode ? Color.FromArgb(247, 244, 253) : Color.FromArgb(24, 17, 44);
        f.ForeColor = Ink;
        f.Font = UI(9);
        f.ClientSize = new Size(802, 560);

        for (int c = 0; c < 3; c++)
            f.Controls.Add(MakeLabel(BindCols[c], 14 + c * 258, 12, 244, 24, true, 10f, Ink));

        Label[] valueLabels = new Label[BindNames.Length];
        for (int i = 0; i < BindNames.Length; i++)
        {
            int x = 14 + BindCol[i] * 258;
            int y = 44 + BindRow[i] * 38;
            string nm = BindNames[i];
            f.Controls.Add(MakeLabel(BindLabels[i], x, y + 3, 66, 22, false, 9f, Ink));
            Label val = MakeLabel(ReadBind(file, nm), x + 70, y + 3, 114, 22, false, 9f, Color.FromArgb(150, 220, 255));
            val.AutoEllipsis = true;
            valueLabels[i] = val;
            f.Controls.Add(val);
            Button chg = MakeBtn("改", x + 186, y, 56, 26, 1);
            Button chgRef = chg;
            Label valRef = val;
            chg.Click += delegate
            {
                chgRef.Text = "按键…";
                chgRef.Enabled = false;
                bool[] was = new bool[256];
                for (int vk = 1; vk < 256; vk++) was[vk] = GetAsyncKeyState(vk) < 0;
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = 50;
                // 整窗盖一层“按键中”的板子：既能收键盘，也能直接按鼠标左/右/中/侧键，
                // 而且点下去不会误触下面的按钮（以前用左键点“改”再想绑左键就绑不上）。
                Label mask = new Label();
                mask.Text = "按新键（键盘任意键，或鼠标 左/右/中/侧键）\r\nEsc 取消";
                mask.TextAlign = ContentAlignment.MiddleCenter;
                mask.BackColor = lightMode ? Color.FromArgb(247, 244, 253) : Color.FromArgb(28, 20, 48);
                mask.ForeColor = lightMode ? Color.FromArgb(70, 44, 150) : Color.FromArgb(150, 220, 255);
                mask.Font = UI(11f, FontStyle.Bold);
                mask.Bounds = new Rectangle(0, 0, f.ClientSize.Width, f.ClientSize.Height);
                f.Controls.Add(mask);
                mask.BringToFront();
                Action<string> done = null;
                done = delegate(string key)
                {
                    t.Stop();
                    t.Dispose();
                    f.Controls.Remove(mask);
                    mask.Dispose();
                    chgRef.Text = "改";
                    chgRef.Enabled = true;
                    if (key == null) return;
                    if (WriteBind(file, nm, key))
                    {
                        valRef.Text = key;
                        valRef.ForeColor = Color.FromArgb(150, 220, 255);
                        status = "按键已改：" + nm + " = " + key;
                        Log(status);
                    }
                    else
                    {
                        bool foxNow = EngineBinds.Kind() == EngineBinds.Foxhound;
                        valRef.Text = foxNow ? "不能用鼠标键" : "保存失败";
                        valRef.ForeColor = Color.FromArgb(255, 140, 140);
                        status = foxNow
                            ? "foxhound 不吞鼠标事件，鼠标键会让右键双触发；请改用键盘键"
                            : "保存失败";
                        Log(status);
                    }
                };
                mask.MouseDown += delegate(object s, MouseEventArgs me)
                {
                    string k = null;
                    if (me.Button == MouseButtons.Left) k = "Mouse1";
                    else if (me.Button == MouseButtons.Right) k = "Mouse2";
                    else if (me.Button == MouseButtons.Middle) k = "Mouse3";
                    else if (me.Button == MouseButtons.XButton1) k = "Mouse4";
                    else if (me.Button == MouseButtons.XButton2) k = "Mouse5";
                    if (k != null) done(k);
                };
                t.Tick += delegate
                {
                    int hit = 0;
                    int esc = GetAsyncKeyState(0x1B) < 0 && !was[0x1B] ? 0x1B : 0;
                    if (esc != 0) { done(null); return; }
                    for (int vk = 1; vk < 256; vk++)
                    {
                        if (vk == 0x1B || vk == 0x70) continue;
                        // 鼠标键交给上面的 MouseDown：GetAsyncKeyState 在整个按住期间都为真，
                        // 用“刚按下”判断会把一直按着的左键错当成新按键。
                        if (vk >= 1 && vk <= 6) continue;
                        if (GetAsyncKeyState(vk) < 0 && !was[vk]) { hit = vk; break; }
                    }
                    if (hit == 0) return;
                    done(KeyFileName(hit));
                };
                t.Start();
            };
            f.Controls.Add(chg);
        }

        f.Controls.Add(MakeLabel("提示里的 (Y) 就按 Y 键，回车=A，X=X 键，退格=B；走路 W/S/A/D，视角 I/K/J/L，十字键 U/O/P/Z。", 14, 382, 774, 18, false, 8.5f, Color.FromArgb(186, 176, 214)));
        f.Controls.Add(MakeLabel("F9 切鼠标捕获，[ ] 调视角灵敏度（默认 0.0015，太飘调小、太钝调大）。", 14, 402, 774, 18, false, 8.5f, Color.FromArgb(186, 176, 214)));
        f.Controls.Add(MakeLabel(EngineBinds.Kind() == EngineBinds.Foxhound
            ? "点【改】后按键盘上的新键；foxhound 不吞鼠标事件，鼠标左/右/中键固定不可绑（会双触发），Esc 取消。"
            : "点【改】后直接按新键就行：键盘任意键，或鼠标左键 / 右键 / 中键 / 侧键（写进 bindings.ini 是 Mouse1…Mouse5）；Esc 取消。",
            14, 422, 774, 20, false, 8.5f, Dim));
        f.Controls.Add(MakeLabel("改完立即生效：键鼠模式下按键马上按新键；屏幕上那排键帽提示要下次进游戏才换字。", 14, 442, 774, 20, false, 8.5f, Color.FromArgb(228, 178, 120)));

        Button rs = MakeBtn("恢复默认按键", 14, 486, 150, 36, 2);
        rs.Click += delegate
        {
            if (MessageBox.Show(f, "把 bindings.ini 恢复成默认按键？会先备份一份。", "恢复默认", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try { if (File.Exists(file)) File.Copy(file, file + ".bak-" + DateTime.Now.ToString("MMdd-HHmmss"), true); } catch { }
            try
            {
                File.WriteAllText(file, DefaultBinds(), new UTF8Encoding(false));
                for (int i = 0; i < BindNames.Length; i++) valueLabels[i].Text = ReadBind(file, BindNames[i]);
                Log("bindings.ini 已恢复默认");
            }
            catch (Exception ex) { MessageBox.Show(f, "恢复失败：" + ex.Message, "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        Button op = MakeBtn("打开 bindings.ini", 176, 486, 160, 36, 1);
        op.Click += delegate { try { Process.Start("notepad.exe", file); } catch { } };
        Button dn = MakeBtn("完成", 688, 486, 100, 36, 0);
        dn.Click += delegate { f.Close(); };
        f.Controls.Add(rs);
        f.Controls.Add(op);
        f.Controls.Add(dn);

        f.ShowDialog(this);
    }

    // ================= 存档页 =================
    private void BuildSavesPage()
    {
        pnlSaves = new Panel();
        pnlSaves.Location = new Point(CX, CY);
        pnlSaves.Size = new Size(CW, CH);
        MakeGlassPanel(pnlSaves);
        pnlSaves.Visible = false;
        Controls.Add(pnlSaves);

        pnlSaves.Controls.Add(MakeLabel("存档管理", 4, 4, 420, 24, true, 12f, Ink));
        pnlSaves.Controls.Add(MakeLabel("小寞启动器 · 存档管理 · 导出 / 导入 / 备份 / 替换", 4, 28, 560, 18, false, 8f, Dim));

        pnlSaves.Controls.Add(MakeLabel("① 存档目录（TitleId）：", 4, 56, 170, 20, false, 8.5f, Ink));
        cbTitle = new ComboBox();
        cbTitle.Location = new Point(184, 52);
        cbTitle.Size = new Size(250, 26);
        cbTitle.DropDownStyle = ComboBoxStyle.DropDownList;
        cbTitle.FlatStyle = FlatStyle.Flat;
        cbTitle.BackColor = lightMode ? Color.FromArgb(255, 255, 255) : Color.FromArgb(38, 29, 62);
        cbTitle.ForeColor = Ink;
        cbTitle.Font = UI(9);
        cbTitle.SelectedIndexChanged += delegate { ShowTitleInfo(); };
        pnlSaves.Controls.Add(cbTitle);

        Button btnRefresh = MakeBtn("刷新", 442, 52, 66, 26, 1);
        btnRefresh.Click += delegate { RefreshSavesUi(); };
        pnlSaves.Controls.Add(btnRefresh);

        lblDataPath = MakeLabel("", 516, 56, 330, 20, false, 8f, Dim);
        pnlSaves.Controls.Add(lblDataPath);

        pnlSaves.Controls.Add(MakeLabel("② 当前存档信息", 4, 88, 200, 18, false, 8.5f, Ink));
        pnlSaves.Controls.Add(MakeLabel("存档文件结构（saves / storage）", 350, 88, 400, 18, false, 8.5f, Ink));

        tbInfo = MakeBox(4, 108, 330, 168, true, true);
        pnlSaves.Controls.Add(tbInfo);
        DressInput(pnlSaves, tbInfo);

        tvFiles = new TreeView();
        tvFiles.Location = new Point(350, 108);
        tvFiles.Size = new Size(502, 168);
        tvFiles.BackColor = lightMode ? Color.FromArgb(246, 245, 250) : Color.FromArgb(32, 24, 54);
        tvFiles.ForeColor = Ink;
        tvFiles.BorderStyle = BorderStyle.FixedSingle;
        tvFiles.LineColor = Color.FromArgb(90, 76, 130);
        tvFiles.Font = UI(8.5f);
        tvFiles.HideSelection = false;
        RoundControl(tvFiles, 8f);
        pnlSaves.Controls.Add(tvFiles);
        DressTree(pnlSaves, tvFiles);

        Button exp = MakeBtn("导出存档", 4, 286, 150, 38, 0);
        exp.Click += delegate { ExportSave(); };
        Button imp = MakeBtn("导入 / 替换存档（zip）", 164, 286, 190, 38, 0);
        imp.Click += delegate { ImportSave(); };
        Button bak = MakeBtn("一键备份到本地", 364, 286, 170, 38, 1);
        bak.Click += delegate { BackupSave(); };
        Button opn = MakeBtn("打开存档目录", 544, 286, 150, 38, 1);
        opn.Click += delegate { OpenDataDir(); };
        Button cls = MakeBtn("关闭游戏", 704, 286, 148, 38, 2);
        cls.Click += delegate { CloseGame(); };
        pnlSaves.Controls.Add(exp);
        pnlSaves.Controls.Add(imp);
        pnlSaves.Controls.Add(bak);
        pnlSaves.Controls.Add(opn);
        pnlSaves.Controls.Add(cls);

        pnlSaves.Controls.Add(MakeLabel("操作日志", 4, 334, 200, 18, false, 8.5f, Ink));
        tbLog = MakeBox(4, 354, 848, 170, true, true);
        pnlSaves.Controls.Add(tbLog);
        DressInput(pnlSaves, tbLog);

        // 存档页原来内容贴着卡片左边（x=4），比设置/画质页的 24 内边距窄一截；
        // 整页统一右移 20，右边缘仍留 30，和别的页对齐。
        foreach (Control c in pnlSaves.Controls) c.Left += 20;
    }

    // ---- 启动日志：每次打开一个文件，最多留 5 个 ----
    private void CreateLog()
    {
        try
        {
            logsDir = Path.Combine(exeDir, "logs");
            Directory.CreateDirectory(logsDir);
            logFile = Path.Combine(logsDir, "launcher-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            string head =
                "小寞启动器 日志\r\n" +
                "时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" +
                "程序：" + Application.ExecutablePath + "\r\n" +
                "内置 victory.exe：" + (victoryVer == "" ? "（缺失）" : victoryVer) + "\r\n" +
                "游戏目录：" + (gameDir == "" ? "（未选）" : gameDir) + "\r\n" +
                "缓存目录：" + cacheDir + "\r\n" +
                "存档目录：" + dataDir + "\r\n" +
                (gpuName == "" ? "" : "显卡：" + gpuName + "\r\n") +
                "----------------------------------------\r\n";
            File.AppendAllText(logFile, head, new UTF8Encoding(false));
            PruneLogs(5);
        }
        catch { }
    }

    private void PruneLogs(int keep)
    {
        try
        {
            string dir = logsDir == "" ? Path.Combine(exeDir, "logs") : logsDir;
            if (!Directory.Exists(dir)) return;
            List<FileInfo> all = new List<FileInfo>();
            foreach (string f in Directory.GetFiles(dir, "*.log")) all.Add(new FileInfo(f));
            all.Sort(delegate(FileInfo a, FileInfo b) { return string.CompareOrdinal(a.Name, b.Name); });
            while (all.Count > keep)
            {
                try { File.Delete(all[0].FullName); } catch { }
                all.RemoveAt(0);
            }
        }
        catch { }
    }

    private void RefreshLogUi()
    {
        if (lbLogs == null) return;
        lbLogs.Items.Clear();
        logPaths.Clear();
        string dir = logsDir == "" ? Path.Combine(exeDir, "logs") : logsDir;
        try
        {
            if (Directory.Exists(dir))
            {
                List<FileInfo> all = new List<FileInfo>();
                foreach (string f in Directory.GetFiles(dir, "*.log")) all.Add(new FileInfo(f));
                all.Sort(delegate(FileInfo a, FileInfo b) { return string.CompareOrdinal(b.Name, a.Name); });
                foreach (FileInfo fi in all)
                {
                    logPaths.Add(fi.FullName);
                    lbLogs.Items.Add(fi.Name + "    " + Fmt(fi.Length) + "    " + fi.LastWriteTime.ToString("MM-dd HH:mm"));
                }
            }
        }
        catch { }
        int n = logPaths.Count;
        lblLogCount.Text = "已保留 " + n + " / 5\r\n" + (n >= 5 ? "再打开一次会删掉最早的" : "还有 " + (5 - n) + " 个位置");
    }

    private void Log(string s)
    {
        string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s;
        if (tbLog != null) tbLog.AppendText(line + "\r\n");
        if (logFile != "")
        {
            try { File.AppendAllText(logFile, line + "\r\n", new UTF8Encoding(false)); }
            catch { }
        }
    }

    private void RefreshSavesUi()
    {
        if (pnlSaves == null) return;
        string root = dataDir == "" ? DefData() : dataDir;
        lblDataPath.Text = root;
        string keep = cbTitle.Text;
        cbTitle.Items.Clear();
        try
        {
            if (Directory.Exists(root))
            {
                List<string> names = new List<string>();
                foreach (string d in Directory.GetDirectories(root)) names.Add(Path.GetFileName(d));
                names.Sort();
                foreach (string n in names) cbTitle.Items.Add(n);
            }
        }
        catch { }
        if (cbTitle.Items.Count == 0)
        {
            tbInfo.Text = "存档目录里还没有东西：\r\n" + root + "\r\n\r\n先进一次游戏、存个档，这里就会出现 TitleId 文件夹。";
            tvFiles.Nodes.Clear();
            return;
        }
        int idx = 0;
        for (int i = 0; i < cbTitle.Items.Count; i++) if ((string)cbTitle.Items[i] == keep) idx = i;
        cbTitle.SelectedIndex = idx;
        ShowTitleInfo();
        Log("存档管理器已就绪。数据根目录：" + root);
    }

    private void ShowTitleInfo()
    {
        string root = dataDir == "" ? DefData() : dataDir;
        string title = cbTitle.Text;
        if (title == "") return;
        string dir = Path.Combine(root, title);
        try
        {
            long total = 0;
            DateTime newest = DateTime.MinValue;
            int files = 0;
            foreach (string f in SafeFiles(dir))
            {
                try
                {
                    total += new FileInfo(f).Length;
                    files++;
                    DateTime w = File.GetLastWriteTime(f);
                    if (w > newest) newest = w;
                }
                catch { }
            }
            string saves = Path.Combine(dir, "saves");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("存档目录：" + dir);
            sb.AppendLine();
            sb.AppendLine("槽位：");
            int slots = 0;
            if (Directory.Exists(saves))
            {
                List<string> items = new List<string>();
                foreach (string d in Directory.GetDirectories(saves, "Player*", SearchOption.AllDirectories)) items.Add(d);
                foreach (string f in Directory.GetFiles(saves, "Player*", SearchOption.AllDirectories)) items.Add(f);
                items.Sort();
                foreach (string it in items)
                {
                    slots++;
                    if (slots > 8) continue;
                    DateTime w = File.GetLastWriteTime(it);
                    sb.AppendLine("  " + slots + ". " + Path.GetFileName(it) + "    最后保存：" + w.ToString("yyyy-MM-dd HH:mm:ss"));
                }
            }
            if (slots == 0) sb.AppendLine("  （还没存过档）");
            sb.AppendLine();
            sb.AppendLine("文件总计：" + files + " 个，共 " + Fmt(total) + "（不含崩溃转储）");
            sb.AppendLine("最后修改：" + (newest == DateTime.MinValue ? "—" : newest.ToString("yyyy-MM-dd HH:mm:ss")));
            tbInfo.Text = sb.ToString();
            FillTree(dir);
        }
        catch (Exception ex)
        {
            tbInfo.Text = "读取失败：" + ex.Message;
        }
    }

    private List<string> SafeFiles(string dir)
    {
        List<string> all = new List<string>();
        if (!Directory.Exists(dir)) return all;
        Stack<string> stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0 && all.Count < 4000)
        {
            string cur = stack.Pop();
            try
            {
                foreach (string f in Directory.GetFiles(cur)) all.Add(f);
                foreach (string d in Directory.GetDirectories(cur)) stack.Push(d);
            }
            catch { }
        }
        return all;
    }

    private void FillTree(string dir)
    {
        tvFiles.BeginUpdate();
        tvFiles.Nodes.Clear();
        TreeNode root = tvFiles.Nodes.Add(Path.GetFileName(dir));
        AddNodes(root, dir, 0);
        root.Expand();
        tvFiles.EndUpdate();
    }

    private void AddNodes(TreeNode parent, string dir, int depth)
    {
        if (depth > 4) return;
        try
        {
            int shown = 0;
            foreach (string d in Directory.GetDirectories(dir))
            {
                if (shown++ > 12) break;
                TreeNode n = parent.Nodes.Add(Path.GetFileName(d));
                AddNodes(n, d, depth + 1);
                n.Expand();
            }
            shown = 0;
            foreach (string f in Directory.GetFiles(dir))
            {
                if (shown++ > 12) break;
                parent.Nodes.Add(Path.GetFileName(f));
            }
        }
        catch { }
    }

    private static string Fmt(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return string.Format("{0:0.00} GB", bytes / 1024.0 / 1024.0 / 1024.0);
        if (bytes >= 1024L * 1024) return string.Format("{0:0.0} MB", bytes / 1024.0 / 1024.0);
        if (bytes >= 1024) return string.Format("{0:0.0} KB", bytes / 1024.0);
        return bytes + " B";
    }

    private string TitleDir()
    {
        string root = dataDir == "" ? DefData() : dataDir;
        return Path.Combine(root, cbTitle.Text);
    }

    private void ExportSave()
    {
        if (cbTitle.Text == "") { Log("先选一个存档目录。"); return; }
        string dir = TitleDir();
        if (!Directory.Exists(dir)) { Log("这个目录不存在：" + dir); return; }
        using (SaveFileDialog dlg = new SaveFileDialog())
        {
            dlg.Filter = "压缩包 (*.zip)|*.zip";
            dlg.FileName = cbTitle.Text + "-存档-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".zip";
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
                ZipFile.CreateFromDirectory(dir, dlg.FileName, CompressionLevel.Optimal, true);
                Log("已导出：" + dlg.FileName);
            }
            catch (Exception ex) { Log("导出失败：" + ex.Message); }
        }
    }

    private void ImportSave()
    {
        if (cbTitle.Text == "") { Log("先在①里选要替换的 TitleId。"); return; }
        using (OpenFileDialog dlg = new OpenFileDialog())
        {
            dlg.Filter = "压缩包 (*.zip;*.7z)|*.zip;*.7z|所有文件 (*.*)|*.*";
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            if (!dlg.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "这个面板只认 zip。7z 请先解压成 zip，或手动复制进去。", "格式不对", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string dir = TitleDir();
            if (MessageBox.Show(this, "会先把你现在的存档备份，再覆盖成压缩包里的。\r\n继续吗？", "导入 / 替换存档", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try
            {
                BackupTo(Path.Combine(exeDir, "存档备份"), cbTitle.Text, "preimport");
                using (ZipArchive za = ZipFile.OpenRead(dlg.FileName))
                {
                    // 压缩包里如果多套了一层同名文件夹，剥掉
                    string prefix = "";
                    bool allSame = true;
                    foreach (ZipArchiveEntry e in za.Entries)
                    {
                        string[] seg = e.FullName.Split('/');
                        if (seg.Length < 2 || seg[0] != cbTitle.Text) { allSame = false; break; }
                    }
                    if (allSame && za.Entries.Count > 0) prefix = cbTitle.Text + "/";
                    Directory.CreateDirectory(dir);
                    int n = 0;
                    foreach (ZipArchiveEntry e in za.Entries)
                    {
                        string rel = e.FullName;
                        if (prefix != "" && rel.StartsWith(prefix)) rel = rel.Substring(prefix.Length);
                        if (rel == "" || rel.EndsWith("/")) continue;
                        string target = Path.Combine(dir, rel.Replace('/', '\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        using (Stream input = e.Open())
                        using (FileStream output = new FileStream(target, FileMode.Create, FileAccess.Write))
                            input.CopyTo(output);
                        n++;
                    }
                    Log("已导入 " + n + " 个文件到：" + dir);
                    ShowTitleInfo();
                }
            }
            catch (Exception ex) { Log("导入失败：" + ex.Message); }
        }
    }

    private void BackupTo(string destRoot, string title, string tag)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string dest = Path.Combine(destRoot, title + "-" + tag + "-" + stamp);
        CopyDir(TitleDir(), dest);
        Log("已备份到：" + dest);
    }

    private void BackupSave()
    {
        if (cbTitle.Text == "") { Log("先选一个 TitleId。"); return; }
        try { BackupTo(Path.Combine(exeDir, "存档备份"), cbTitle.Text, "backup"); }
        catch (Exception ex) { Log("备份失败：" + ex.Message); }
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src))
            File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (string d in Directory.GetDirectories(src))
            CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    private void OpenDataDir()
    {
        string root = dataDir == "" ? DefData() : dataDir;
        if (cbTitle.Text != "") root = TitleDir();
        if (Directory.Exists(root)) Process.Start("explorer.exe", root);
        else Log("目录不存在：" + root);
    }

    // 这个按钮以前错调 OpenDataDir()，打开的是存档目录，用户看到旧路径就以为缓存没改。
    // 现在只认引擎实际使用的 EffectiveCacheDir()，目录不存在就先建出来再打开。
    private void OpenCacheDir()
    {
        string root = EffectiveCacheDir();
        if (root == "") root = cacheDir;
        if (root == "") root = DefCache();
        try { Directory.CreateDirectory(root); } catch { }
        if (Directory.Exists(root))
        {
            Log("打开着色器缓存目录：" + root);
            Process.Start("explorer.exe", root);
        }
        else
        {
            status = "缓存目录建不出来：" + root;
            Log("缓存目录不存在且无法创建：" + root);
            Invalidate();
        }
    }

    private void CloseGame()
    {
        int killed = 0;
        foreach (Process p in Process.GetProcesses())
        {
            string n = p.ProcessName.ToLower();
            if (n == "victory" || n == "game_scarlett_master")
            {
                try { p.Kill(); killed++; } catch { }
            }
        }
        Log(killed > 0 ? "已结束 " + killed + " 个游戏进程。" : "游戏没在运行。");
        if (killed > 0) SetFlow(3, "已结束");
    }

    // ================= 画界面 =================
    private void DrawStars(Graphics g)
    {
        Random r = new Random(7);
        for (int i = 0; i < 120; i++)
        {
            int x = r.Next(60, W - 10), y = r.Next(10, H - 10);
            int a = r.Next(30, 120), s = r.Next(1, 3);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(lightMode ? (int)(a * 0.22f) : a, 139, 92, 246)))
                g.FillEllipse(b, x, y, s, s);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using (LinearGradientBrush bg = new LinearGradientBrush(new Rectangle(0, 0, W, H),
            lightMode ? Color.FromArgb(255, 254, 255) : Color.FromArgb(46, 24, 88),
            lightMode ? Color.FromArgb(232, 229, 237) : Color.FromArgb(10, 6, 22), 60f))
            g.FillRectangle(bg, 0, 0, W, H);
        // 左上角一团紫光：R★ 那种霓虹感，但只做背景，不抢内容
        using (GraphicsPath gp = new GraphicsPath())
        {
            gp.AddEllipse(new RectangleF(-260, -300, 720, 620));
            using (PathGradientBrush pb = new PathGradientBrush(gp))
            {
                pb.CenterColor = Color.FromArgb(lightMode ? 10 : 86, 139, 92, 246);
                pb.SurroundColors = new Color[] { Color.FromArgb(0, 139, 92, 246) };
                g.FillPath(pb, gp);
            }
        }
        DrawStars(g);

        // 顶栏：一条比背景亮一点的横带 + 一条细线，把“标题区”和内容分开
        using (LinearGradientBrush band = new LinearGradientBrush(new Rectangle(0, 0, W, 104),
            G(34), G(6), 90f))
            g.FillRectangle(band, 0, 0, W, 104);
        // 4.3.21：状态条占据这条横线，删掉，避免细线穿过四段胶囊
        // 最外面一圈细白边：窗体边缘不再“糊”在桌面上
        using (GraphicsPath edge = RoundRect(new RectangleF(0.5f, 0.5f, W - 1, H - 1), 18))
        using (Pen pen = new Pen(GB(84), 1f))
            g.DrawPath(pen, edge);

        // 左侧导航栏：白色玻璃条（日光版是浅灰卡），带中文标签
        using (GraphicsPath p = RoundRect(new RectangleF(RailX, 14, RailW, H - 28), 20))
        {
            using (LinearGradientBrush b = new LinearGradientBrush(
                new RectangleF(RailX, 14, RailW, H - 28),
                lightMode ? Color.FromArgb(255, 255, 255) : Color.FromArgb(46, 255, 255, 255),
                lightMode ? Color.FromArgb(243, 242, 247) : Color.FromArgb(16, 255, 255, 255), 90f))
                g.FillPath(b, p);
            using (Pen pen = new Pen(GB(70), 1f)) g.DrawPath(pen, p);
        }
        DrawBrand(g);
        DrawRail(g);

        bool narrowTop = W < 1024;
        {
            float titleY = narrowTop ? 15 : 18;
            const string title = "小寞启动器V4.4";
            using (Font f1 = UI(narrowTop ? 18 : 26, FontStyle.Bold))
            {
                using (SolidBrush b = new SolidBrush(Ink))
                    g.DrawString(title, f1, b, CX, titleY);
                SizeF ts = g.MeasureString(title, f1);
                using (Font ft = UI(narrowTop ? 11 : 14, FontStyle.Bold))
                {
                    float tx = CX + ts.Width - 4;
                    using (SolidBrush bt = new SolidBrush(Color.FromArgb(230, 150, 110, 255)))
                        g.DrawString("球球打赏", ft, bt, tx, titleY + (narrowTop ? 4 : 8));
                    // 打赏字样后面一颗小 R★：点缀，不大
                    float sx = tx + g.MeasureString("球球打赏", ft).Width + 4;
                    using (SolidBrush b2 = new SolidBrush(Color.FromArgb(210, 139, 92, 246)))
                        g.FillPolygon(b2, StarPoints(sx, narrowTop ? 27 : 36, 9, 5));
                }
            }
        }

        string sub;
        if (page == 0) sub = "小寞启动器 · GTA6 一键启动 · VIctory-NVIDIA " + (victoryVer == "" ? "新版" : victoryVer) + " · 选一个挡位就能进游戏";
        else if (page == 1) sub = "设置 · 缓存与存档位置（写 victory.toml）";
        else if (page == 3) sub = "工具 · 进程 / 缓存 / 虚拟内存 / 目录，一键处理";
        else if (page == 4) sub = "自定义画质 · 画面 + 42 项引擎开关，一行一项";
        else if (page == 5) sub = "终端 · 引擎输出 / 危险与警告 / 本局分析";
        else if (page == 6) sub = "修改器 · 进游戏后生效，数值从启动器同步进去";
        else sub = "存档管理 · 导出 / 导入 / 备份 / 替换";
        // 窄窗那行留给顶栏控件，副标题不再画（否则必重叠）
        if (!narrowTop)
        {
            using (Font f2 = UI(10))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(186, 174, 218)))
                g.DrawString(sub, f2, b, CX + 2, 72);
        }

        DrawTopIcons(g);
        DrawInputSwitch(g);
        DrawTopTipButton(g);
        DrawBindsButton(g);

        if (page == 0)
        {
            DrawStatusFlow(g);
            for (int i = 0; i < modes.Count; i++) DrawRow(g, i);

            // 4.3.21：上面四段状态条已经能看出在编译/运行，原来那块大进度条不再画，留白给水印。
            using (SolidBrush b = new SolidBrush(Color.FromArgb(lightMode ? 26 : 38, 139, 92, 246)))
                g.FillPolygon(b, StarPoints(W - 96, 380, 30, 5));
            using (Font fw = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(lightMode ? 110 : 86, lightMode ? 96 : 202, lightMode ? 140 : 186, lightMode ? 210 : 252)))
                g.DrawString("VIctory-NVIDIA", fw, b, W - 268, 372);
            // 状态区跟着窗口高度收：窗户压到最小 700 高时，别压到下面那排按钮上
            // 4.3.27：矮窗（<640）卡片墙占掉两行，状态只留一行大字，否则会直接压在第二排卡片上
            bool tightHome = H < 640;
            // 4.4.4：整块状态区上移（512 → 430），下面腾出位置放一个小终端。
            int sy = tightHome ? 266 : Math.Min(430, H - 300);
            using (Pen hair = new Pen(Color.FromArgb(36, 255, 255, 255), 1f))
                g.DrawLine(hair, CX, sy - 10, W - 40, sy - 10);

            using (Font f3 = UI(10.5f, FontStyle.Bold))
            using (SolidBrush b = new SolidBrush(Ink))
                g.DrawString(status, f3, b, CX, sy);
            using (Font f4 = UI(8.8f))
            using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(120, 108, 148) : Color.FromArgb(158, 148, 186)))
            {
                if (tightHome)
                {
                    string gpu = gpuName == "" ? "" : (gpuName.Length > 26 ? gpuName.Substring(0, 26) + "…" : gpuName);
                    string info = "F1 设置 · F3 帧数   ·   目录 " + (gameDir == "" ? "未选择" : gameDir)
                        + (gpu == "" ? "" : "   ·   " + gpu);
                    g.DrawString(info, f4, b, CX, sy + 21);
                }
                else
                {
                    g.DrawString("游戏内 F1 设置 · F3 帧数 ｜ 右上角：日光/黑夜 · 换目录 · 关闭", f4, b, CX, sy + 24);
                    string gpu = gpuName == "" ? "" : (gpuName.Length > 26 ? gpuName.Substring(0, 26) + "…" : gpuName);
                    string info = "目录 " + (gameDir == "" ? "未选择" : gameDir)
                        + (ramGb > 0 ? "   ·   内存 " + ramGb.ToString("0.0") + "GB" : "")
                        + (gpu == "" ? "" : "   ·   " + gpu);
                    g.DrawString(info, f4, b, CX, sy + 48);
                    // 4.3.29：免费声明，常驻首页状态区下面一行
                    using (Font f5 = UI(8.6f, FontStyle.Bold))
                    using (SolidBrush b5 = new SolidBrush(lightMode ? Color.FromArgb(180, 196, 74, 96) : Color.FromArgb(196, 255, 128, 150)))
                        g.DrawString("本产品完全免费，只有打赏，没有付费版 · 严禁倒卖牟利 · QQ 3221546354 联系我", f5, b5, CX, sy + 70);
                }
            }
            // 4.4.4：状态区下面一条小终端（只读，6 行运行日志），矮窗不画
            if (!tightHome) DrawHomeTerminal(g, sy + 92);
            DrawStartButton(g);
            DrawKillButton(g);
            DrawCacheButtons(g);
        }
    }

    // 顶栏“打赏”：放在键位设置左边，和顶栏同一套自绘圆角，避免原生按钮的黑角。
    private void DrawTopTipButton(Graphics g)
    {
        Rectangle rc = btnTopTip;
        bool hot = topTipHover;
        using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 9f))
        {
            if (lightMode)
            {
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height),
                    hot ? Color.FromArgb(134, 90, 255) : Accent1,
                    hot ? Color.FromArgb(106, 68, 226) : Accent2, 0f))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(116, 82, 214), 1f))
                    g.DrawPath(pen, p);
            }
            else
            {
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height),
                    hot ? Color.FromArgb(96, 78, 168) : Color.FromArgb(78, 62, 140),
                    hot ? Color.FromArgb(66, 52, 124) : Color.FromArgb(52, 40, 100), 90f))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(GB(hot ? 130 : 74), 1f))
                    g.DrawPath(pen, p);
            }
        }
        using (Font f = UI(10f, FontStyle.Bold))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            using (SolidBrush b = new SolidBrush(Color.White))
                g.DrawString("打赏", f, b, new RectangleF(rc.X, rc.Y - 1, rc.Width, rc.Height), sf);
        }
    }

    // 顶栏“键位设置”：以前是叠在窗体上的按钮控件，圆角处会露出深色方块（窗体背景是自绘的，
    // 控件只能拿到窗体的 BackColor）。现在跟别的东西一样，直接在窗体上画。
    private void DrawBindsButton(Graphics g)
    {
        Rectangle rc = btnBinds;
        bool hot = bindsHover;
        using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 9f))
        {
            if (lightMode)
            {
                // 4.2 的顶栏按钮是实紫渐变 + 白字；4.3 之前改成白底紫字，跟旁边开关不搭。
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height),
                    hot ? Color.FromArgb(134, 90, 255) : Accent1,
                    hot ? Color.FromArgb(106, 68, 226) : Accent2, 0f))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(116, 82, 214), 1f))
                    g.DrawPath(pen, p);
            }
            else
            {
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height),
                    hot ? Color.FromArgb(96, 78, 168) : Color.FromArgb(78, 62, 140),
                    hot ? Color.FromArgb(66, 52, 124) : Color.FromArgb(52, 40, 100), 90f))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(GB(hot ? 130 : 74), 1f))
                    g.DrawPath(pen, p);
            }
        }
        using (Font f = UI(10f, FontStyle.Bold))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            using (SolidBrush b = new SolidBrush(Color.White))
                g.DrawString("键位设置", f, b, new RectangleF(rc.X, rc.Y - 1, rc.Width, rc.Height), sf);
        }
    }

    // 顶栏右上角的“操作方式”开关：键盘鼠标 / 手柄，点了立刻写进 F1 的设置
    private void DrawInputSwitch(Graphics g)
    {
        Rectangle rc = segInput;
        using (Font fl = UI(8f))
        using (SolidBrush bl = new SolidBrush(lightMode ? Color.FromArgb(112, 96, 142) : Color.FromArgb(150, 142, 180)))
            g.DrawString("操作方式", fl, bl, rc.X - 72, rc.Y + 8);

        using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), rc.Height / 2f))
        {
            using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(232, 226, 248) : Color.FromArgb(44, 34, 80))) g.FillPath(b, p);
            using (Pen pen = new Pen(lightMode ? Color.FromArgb(190, 180, 225) : Color.FromArgb(70, 58, 116), 1f)) g.DrawPath(pen, p);
        }
        string[] labels = new string[] { "键盘鼠标", "手柄" };
        int hw = rc.Width / 2;
        for (int i = 0; i < 2; i++)
        {
            Rectangle half = new Rectangle(rc.X + i * hw + 2, rc.Y + 2, hw - 4, rc.Height - 4);
            bool on = (inputMode == i);
            if (on)
            {
                using (GraphicsPath p = RoundRect(new RectangleF(half.X, half.Y, half.Width, half.Height), half.Height / 2f))
                {
                    if (lightMode)
                    {
                        // 跟 4.2 一样：选中的那半是实紫渐变，不是淡紫底。
                        using (LinearGradientBrush b = new LinearGradientBrush(half, Accent1, Accent2, 0f))
                            g.FillPath(b, p);
                        using (Pen pen = new Pen(Color.FromArgb(116, 82, 214), 1f))
                            g.DrawPath(pen, p);
                    }
                    else
                    {
                        using (LinearGradientBrush b = new LinearGradientBrush(half, Accent1, Accent2, 0f))
                            g.FillPath(b, p);
                    }
                }
            }
            else if (segHover == i)
            {
                using (GraphicsPath p = RoundRect(new RectangleF(half.X, half.Y, half.Width, half.Height), half.Height / 2f))
                using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(24, 60, 40, 110) : Color.FromArgb(62, 50, 104)))
                    g.FillPath(b, p);
            }
            using (Font f = UI(9f, on ? FontStyle.Bold : FontStyle.Regular))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                using (SolidBrush b = new SolidBrush(on ? Color.White : (lightMode ? Color.FromArgb(100, 92, 120) : Color.FromArgb(196, 188, 220))))
                    g.DrawString(labels[i], f, b, half, sf);
            }
        }
    }

    private void SetInputMode(int m)
    {
        if (m < 0 || m > 1 || m == inputMode) return;
        inputMode = m;
        SaveUiState();
        WriteInputSettings();
        EnsureBindings(true);
        status = m == 0
            ? "操作方式：键盘鼠标（已写入 F1 设置，重开游戏生效）"
            : "操作方式：手柄（已写入 F1 设置，重开游戏生效）";
        Log(status);
        Invalidate();
    }

    // 导航栏顶上的 R★ 标记：直接用打包进 exe 的 logo.png（聊过的霓虹版缩小）
    private static Image brandLogo;
    private static bool brandTried;

    private static Image BrandLogo()
    {
        if (brandTried) return brandLogo;
        brandTried = true;
        try
        {
            using (Stream s = typeof(Launcher).Assembly.GetManifestResourceStream("logo"))
            {
                if (s != null) brandLogo = Image.FromStream(s);
            }
        }
        catch { brandLogo = null; }
        if (brandLogo == null)
        {
            string f = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "logo.png");
            try { if (File.Exists(f)) brandLogo = Image.FromFile(f); } catch { brandLogo = null; }
        }
        return brandLogo;
    }

    private void DrawBrand(Graphics g)
    {
        RectangleF box = new RectangleF(RailX + 18, 28, 60, 60);
        Image logo = BrandLogo();
        using (GraphicsPath clip = RoundRect(box, 15))
        {
            if (logo != null)
            {
                g.SetClip(clip);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(logo, box);
                g.ResetClip();
            }
            else
            {
                using (LinearGradientBrush b = new LinearGradientBrush(box, Color.FromArgb(150, 108, 255), Color.FromArgb(92, 44, 214), 55f))
                    g.FillPath(b, clip);
                using (Font f = new Font("Segoe UI", 27, FontStyle.Bold))
                using (SolidBrush b = new SolidBrush(Color.White))
                    g.DrawString("R", f, b, box.X + 16, box.Y + 6);
                using (SolidBrush b = new SolidBrush(Color.White))
                    g.FillPolygon(b, StarPoints(box.X + 40, box.Y + 42, 10, 5));
            }
        }

        using (Font fs = UI(9.5f, FontStyle.Bold))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center;
            using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(108, 92, 140) : Color.FromArgb(206, 194, 236)))
                g.DrawString("小寞 4.4", fs, b, new RectangleF(RailX, 94, RailW, 20), sf);
        }
        using (Pen pen = new Pen(Color.FromArgb(56, 255, 255, 255), 1f))
            g.DrawLine(pen, RailX + 28, 126, RailX + RailW - 28, 126);
    }

    // 五角星顶点（点缀用）
    private static PointF[] StarPoints(float cx, float cy, float r, int n)
    {
        PointF[] pts = new PointF[10];
        for (int i = 0; i < 10; i++)
        {
            double a = -Math.PI / 2 + i * Math.PI / 5;
            float rr = (i % 2 == 0) ? r : r * 0.42f;
            pts[i] = new PointF((float)(cx + Math.Cos(a) * rr), (float)(cy + Math.Sin(a) * rr));
        }
        return pts;
    }

    private void DrawRail(Graphics g)
    {
        string[] names = new string[] { "启动", "设置", "存档", "工具", "画质", "终端", "修改器" };
        for (int i = 0; i < railIcons.Length; i++)
        {
            Rectangle rc = railIcons[i];
            bool active = (page == i);
            bool hot = (railHover == i);

            if (active)
            {
                using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 14))
                {
                    if (lightMode)
                    {
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(235, 228, 250)))
                            g.FillPath(b, p);
                        using (Pen pen = new Pen(Color.FromArgb(170, 150, 118, 216), 1f))
                            g.DrawPath(pen, p);
                    }
                    else
                    {
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(242, 255, 255, 255)))
                            g.FillPath(b, p);
                    }
                }
            }
            else if (hot)
            {
                using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 14))
                using (SolidBrush b = new SolidBrush(G(34)))
                    g.FillPath(b, p);
            }

            Color ink = active ? (lightMode ? Color.FromArgb(74, 50, 120) : DeepInk) : Ink;
            Color iconInk = active ? (lightMode ? Color.FromArgb(126, 84, 216) : RStarPurple) : Dim;
            float cx = rc.X + 30, cy = rc.Y + rc.Height / 2f;
            using (Pen pen = new Pen(iconInk, 1.8f))
            {
                if (i == 0) // 房子
                {
                    PointF[] roof = new PointF[] { new PointF(cx, cy - 10), new PointF(cx + 10, cy - 1), new PointF(cx - 10, cy - 1) };
                    g.FillPolygon(new SolidBrush(iconInk), roof);
                    g.DrawRectangle(pen, cx - 7, cy - 1, 14, 11);
                }
                else if (i == 1) // 齿轮
                {
                    g.DrawEllipse(pen, cx - 6, cy - 6, 12, 12);
                    for (int k = 0; k < 8; k++)
                    {
                        double a = k * Math.PI / 4;
                        g.DrawLine(pen, (float)(cx + Math.Cos(a) * 7), (float)(cy + Math.Sin(a) * 7),
                            (float)(cx + Math.Cos(a) * 10), (float)(cy + Math.Sin(a) * 10));
                    }
                }
                else if (i == 2) // 存档箱子
                {
                    g.DrawRectangle(pen, cx - 10, cy - 7, 20, 14);
                    g.DrawLine(pen, cx - 10, cy - 2, cx + 10, cy - 2);
                    g.DrawRectangle(pen, cx - 3, cy - 7, 6, 3);
                }
                else if (i == 3) // 工具：小锤子
                {
                    g.DrawLine(pen, cx - 7, cy + 9, cx + 3, cy - 1);
                    g.FillRectangle(new SolidBrush(iconInk), cx + 1, cy - 10, 10, 5);
                    g.DrawLine(pen, cx + 1, cy - 5, cx + 11, cy - 5);
                }
                else if (i == 4) // 自定义：四个小方点 + 中间一个圈
                {
                    g.DrawEllipse(pen, cx - 5, cy - 5, 10, 10);
                    g.FillRectangle(new SolidBrush(iconInk), cx - 11, cy - 11, 4, 4);
                    g.FillRectangle(new SolidBrush(iconInk), cx + 7, cy - 11, 4, 4);
                    g.FillRectangle(new SolidBrush(iconInk), cx - 11, cy + 7, 4, 4);
                    g.FillRectangle(new SolidBrush(iconInk), cx + 7, cy + 7, 4, 4);
                }
                else if (i == 5) // 终端：> 加下划线
                {
                    g.DrawLine(pen, cx - 8, cy - 7, cx - 2, cy - 1);
                    g.DrawLine(pen, cx - 2, cy - 1, cx - 8, cy + 5);
                    g.DrawLine(pen, cx + 1, cy + 5, cx + 10, cy + 5);
                }
                else // 修改器：十字准星
                {
                    g.DrawEllipse(pen, cx - 8, cy - 8, 16, 16);
                    g.DrawLine(pen, cx - 8, cy, cx - 13, cy);
                    g.DrawLine(pen, cx + 8, cy, cx + 13, cy);
                    g.DrawLine(pen, cx, cy - 8, cx, cy - 13);
                    g.DrawLine(pen, cx, cy + 8, cx, cy + 13);
                }
            }

            using (Font f = UI(11.5f, FontStyle.Bold))
            using (StringFormat sf = new StringFormat())
            {
                sf.LineAlignment = StringAlignment.Center;
                using (SolidBrush b = new SolidBrush(ink))
                    g.DrawString(names[i], f, b, new RectangleF(rc.X + 54, rc.Y, rc.Width - 60, rc.Height), sf);
            }
            if (active)
            {
                using (SolidBrush b = new SolidBrush(RStarPurple))
                    g.FillPolygon(b, StarPoints(rc.Right - 16, rc.Y + rc.Height / 2f, 6.5f, 5));
            }
        }
    }

    private void DrawTopIcons(Graphics g)
    {
        using (Pen pen = new Pen(lightMode ? Color.FromArgb(110, 84, 160) : Color.FromArgb(200, 192, 220), 1.4f))
        {
            for (int i = 0; i < topIcons.Length; i++)
            {
                Rectangle rc = topIcons[i];
                bool hot = rc.Contains(PointToClient(Cursor.Position));
                using (GraphicsPath p = RoundRect(new RectangleF(rc.X - 4, rc.Y - 4, rc.Width + 8, rc.Height + 8), (rc.Width + 8) / 2f))
                using (SolidBrush b = new SolidBrush(hot ? G(36) : G(14)))
                    g.FillPath(b, p);
                float cx = rc.X + rc.Width / 2f, cy = rc.Y + rc.Height / 2f;
                if (i == 0)
                {
                    // 太阳 = 日光 / 黑夜切换（黑夜版画空心太阳，日光版画实心，一眼看出当前是哪套）
                    if (lightMode)
                    {
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 176, 64)))
                            g.FillEllipse(b, cx - 4.5f, cy - 4.5f, 9, 9);
                    }
                    else
                    {
                        g.DrawEllipse(pen, cx - 4.5f, cy - 4.5f, 9, 9);
                    }
                    for (int k = 0; k < 8; k++)
                    {
                        double a = k * Math.PI / 4;
                        g.DrawLine(pen, (float)(cx + Math.Cos(a) * 8), (float)(cy + Math.Sin(a) * 8),
                            (float)(cx + Math.Cos(a) * 10.5), (float)(cy + Math.Sin(a) * 10.5));
                    }
                }
                else if (i == 1)
                {
                    using (GraphicsPath p = new GraphicsPath())
                    {
                        p.AddLine(cx - 8, cy - 5, cx - 2, cy - 5);
                        p.AddLine(cx - 2, cy - 5, cx, cy - 2);
                        p.AddLine(cx, cy - 2, cx + 8, cy - 2);
                        p.AddLine(cx + 8, cy - 2, cx + 8, cy + 6);
                        p.AddLine(cx + 8, cy + 6, cx - 8, cy + 6);
                        p.AddLine(cx - 8, cy + 6, cx - 8, cy - 5);
                        p.CloseFigure();
                        g.DrawPath(pen, p);
                    }
                }
                else
                {
                    g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                    g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
                }
            }
        }
    }

    // 预编译进度条：跑着的时候一直显示，跑完留一分钟，然后自己收起来
    // 4.3.20 首页四段状态条：准备 → 预编译 → 运行 → 退出。
    // 只做“当前走到哪一步”的可视化，真正的进度还在下面那条进度条里，
    // 这样即使引擎不吐 Pipelines，也能一眼看出是在准备、编译、玩、还是已经退了。
    private void SetFlow(int stage, string note)
    {
        if (stage < 0) stage = 0;
        if (stage > 3) stage = 3;
        flowStage = stage;
        flowNote = note == null ? "" : note;
        try { Invalidate(); } catch { }
    }

    // 游戏本体在 victory 进程里跑，不会单独出现 game_scarlett_master.exe：
    // 预编译计时器不能只盯那个进程名，否则游戏都进菜单了还停在“预编译”。
    private bool GameWindowUp()
    {
        try
        {
            foreach (Process p in Process.GetProcessesByName("victory"))
            {
                string title = p.MainWindowTitle;
                if (!string.IsNullOrEmpty(title) &&
                    (title.Contains("Americas") || title.Contains("VIctory") || title.Contains("GTA")))
                    return true;
            }
        }
        catch { }
        return false;
    }

    private void DrawStatusFlow(Graphics g)
    {
        Rectangle area = new Rectangle(CX, 96, CW, 22);
        string[] names = new string[] { "准备", "预编译", "运行", "退出" };
        int labelW = 42, gap = 7;
        int stepW = (CW - labelW - gap * 3) / 4;

        using (Font fl = UI(8f, FontStyle.Bold))
        using (SolidBrush bl = new SolidBrush(Dim))
            g.DrawString("流程", fl, bl, area.X, area.Y + 3);

        for (int i = 0; i < 4; i++)
        {
            int x = area.X + labelW + i * (stepW + gap);
            Rectangle rc = new Rectangle(x, area.Y, stepW, area.Height);
            bool done = i < flowStage;
            bool active = i == flowStage;

            using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 11f))
            {
                if (active)
                {
                    using (LinearGradientBrush b = new LinearGradientBrush(rc, Accent1, Accent2, 0f))
                        g.FillPath(b, p);
                    using (Pen pen = new Pen(lightMode ? Color.FromArgb(116, 82, 214) : Color.FromArgb(150, 128, 240), 1f))
                        g.DrawPath(pen, p);
                }
                else if (done)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(lightMode ? 38 : 46, 62, 190, 132)))
                        g.FillPath(b, p);
                    using (Pen pen = new Pen(Color.FromArgb(lightMode ? 120 : 96, 56, 176, 124), 1f))
                        g.DrawPath(pen, p);
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(G(8)))
                        g.FillPath(b, p);
                    using (Pen pen = new Pen(GB(34), 1f))
                        g.DrawPath(pen, p);
                }
            }

            string label = (done ? "✓ " : "") + (i + 1) + " " + names[i];
            using (Font f = UI(8.2f, FontStyle.Bold))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                Color c = active ? Color.White : (done ? (lightMode ? Color.FromArgb(26, 120, 84) : Color.FromArgb(128, 236, 190)) : Dim);
                using (SolidBrush b = new SolidBrush(c))
                    g.DrawString(label, f, b, rc, sf);
            }
        }
    }

    private void DrawPreloadPanel(Graphics g)
    {
        if (!preRunning && DateTime.Now > prePanelUntil) return;
        Rectangle rc = new Rectangle(CX, 420, CW, 78);
        using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 10))
        using (SolidBrush b = new SolidBrush(Color.FromArgb(22, 255, 255, 255)))
            g.FillPath(b, p);

        // 100% 之后、进程还没退的这段时间（写缓存收尾）最容易被当成“跑完了还在跑”：
        // 那时候 victory 已经不吭声了，界面最后收到的就是 ETA 0:00，一直挂在那儿。
        // 所以这一段单独显示“收尾”，进度条走跑马灯，并写明最后一条进度是几秒前。
        bool wrap = preRunning && !preFinished && preTotal > 0 && preDone >= preTotal;
        // 刚启动、引擎还没吐出第一条“Pipelines x / y”时，进度是未知的：不能显示一条空槽，
        // 否则玩家会以为没在动。这段用来回扫描的亮条表示“还在准备”。
        bool scan = preRunning && !preFinished && preTotal <= 0;

        string head;
        if (scan)
        {
            head = (preStage == "" ? "正在预热着色器管线…" : preStage + "…");
        }
        else if (wrap)
        {
            head = "收尾：写缓存   " + preDone.ToString("N0") + " / " + preTotal.ToString("N0") + " 已编完";
        }
        else if (preTotal > 0)
        {
            double pct = preDone * 100.0 / preTotal;
            head = (preStage == "" ? "预编译" : preStage) + "   " + preDone.ToString("N0") + " / " + preTotal.ToString("N0")
                + "   " + pct.ToString("0.0") + "%";
        }
        else
        {
            head = preRunning ? (preStage == "" ? "正在启动预编译…" : preStage) : "预编译";
        }
        using (Font f1 = UI(9.5f, FontStyle.Bold))
        using (SolidBrush b = new SolidBrush(Color.White))
            g.DrawString(head, f1, b, rc.X + 14, rc.Y + 10);

        Rectangle bar = new Rectangle(rc.X + 14, rc.Y + 34, rc.Width - 28, 7);
        using (GraphicsPath p = RoundRect(new RectangleF(bar.X, bar.Y, bar.Width, bar.Height), 3))
        using (SolidBrush b = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
            g.FillPath(b, p);
        double frac = preTotal > 0 ? Math.Min(1.0, preDone * 1.0 / preTotal) : (preFinished ? 1.0 : 0.0);
        if (scan)
        {
            // 未知进度：亮条从左滑到右，跟“收尾”用同一套动画
            double phase = (DateTime.Now.Millisecond % 1000) / 1000.0;
            int w = 90;
            int x = bar.X + (int)((bar.Width + w) * phase) - w;
            int l = Math.Max(bar.X, x), r = Math.Min(bar.X + bar.Width, x + w);
            if (r > l)
            {
                using (GraphicsPath p = RoundRect(new RectangleF(l, bar.Y, Math.Max(2, r - l), bar.Height), 3))
                using (LinearGradientBrush b = new LinearGradientBrush(bar, Accent2, Accent1, 0f))
                    g.FillPath(b, p);
            }
        }
        else if (wrap)
        {
            // 跑马灯：一根 70 px 的高亮块从左边匀速滑到右边，一秒动一次
            double phase = (DateTime.Now.Millisecond % 1000) / 1000.0;
            int w = 70;
            int x = bar.X + (int)((bar.Width + w) * phase) - w;
            int l = Math.Max(bar.X, x), r = Math.Min(bar.X + bar.Width, x + w);
            if (r > l)
            {
                using (GraphicsPath p = RoundRect(new RectangleF(l, bar.Y, Math.Max(2, r - l), bar.Height), 3))
                using (LinearGradientBrush b = new LinearGradientBrush(bar, Accent2, Accent1, 0f))
                    g.FillPath(b, p);
            }
        }
        else if (frac > 0)
        {
            using (GraphicsPath p = RoundRect(new RectangleF(bar.X, bar.Y, Math.Max(4, (float)(bar.Width * frac)), bar.Height), 3))
            using (LinearGradientBrush b = new LinearGradientBrush(bar, Accent2, Accent1, 0f))
                g.FillPath(b, p);
        }

        string line = "";
        if (preRate != "" && !wrap) line += "速度 " + preRate + "/秒   ";
        if (preStarted != DateTime.MinValue && !wrap)
        {
            TimeSpan el = (preRunning ? DateTime.Now : preStarted) - preStarted;
            if (preRunning) line += "已用 " + (((int)el.TotalMinutes) > 0 ? ((int)el.TotalMinutes) + " 分 " + (el.Seconds) + " 秒" : el.Seconds + " 秒");
        }
        if (scan)
        {
            TimeSpan el = DateTime.Now - preStarted;
            line = "正在编译着色器 · 已用 " + (((int)el.TotalMinutes) > 0 ? ((int)el.TotalMinutes) + " 分 " + el.Seconds + " 秒" : el.Seconds + " 秒")
                + " · 编完就进游戏，管线在游戏里慢慢补";
            if (preTail != "") line += " · " + preTail;
        }
        else if (wrap)
        {
            TimeSpan el = DateTime.Now - preStarted;
            long idle = preLast == DateTime.MinValue ? -1 : (long)(DateTime.Now - preLast).TotalSeconds;
            line = "管线全编完了，正在写缓存收尾 · 已用 " + ((int)el.TotalMinutes) + " 分 " + el.Seconds + " 秒"
                + (idle >= 0 ? " · 最后一条进度 " + idle + " 秒前" : "")
                + " · 关掉启动器也不影响，已编的都留着";
            if (preTail != "") line += " · " + preTail;
        }
        else
        {
            if (preRunning && preEta != "") line += "   ·   剩下约 " + preEta;
            if (preFinished) line = preFromGame
                ? "着色器已编完，正在进入游戏；管线会在游戏里按需补，卡一下是正常的。"
                : "已完成：这些管线下次进游戏直接命中，不用再编一遍。";
            if (preTail != "" && !preFinished) line += "   ·   " + preTail;
        }
        using (Font f2 = UI(8f))
        using (SolidBrush b = new SolidBrush(Color.FromArgb(150, 142, 180)))
            g.DrawString(line, f2, b, rc.X + 14, rc.Y + 50);
    }

    private void DrawRow(Graphics g, int i)
    {
        Rectangle rc = rowRects[i];
        bool sel = (i == selected);
        bool hot = (i == hover);

        // 卡片：黑夜版是白玻璃，日光版是浅紫白卡 + 淡紫描边；选中只加一点紫，不做大紫块
        using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 14))
        {
            if (sel)
            {
                if (lightMode)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(238, 231, 253)))
                        g.FillPath(b, p);
                }
                else
                {
                    using (LinearGradientBrush b = new LinearGradientBrush(rc,
                        Color.FromArgb(248, 255, 255, 255), Color.FromArgb(224, 238, 232, 255), 90f))
                        g.FillPath(b, p);
                }
            }
            else if (hot)
            {
                using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(255, 244, 240, 252) : Color.FromArgb(44, 255, 255, 255)))
                    g.FillPath(b, p);
            }
            else
            {
                using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(255, 250, 248, 254) : Color.FromArgb(20, 255, 255, 255)))
                    g.FillPath(b, p);
            }
            using (Pen pen = new Pen(lightMode ? (sel ? Color.FromArgb(170, 139, 92, 246) : Color.FromArgb(150, 172, 162, 200)) : (sel ? Color.FromArgb(150, 139, 92, 246) : GB(58)), sel && lightMode ? 1.4f : 1f))
                g.DrawPath(pen, p);
        }

        // 左边一个小方块：选中时紫底白星，其它是描边框
        Rectangle badge = new Rectangle(rc.X + 18, rc.Y + rc.Height / 2 - 13, 26, 26);
        using (GraphicsPath p = RoundRect(new RectangleF(badge.X, badge.Y, badge.Width, badge.Height), 8))
        {
            if (sel)
            {
                using (LinearGradientBrush b = new LinearGradientBrush(badge, Color.FromArgb(150, 108, 255), Color.FromArgb(104, 56, 222), 45f))
                    g.FillPath(b, p);
                using (SolidBrush b = new SolidBrush(Color.White))
                    g.FillPolygon(b, StarPoints(badge.X + 13, badge.Y + 13, 8, 5));
            }
            else
            {
                using (Pen pen = new Pen(GB(96), 1f)) g.DrawPath(pen, p);
                using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(132, 110, 180) : Color.FromArgb(190, 180, 232)))
                    g.FillPolygon(b, StarPoints(badge.X + 13, badge.Y + 13, 7.5f, 5));
            }
        }

        float tx = rc.X + 58;
        using (Font f1 = UI(12, FontStyle.Bold))
        using (SolidBrush b = new SolidBrush(sel ? (lightMode ? Color.FromArgb(38, 28, 62) : DeepInk) : Ink))
            g.DrawString(modes[i].Name, f1, b, tx, rc.Y + 13);
        using (Font f2 = UI(9.2f))
        using (SolidBrush b = new SolidBrush(sel ? (lightMode ? Color.FromArgb(88, 78, 116) : Color.FromArgb(92, 74, 140)) : Dim))
            g.DrawString(modes[i].Desc, f2, b, tx, rc.Y + 40);

        Rectangle sw = new Rectangle(rc.Right - 60, rc.Y + rc.Height / 2 - 12, 44, 24);
        using (GraphicsPath p = RoundRect(new RectangleF(sw.X, sw.Y, sw.Width, sw.Height), 12))
        {
            if (sel)
            {
                using (LinearGradientBrush b = new LinearGradientBrush(sw, Color.FromArgb(139, 92, 246), Color.FromArgb(104, 56, 222), 0f))
                    g.FillPath(b, p);
            }
            else
            {
                using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(255, 233, 227, 246) : Color.FromArgb(44, 255, 255, 255)))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(lightMode ? Color.FromArgb(140, 178, 168, 206) : GB(58), 1f))
                    g.DrawPath(pen, p);
            }
        }
        int knobX = sel ? sw.Right - 21 : sw.X + 3;
        using (SolidBrush b = new SolidBrush(sel ? Color.White : (lightMode ? Color.FromArgb(226, 218, 244) : Color.FromArgb(190, 180, 232))))
            g.FillEllipse(b, knobX, sw.Y + 3, 18, 18);
    }

    // 4.4.4：首页状态区下面的小终端。只读、6 行，读启动器日志尾，
    // 1 秒缓存一次，避免每次重绘都去碰文件。
    private string homeLogCache = "";
    private DateTime homeLogStamp = DateTime.MinValue;

    private string HomeLogTail(int n)
    {
        if ((DateTime.Now - homeLogStamp).TotalMilliseconds < 900) return homeLogCache;
        homeLogStamp = DateTime.Now;
        try
        {
            if (logFile != "" && File.Exists(logFile))
            {
                string[] all = File.ReadAllLines(logFile);
                int s = Math.Max(0, all.Length - n);
                StringBuilder sb = new StringBuilder();
                for (int i = s; i < all.Length; i++)
                {
                    string t = all[i];
                    if (t != null && t.Length > 96) t = t.Substring(0, 96) + "…";
                    sb.AppendLine(t);
                }
                homeLogCache = sb.ToString().TrimEnd();
            }
        }
        catch { }
        return homeLogCache;
    }

    private void DrawHomeTerminal(Graphics g, int top)
    {
        int left = CX, right = W - 40;
        if (right - left < 300) return;
        int h = 108;
        if (top + h > H - 130) h = Math.Max(70, H - 130 - top);
        using (GraphicsPath p = RoundRect(new RectangleF(left, top, right - left, h), 12))
        {
            using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(216, 210, 222, 236) : Color.FromArgb(120, 14, 10, 28)))
                g.FillPath(b, p);
            using (Pen pen = new Pen(Color.FromArgb(lightMode ? 40 : 44, 255, 255, 255), 1f))
                g.DrawPath(pen, p);
        }
        using (Font fh = UI(8.2f, FontStyle.Bold))
        using (SolidBrush bh = new SolidBrush(lightMode ? Color.FromArgb(130, 96, 84, 130) : Color.FromArgb(140, 176, 164, 220)))
            g.DrawString("运行日志", fh, bh, left + 14, top + 7);
        string txt = HomeLogTail(6);
        if (txt == "") txt = "等待日志…（启动一次游戏后这里有东西）";
        using (Font ft = new Font("Consolas", 8.2f))
        using (SolidBrush bt = new SolidBrush(lightMode ? Color.FromArgb(220, 52, 44, 72) : Color.FromArgb(206, 198, 214, 236)))
            g.DrawString(txt, ft, bt, new RectangleF(left + 14, top + 25, right - left - 28, h - 32));
    }

    private void DrawStartButton(Graphics g)
    {
        Rectangle rc = btnStart;
        bool running = GameRunning();
        using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 16))
        {
            if (running)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(58, 46, 92))) g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(96, 255, 255, 255), 1f)) g.DrawPath(pen, p);
            }
            else
            {
                // 启动键直接用白底紫字：整页最亮的一块
                using (LinearGradientBrush b = new LinearGradientBrush(rc,
                    Color.FromArgb(255, 255, 255), Color.FromArgb(232, 222, 255), 90f))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(Color.FromArgb(150, 139, 92, 246), 1.2f)) g.DrawPath(pen, p);
            }
        }
        string label = running
            ? (preRunning ? (preFromGame ? "游戏启动中…（正在预热）" : "预编译中…（编完再开游戏）") : "游戏运行中…")
            : "启动游戏  ▶";
        using (Font f = UI(15, FontStyle.Bold))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            using (SolidBrush b = new SolidBrush(running ? Color.FromArgb(170, 160, 210) : DeepInk))
                g.DrawString(label, f, b, rc, sf);
        }
        if (!running)
        {
            using (SolidBrush b = new SolidBrush(RStarPurple))
                g.FillPolygon(b, StarPoints(rc.X + 30, rc.Y + rc.Height / 2f, 9, 5));
            using (SolidBrush b = new SolidBrush(Color.FromArgb(120, 100, 200)))
                g.FillPolygon(b, StarPoints(rc.Right - 30, rc.Y + rc.Height / 2f, 9, 5));
        }
    }

    // 启动按钮上面的两个小按钮：“强制结束”（卡死时用）和“结束并重启”（按当前设置重开）
    private void DrawKillButton(Graphics g)
    {
        if (lightMode)
        {
            DrawSmallButton(g, btnKill, "强制结束", killHover, Color.FromArgb(252, 251, 253), Color.FromArgb(243, 240, 248));
            DrawSmallButton(g, btnRestart, "结束并重启", restartHover, Color.FromArgb(252, 251, 253), Color.FromArgb(243, 240, 248));
        }
        else
        {
            DrawSmallButton(g, btnKill, "强制结束", killHover, Color.FromArgb(74, 34, 58), Color.FromArgb(150, 46, 86));
            DrawSmallButton(g, btnRestart, "结束并重启", restartHover, Color.FromArgb(54, 40, 104), Color.FromArgb(96, 72, 180));
        }
    }

    // 左下角：清空缓存（着色器 + 管线，一删就得重编）和重新翻译着色器（和进游戏同一套参数）
    private void DrawCacheButtons(Graphics g)
    {
        bool busy = preRunning || GameRunning();
        if (lightMode)
        {
            DrawSmallButton(g, btnClearCache, busy ? "缓存占用中" : "清理全部缓存", clearHover && !busy,
                Color.FromArgb(252, 251, 253), Color.FromArgb(243, 240, 248));
            DrawSmallButton(g, btnReloadShaders, preRunning ? (preFromGame ? "预热中…" : "正在重新翻译…") : "重新翻译着色器", reloadHover && !preRunning,
                Color.FromArgb(252, 251, 253), Color.FromArgb(243, 240, 248));
        }
        else
        {
            DrawSmallButton(g, btnClearCache, busy ? "缓存占用中" : "清理全部缓存", clearHover && !busy,
                Color.FromArgb(58, 36, 62), Color.FromArgb(150, 52, 96));
            DrawSmallButton(g, btnReloadShaders, preRunning ? (preFromGame ? "预热中…" : "正在重新翻译…") : "重新翻译着色器", reloadHover && !preRunning,
                Color.FromArgb(46, 38, 82), Color.FromArgb(92, 64, 170));
        }
        DrawRescueButton(g);
    }

    private int GameVictoryPid()
    {
        try
        {
            // 不同包/不同启动方式，进程名可能是 victory，也可能是 game_scarlett_master。
            foreach (string name in new string[] { "victory", "game_scarlett_master" })
            {
                foreach (Process q in Process.GetProcessesByName(name))
                {
                    try
                    {
                        string t = q.MainWindowTitle;
                        if (q.MainWindowHandle != IntPtr.Zero
                            || (t != null && (t.Contains("Americas") || t.Contains("VIctory") || t.Contains("GTA"))))
                            return q.Id;
                    }
                    catch { }
                    finally { q.Dispose(); }
                }
            }
        }
        catch { }
        return 0;
    }

    private void OpenTipWindow()
    {
        string[] names = new string[] { "打赏码.png", "赞赏码.png", "收款码.png", "donate.png" };
        string img = "";
        foreach (string n in names)
        {
            string p = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), n);
            if (File.Exists(p)) { img = p; break; }
        }
        Form f = new Form();
        f.Text = "打赏作者";
        f.StartPosition = FormStartPosition.CenterParent;
        f.FormBorderStyle = FormBorderStyle.FixedDialog;
        f.MaximizeBox = false;
        f.MinimizeBox = false;
        f.ClientSize = new Size(430, img == "" ? 300 : 500);
        f.BackColor = lightMode ? Color.FromArgb(249, 246, 255) : Color.FromArgb(22, 14, 38);
        f.ForeColor = Ink;
        Label title = MakeLabel("请作者喝杯奶茶", 24, 18, 360, 28, true, 12f, Ink);
        f.Controls.Add(title);
        Label sub = MakeLabel("球球请熬夜肝代码的高中畜喝一杯奶茶吧", 24, 46, 382, 26, false, 9.2f, Dim);
        f.Controls.Add(sub);

        Image shown = null;
        if (img != "")
        {
            PictureBox pb = new PictureBox();
            pb.Location = new Point(65, 92);
            pb.Size = new Size(300, 300);
            pb.SizeMode = PictureBoxSizeMode.Zoom;
            pb.BackColor = lightMode ? Color.White : Color.FromArgb(38, 28, 58);
            try { shown = Image.FromFile(img); pb.Image = shown; } catch { }
            f.Controls.Add(pb);
            f.Controls.Add(MakeLabel("微信扫码", 24, 400, 382, 20, false, 8.4f, Dim));
        }
        else
        {
            Label tip = MakeLabel("还没有收款码。\r\n把微信收款码保存成“打赏码.png”，\r\n放在启动器 exe 旁边，再点这里就会显示。", 24, 94, 380, 100, false, 9.2f, Ink);
            f.Controls.Add(tip);
            Button openDir = MakeBtn("打开启动器目录", 24, 205, 160, 34, 1);
            openDir.Click += delegate { try { Process.Start("explorer.exe", Path.GetDirectoryName(Application.ExecutablePath)); } catch { } };
            f.Controls.Add(openDir);
        }
        Label freeNote = MakeLabel("完全免费 · 只有打赏，没有付费版 · 严禁倒卖", 20, img == "" ? 250 : 470, 390, 20, true, 8.4f, Color.FromArgb(200, 96, 70));
        freeNote.TextAlign = ContentAlignment.MiddleCenter;
        f.Controls.Add(freeNote);
        Button close = MakeBtn("关闭", 314, img == "" ? 205 : 430, 92, 34, 1);
        close.Click += delegate { f.Close(); };
        f.Controls.Add(close);
        f.FormClosed += delegate { if (shown != null) shown.Dispose(); };
        f.ShowDialog(this);
    }

    private string TrainerDir()
    {
        return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "tools", "gta6master");
    }

    private bool TrainerReady()
    {
        string dir = TrainerDir();
        return File.Exists(Path.Combine(dir, "gta6master.exe"))
            && File.Exists(Path.Combine(dir, "gta6master.dll"));
    }

    // 返回空串=注入成功；否则是给用户看的失败原因
    private string TrainerAttach(int pid)
    {
        string dir = TrainerDir();
        string cli = Path.Combine(dir, "gta6master-cli.exe");
        if (!File.Exists(cli) || !File.Exists(Path.Combine(dir, "gta6master.dll")))
            return "缺 tools\\gta6master（重新解压完整包）";
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(cli, "attach " + pid);
            psi.WorkingDirectory = dir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            Process p = Process.Start(psi);
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(); } catch { }
                return "注入超时";
            }
            string said = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            if (p.ExitCode == 0) return "";
            return said.Trim() == "" ? ("退出码 " + p.ExitCode) : said.Trim();
        }
        catch (Exception ex) { return ex.Message; }
    }

    private void OpenTrainerGui()
    {
        string dir = TrainerDir();
        string gui = Path.Combine(dir, "gta6master.exe");
        if (!File.Exists(gui))
        {
            status = "修改器没打包：缺 tools\\gta6master";
            Log("修改器缺失：" + dir);
            Invalidate();
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(gui) { WorkingDirectory = dir, UseShellExecute = true });
            status = "修改器加载器已打开：选中 Americas 窗口点「注入 DLL」，回游戏按 F8";
            Log("打开修改器加载器：" + gui);
        }
        catch (Exception ex)
        {
            status = "修改器打不开：" + ex.Message;
            Log("修改器打不开：" + ex.Message);
        }
        Invalidate();
    }

    // 进游戏后自动注入，不用再手动开加载器；失败就留日志，点首页“修改器”可手动兜底
    private void AutoAttachTrainer(int pid)
    {
        if (pid <= 0 || !File.Exists(Path.Combine(TrainerDir(), "gta6master-cli.exe"))) return;
        EnsureTrainerLua();
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                // 等游戏窗口/脚本线程起来，太早注入会报 Native 未就绪
                Thread.Sleep(5000);
                string err = TrainerAttach(pid);
                if (err != "")
                {
                    Thread.Sleep(3000);
                    if (GameVictoryPid() > 0) err = TrainerAttach(pid);
                }
                string msg = err == "" ? "修改器已自动注入，游戏内按 F8 打开" : "修改器自动注入失败：" + err;
                if (err == "") trainerPid = pid;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        status = msg;
                        Log(msg);
                        Invalidate();
                    }));
                }
                catch { }
            }
            catch (Exception ex) { Log("修改器自动注入异常：" + ex.Message); }
        });
    }

    private void OpenTrainer()
    {
        string dir = TrainerDir();
        string gui = Path.Combine(dir, "gta6master.exe");
        if (!TrainerReady())
        {
            status = "修改器没打包：缺 tools\\gta6master（重新解压完整包）";
            Log("修改器缺失：" + dir);
            Invalidate();
            return;
        }
        int pid = GameVictoryPid();
        if (pid <= 0 && lastGamePid > 0)
        {
            try { if (!Process.GetProcessById(lastGamePid).HasExited) pid = lastGamePid; } catch { }
        }
        if (pid > 0)
        {
            EnsureTrainerLua();
            status = "正在注入修改器…";
            Log("修改器 attach " + pid + "（GTAVI Master）");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = TrainerAttach(pid);
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (err == "")
                        {
                            trainerPid = pid;
                            status = "修改器已注入（PID " + pid + "），游戏内按 F8 打开";
                            Log(status);
                        }
                        else
                        {
                            status = "修改器注入失败：" + err + "；已打开加载器，可手动注入";
                            Log(status);
                            OpenTrainerGui();
                        }
                        Invalidate();
                    }));
                }
                catch { }
            });
        }
        else
        {
            OpenTrainerGui();
        }
        Invalidate();
    }

    // 4.3.24 单独的“救命档”：1080P + 纹理 1/4，并关掉着色器库的文件映射。
    // 对应日志里的 0x887A0006 设备挂起：不是画质问题，是驱动/映射把设备挂死，
    // 所以这一档不追求好看，只求能进游戏、能存上档。
    private void DrawRescueButton(Graphics g)
    {
        Color normal, hot;
        string label;
        if (lightMode)
        {
            normal = rescueOn ? Color.FromArgb(255, 232, 235) : Color.FromArgb(252, 251, 253);
            hot = rescueOn ? Color.FromArgb(255, 214, 220) : Color.FromArgb(243, 240, 248);
        }
        else
        {
            normal = rescueOn ? Color.FromArgb(104, 42, 52) : Color.FromArgb(52, 38, 74);
            hot = rescueOn ? Color.FromArgb(154, 58, 72) : Color.FromArgb(94, 66, 168);
        }
        label = rescueOn ? "● 救命档 960×540" : "○ 救命兼容档";
        DrawSmallButton(g, btnRescue, label, rescueHover, normal, hot);
    }

    private void ToggleRescue()
    {
        SetRescue(!rescueOn, true);
    }

    private void SetRescue(bool on, bool say)
    {
        Dictionary<string, string> set = new Dictionary<string, string>();
        List<string> remove = new List<string>();
        if (on)
        {
            // 4.3.27：老引擎这一档沿用 4.3.21 的 960×540（引擎不认 TEXTURE_QUALITY）。
            // 显存预算/按需加载只在启动时用环境变量压，不写进设置文件，
            // 免得关掉救命档时把挡位里原来的 10GB 预算一并删掉。
            set["VICTORY_DISPLAY_MODE"] = RescueMode;
            set["VICTORY_LIBRARY_MAP"] = "0";
            if (DarnerEngine) set["VICTORY_TEXTURE_QUALITY"] = "low";
        }
        else
        {
            remove.Add("VICTORY_DISPLAY_MODE");
            remove.Add("VICTORY_LIBRARY_MAP");
            if (DarnerEngine) set["VICTORY_TEXTURE_QUALITY"] = "full";
        }
        try
        {
            ApplySettings(set, remove, true);
            rescueOn = on;
            // 老引擎（2026.12.01）没有 TEXTURE_QUALITY，救命档靠启动器目录下的 rescue.flag 认
            if (!DarnerEngine)
            {
                try
                {
                    string fp = RescueFlagPath();
                    if (fp != "")
                    {
                        if (on) File.WriteAllText(fp, "1", new UTF8Encoding(false));
                        else if (File.Exists(fp)) File.Delete(fp);
                    }
                }
                catch { }
            }
            Log(on
                ? "救命兼容档已开：DISPLAY_MODE=" + RescueMode + "，VRAM 6144MB，LIBRARY_MAP=0（针对 0x887A0006 设备挂起）"
                : "救命兼容档已关：移除 " + RescueMode + " / 低纹理 / 库映射关闭项");
            if (say)
                status = on
                    ? "救命兼容档已开：960×540 + 6GB 显存预算 + 关闭着色器库文件映射，下次启动生效"
                    : "救命兼容档已关：恢复正常分辨率与着色器文件映射";
        }
        catch (Exception ex)
        {
            if (say) status = "救命档写入失败：" + ex.Message;
            Log("救命档写入失败：" + ex.Message);
        }
        Invalidate();
    }

    private void DrawSmallButton(Graphics g, Rectangle rc, string text, bool hover, Color normal, Color hot)
    {
        using (GraphicsPath p = RoundRect(new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 14))
        {
            using (SolidBrush b = new SolidBrush(hover ? hot : normal)) g.FillPath(b, p);
            using (Pen pen = new Pen(lightMode ? Color.FromArgb(172, 166, 192) : GB(80), 1f)) g.DrawPath(pen, p);
        }
        using (Font f = UI(10.5f, FontStyle.Bold))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            using (SolidBrush b = new SolidBrush(lightMode ? DeepInk : Color.FromArgb(242, 238, 255)))
                g.DrawString(text, f, b, rc, sf);
        }
    }

    // 玻璃卡片是半透明子控件，父窗一块块刷会闪：让整个窗口交给 DWM 合成（WS_EX_COMPOSITED），
    // 子控件和玻璃一起一次性画完，翻页/滚轮/鼠标划过都不会再闪。
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x02000000;
            return cp;
        }
    }

     // ================= 鼠标 =================
     protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Screen s = Screen.FromPoint(Cursor.Position);
        Rectangle wa = s.WorkingArea;
        if (wa.Width < Width + 20 || wa.Height < Height + 20) wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
    }

    // 4.3.29：游戏窗口顶部品牌条。游戏那条标题栏是引擎自己画的（里面有 fps），
    // 改窗口标题会被引擎每帧写回去、还会跟 fps 数字打架，所以单独贴一条不吃鼠标的
    // 细带在它下面：左边启动器名+版本，右边免费声明。全屏独占模式下系统不给叠窗口，
    // 只有窗口化 / 无边框窗口才看得到。
    private BrandBar brandBar;
    private System.Windows.Forms.Timer brandTimer;

    // 4.3.32：引擎要在游戏窗口挂英文键盘（VICTORY_IME_ENGLISH=1），前提是系统里装了
    // en-US（00000409）。没装它只在日志里 WARN 一句 “en-US keyboard layout unavailable”，
    // 中文输入法继续吃按键 —— 表现就是「游戏里打不了英文 / 按键被吞」。
    // 这里只写用户级 HKCU\Keyboard Layout\Preload，不需要管理员。
    private void EnsureUsKeyboardLayout()
    {
        try
        {
            Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Keyboard Layout\Preload", true);
            if (k == null) return;
            try
            {
                bool has = false;
                int idx = 1;
                foreach (string n in k.GetValueNames())
                {
                    object v = k.GetValue(n);
                    if (v != null && v.ToString() == "00000409") has = true;
                    int i;
                    if (int.TryParse(n, out i) && i >= idx) idx = i + 1;
                }
                if (!has)
                {
                    k.SetValue(idx.ToString(), "00000409", Microsoft.Win32.RegistryValueKind.String);
                    Log("系统没有 en-US 键盘布局，已自动补一条（用户级），引擎才能在游戏窗口挂英文键盘");
                    Win.BroadcastSettings();
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        status = "已自动补装 en-US 英文键盘布局（游戏里按键才不会被输入法吃掉）";
                        Invalidate();
                    }));
                }
                Win.PreloadKlid();
            }
            finally { k.Close(); }
        }
        catch (Exception ex) { Log("补英文键盘布局失败：" + ex.Message); }
    }

    private void StartBrandWatch()
    {
        if (!BrandBarEnabled) return;
        if (brandTimer != null) { brandTimer.Stop(); brandTimer.Dispose(); }
        brandTimer = new System.Windows.Forms.Timer();
        // 60ms：位置只在真的变了才 SetBounds，标题只在变了才重绘，开销够小；
        // 250ms 时拖窗口能明显看到条子落在后面。
        brandTimer.Interval = 60;
        brandTimer.Tick += delegate { SyncBrandBar(); };
        brandTimer.Start();
    }

    private IntPtr FindGameHwnd()
    {
        try
        {
            foreach (string n in new string[] { "game_scarlett_master", "victory" })
            {
                Process[] ps = Process.GetProcessesByName(n);
                foreach (Process p in ps)
                {
                    IntPtr h = Win.Find(p.Id);
                    if (h != IntPtr.Zero) return h;
                }
            }
        }
        catch { }
        return IntPtr.Zero;
    }

    private IntPtr brandHwndCache = IntPtr.Zero;

    private void SyncBrandBar()
    {
        // 缓存 hwnd：60ms 一次还去枚举进程太浪费；窗口关了就重新找
        IntPtr hwnd = brandHwndCache;
        if (hwnd == IntPtr.Zero || !Win.IsWindow(hwnd))
        {
            hwnd = FindGameHwnd();
            brandHwndCache = hwnd;
        }
        if (hwnd == IntPtr.Zero || !Win.Visible(hwnd))
        {
            if (brandBar != null && !brandBar.IsDisposed && brandBar.Visible) brandBar.Hide();
            return;
        }
        int wx, wy, ww, wh;
        if (!Win.FrameBounds(hwnd, out wx, out wy, out ww, out wh)) return;
        if (ww < 480) { if (brandBar != null && !brandBar.IsDisposed) brandBar.Hide(); return; }
        // 拖动/缩放游戏的瞬间坐标偶尔会是 0 或越界，别把条甩到屏幕外
        Rectangle vs = SystemInformation.VirtualScreen;
        if (wx < vs.Left - 200 || wy < vs.Top - 200 || wx > vs.Right + 200 || wy > vs.Bottom + 200) return;
        if (brandBar == null || brandBar.IsDisposed)
        {
            brandBar = new BrandBar(ProductVersionText);
        }
        // 右边留 176px：系统标题栏的「— □ ×」在那里，盖住就点不到
        int nw = Math.Max(600, ww - 176);
        // 正在拖标题栏：先躲开。条子紧贴在鼠标下面会让 Windows 的拖动循环不断被打断
        // （表现就是拖一下窗口直接飞到底部/别处），松手后再对齐。
        try
        {
            bool lbtn = (Win.GetAsyncKeyState(1) & 0x8000) != 0;
            Point cp = Cursor.Position;
            if (lbtn && cp.Y >= wy && cp.Y <= wy + 40 && cp.X >= wx && cp.X <= wx + nw + 176)
            {
                if (brandBar.Visible) brandBar.Hide();
                return;
            }
        }
        catch { }
        if (brandBar.Left != wx || brandBar.Top != wy || brandBar.Width != nw || !brandBar.Visible)
        {
            brandBar.SetBounds(wx, wy, nw, 32);
            if (!brandBar.Visible) brandBar.Show();
            Win.MakeClickThrough(brandBar.Handle);
        }
        // 只在标题真的变了才重画：每 250ms 无条件重绘会让 DWM 一直合成这个窗口，
        // 全屏游戏被迫走合成路径，帧率会塌。
        brandBar.SetGameText(Win.TextSafe(hwnd));
    }

    private const string ProductVersionText = "V4.4";
    // 游戏窗口顶部品牌条总开关。4.3.33 查到当时 1fps 是软件光追（VICTORY_MENU_RT=software）
    // 触发的内存守护导致的，跟这条无关。
    // 4.4.4：用户要求整条关掉（压在主界面/游戏上碍事），这里默认 false，不再创建那条悬浮条。
    private const bool BrandBarEnabled = false;

    // 不吃鼠标的品牌条（WS_EX_TRANSPARENT + TOOLWINDOW：点得到下面的游戏，alt-tab 里不出现）
    private sealed class BrandBar : Form
    {
        private readonly string ver;
        private string gameText = "";
        public BrandBar(string v)
        {
            ver = v;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(58, 20, 102);
            Height = 32;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        public void SetGameText(string t)
        {
            t = t == null ? "" : t.Trim();
            if (t == gameText) return;
            gameText = t;
            try { Invalidate(); } catch { }
        }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80 | 0x20;   // TOOLWINDOW（不进 alt-tab）+ TRANSPARENT（鼠标穿透，标题栏照样能拖）
                return cp;
            }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Win.MakeClickThrough(Handle);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            int W = ClientSize.Width;
            using (SolidBrush bg = new SolidBrush(BackColor)) g.FillRectangle(bg, 0, 0, W, ClientSize.Height);
            try { PaintContent(g, W); }
            catch { }
        }

        private void PaintContent(Graphics g, int W)
        {
            using (Pen line = new Pen(Color.FromArgb(66, 150, 110, 230), 1f))
                g.DrawLine(line, 0, ClientSize.Height - 1, W, ClientSize.Height - 1);
            using (SolidBrush dot = new SolidBrush(Color.FromArgb(200, 160, 120, 255)))
                g.FillEllipse(dot, 6, 12, 6, 6);

            // 左边：原来这里写"小寞启动器 4.4 |"，压在主界面顶部拖拽区上，按用户要求去掉，
            // 只留右侧的游戏名 / fps / 免责声明。
            float x = 18;

            // 从游戏标题里拆出 fps / 延迟，剩下的当游戏名
            string fps = "", ms = "", rest = gameText;
            try
            {
                System.Text.RegularExpressions.Match m1 = System.Text.RegularExpressions.Regex.Match(rest, @"([\d.]+)\s*fps", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m1.Success) { fps = m1.Groups[1].Value; rest = rest.Replace(m1.Value, ""); }
                System.Text.RegularExpressions.Match m2 = System.Text.RegularExpressions.Regex.Match(rest, @"([\d.]+)\s*ms/(frame|f)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m2.Success) { ms = m2.Groups[1].Value; rest = rest.Replace(m2.Value, ""); }
                System.Text.RegularExpressions.Match m3 = System.Text.RegularExpressions.Regex.Match(rest, @"[\d.]+\s*draws/frame", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m3.Success) rest = rest.Replace(m3.Value, "");
                rest = rest.Replace("  ", " ").Trim(' ', '|', '-', '·');
            }
            catch { }

            // 中间：游戏名（Americas · VIctory-NVIDIA）
            using (Font ft = new Font("Microsoft YaHei UI", 8.8f))
            using (SolidBrush bt = new SolidBrush(Color.FromArgb(206, 190, 172, 238)))
            {
                string gname = rest.Length > 42 ? rest.Substring(0, 42) + "…" : rest;
                g.DrawString(gname, ft, bt, x + 4, 9);
            }

            // 右边：fps / 延迟贴最右，声明排在它左边（无条件绘制，避免尺寸还没更新时整段不画）
            float rightEdge = Width - 10;
            if (fps != "" || ms != "")
            {
                string ftext = (fps == "" ? "" : fps + " fps") + (ms == "" ? "" : "   " + ms + " ms");
                using (Font ff = new Font("Consolas", 9.6f, FontStyle.Bold))
                using (SolidBrush bf = new SolidBrush(Color.FromArgb(255, 255, 186, 120)))
                {
                    SizeF sf = g.MeasureString(ftext, ff);
                    rightEdge -= sf.Width;
                    g.DrawString(ftext, ff, bf, rightEdge, 8);
                    rightEdge -= 16;
                }
            }
            string note = "完全免费 · 只有打赏，没有付费版 · 严禁倒卖牟利";
            using (Font fn = new Font("Microsoft YaHei UI", 7.8f, FontStyle.Bold))
            using (SolidBrush bn = new SolidBrush(Color.FromArgb(252, 148, 180)))
            {
                SizeF sn = g.MeasureString(note, fn);
                rightEdge -= sn.Width;
                if (rightEdge > x + 40) g.DrawString(note, fn, bn, rightEdge, 10);
            }
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        BeginInvoke(new MethodInvoker(delegate
        {
            DetectHardware();
            ComputePlan();
            StartBrandWatch();
            if (selected == 7) status = "已选择：【AI推荐启动】 " + planShort + " 插帧";
            Invalidate();
        }));
        // 编译到一半被强制结束会留下成千上万个 .tmp 碎片（cpu-mirrors 最明显）。
        // 启动器打开时在后台扫掉，不阻塞界面，也不碰正在用的有效缓存。
        ThreadPool.QueueUserWorkItem(delegate
        {
            long freed = SweepCacheTemp();
            if (freed > 0)
            {
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        status = "已自动清理编译残留 " + (freed / (1024.0 * 1024.0)).ToString("0.0") + " MB";
                        Invalidate();
                    }));
                }
                catch { }
            }
        });
        if (!GameReady())
        {
            BeginInvoke(new MethodInvoker(delegate { PickGameDir(); }));
        }
    }

    // 无边框窗口要自己给出拉伸热区：右/下/右下 8 像素。
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    // 修改器菜单原生只认 Insert；这里把 F8 映射成 Insert，只在游戏窗口是前台时发。
    private const int HotkeyF8 = 0x4D38;
    private const int WM_HOTKEY = 0x0312;
    private const byte VK_F8 = 0x77;
    private const byte VK_INSERT = 0x2D;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // MOD_NOREPEAT 防止按住 F8 连续发 Insert
        if (!RegisterHotKey(Handle, HotkeyF8, 0x4000, VK_F8))
            Log("F8 热键注册失败（可能被别的程序占用）");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try { UnregisterHotKey(Handle, HotkeyF8); } catch { }
        base.OnFormClosed(e);
    }

    private void SendInsertToGame()
    {
        int pid = 0;
        if (lastGamePid > 0)
        {
            try { if (!Process.GetProcessById(lastGamePid).HasExited) pid = lastGamePid; } catch { }
        }
        if (pid <= 0) pid = GameVictoryPid();
        if (pid <= 0)
        {
            Log("F8：没找到游戏进程");
            return;
        }

        IntPtr hwnd = IntPtr.Zero;
        try { hwnd = Process.GetProcessById(pid).MainWindowHandle; } catch { }
        if (hwnd == IntPtr.Zero)
        {
            Log("F8：游戏进程 " + pid + " 没有主窗口");
            return;
        }

        uint fgPid = 0;
        IntPtr fg = GetForegroundWindow();
        if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fgPid);
        if (fgPid != (uint)pid)
        {
            // 用户在聊天窗口/启动器里按 F8 时，先把游戏拉到前台再发 Insert
            Log("F8：游戏不在前台，切换到 PID " + pid);
            Win.BringToFront(hwnd);
            Thread.Sleep(180);
            fg = GetForegroundWindow();
            fgPid = 0;
            if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fgPid);
            if (fgPid != (uint)pid)
            {
                Log("F8：没能把游戏切到前台，先点一下游戏画面再按");
                return;
            }
        }

        bool menuWasVisible = Win.FindTrainerOverlay(pid, hwnd) != IntPtr.Zero;
        keybd_event(VK_INSERT, 0, 0, UIntPtr.Zero);
        Thread.Sleep(35);
        keybd_event(VK_INSERT, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        if (!menuWasVisible)
        {
            // 菜单刚打开时把焦点交给修改器窗口，否则游戏还在收鼠标，视角会跟着转
            Thread.Sleep(120);
            bool focused = Win.FocusTrainerOverlay(pid, hwnd);
            Log(focused ? "F8 菜单已切到前台" : "F8 菜单窗口没找到，视角可能仍跟鼠标");
        }
        Log("F8→Insert 已转发（游戏 PID " + pid + "）");
    }

    // 滚轮统一入口：只有光标在自定义画质的滚动区里才滚列表，返回 true 表示吃掉了
    // 不检查光标位置：给页面上的 ▲▼ 按钮用
    private void ScrollCusDirect(int lines)
    {
        cusOffsetTarget = Math.Max(0, Math.Min(cusMaxOffset, cusOffsetTarget - lines * 62));
        StartCusAnim();
    }

    private bool ScrollCusBy(int lines)
    {
        if (pnlCustom == null || !pnlCustom.Visible || cusView == null || cusView.IsDisposed) return false;
        Rectangle rc;
        try { rc = cusView.RectangleToScreen(cusView.ClientRectangle); } catch { return false; }
        if (!rc.Contains(Cursor.Position)) return false;
        cusOffsetTarget = Math.Max(0, Math.Min(cusMaxOffset, cusOffsetTarget - lines * 62));
        StartCusAnim();

        return true;
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x0084;
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyF8)
        {
            SendInsertToGame();
            return;
        }
        if (m.Msg == 0x020A)
        {
            int delta = (short)(((long)m.WParam.ToInt64()) >> 16);
            if (ScrollCusBy(delta / 120)) return;
        }
        if (m.Msg == WM_NCHITTEST)
        {
            base.WndProc(ref m);
            long lp = (long)m.LParam;
            int sx = (int)(lp & 0xFFFF); if (sx >= 0x8000) sx -= 0x10000;
            int sy = (int)((lp >> 16) & 0xFFFF); if (sy >= 0x8000) sy -= 0x10000;
            Point p = PointToClient(new Point(sx, sy));
            int edge = 9;
            bool right = p.X >= ClientSize.Width - edge && p.X <= ClientSize.Width + edge;
            bool bottom = p.Y >= ClientSize.Height - edge && p.Y <= ClientSize.Height + edge;
            if (right && bottom) { m.Result = (IntPtr)17; return; }
            if (right) { m.Result = (IntPtr)11; return; }
            if (bottom) { m.Result = (IntPtr)15; return; }
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (ClientSize.Width < 800 || ClientSize.Height < 460) return;
        W = ClientSize.Width;
        H = ClientSize.Height;
        CW = W - CX - 48;
        CH = H - CY - 70;
        RebuildRects();
        if (pnlSettings != null)
        {
            pnlSettings.Location = new Point(CX, CY);
            pnlSettings.Size = new Size(CW, CH);
            RelayoutSettings();
        }
        if (pnlVideo != null)
        {
            pnlVideo.Location = new Point(CX, CY);
            pnlVideo.Size = new Size(CW, CH);
        }
        if (pnlSaves != null)
        {
            pnlSaves.Location = new Point(CX, CY);
            pnlSaves.Size = new Size(CW, CH);
        }
        if (pnlCustom != null)
        {
            pnlCustom.Location = new Point(CX, CY);
            pnlCustom.Size = new Size(CW, CH);
            ResizeCustomPage();
        }
        if (pnlHomeTools != null)
        {
            pnlHomeTools.Location = new Point(CX, 320);
            pnlHomeTools.Size = new Size(CW, 84);
            int bw = (CW - 36) / 3;
            if (pnlHomeTools.Controls.Count == 3)
            {
                pnlHomeTools.Controls[0].Location = new Point(0, 2);
                pnlHomeTools.Controls[0].Size = new Size(bw, 80);
                pnlHomeTools.Controls[1].Location = new Point(bw + 18, 2);
                pnlHomeTools.Controls[1].Size = new Size(bw, 80);
                pnlHomeTools.Controls[2].Location = new Point((bw + 18) * 2, 2);
                pnlHomeTools.Controls[2].Size = new Size(bw, 80);
            }
        }
        using (GraphicsPath p = RoundRect(new RectangleF(0, 0, W, H), 16))
            Region = new Region(p);
        Invalidate();
    }

    private void ResizeCustomPage()
    {
        try
        {
            if (cusView == null || cusView.IsDisposed) return;
            int vw = Math.Max(420, CW - 18);
            int vh = Math.Max(220, CH - 132);
            cusView.Size = new Size(vw, vh);
            if (cusBody != null && !cusBody.IsDisposed)
                cusBody.Width = Math.Max(320, vw - 4);
            if (cusBar != null && !cusBar.IsDisposed)
            {
                cusBar.Height = Math.Max(40, vh);
                cusBar.Left = Math.Max(0, vw - 10);
            }
            // 卡片底板和每行底色也跟着窗口宽度走，缩到最小/放大都不会超出右边。
            int cardW = Math.Max(320, vw - 18);
            for (int i = 0; i < cusCards.Count; i++)
            {
                Rectangle rc = cusCards[i];
                cusCards[i] = new Rectangle(4, rc.Y, cardW, rc.Height);
            }
            for (int i = 0; i < cusRowBands.Count; i++)
            {
                Rectangle rb = cusRowBands[i];
                cusRowBands[i] = new Rectangle(rb.X, rb.Y, cardW - 8, rb.Height);
            }
            cusView.Invalidate();
            cusBody.Invalidate();
            cusMaxOffset = Math.Max(0, cusBody.Height - cusView.ClientSize.Height);
            if (cusOffset > cusMaxOffset) cusOffset = cusMaxOffset;
        }
        catch { }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging)
        {
            Location = new Point(Location.X + e.X - dragOffset.X, Location.Y + e.Y - dragOffset.Y);
            return;
        }
        int oldRow = hover, oldRail = railHover;
        hover = -1;
        railHover = -1;
        for (int i = 0; i < railIcons.Length; i++) if (railIcons[i].Contains(e.Location)) railHover = i;
        if (page == 0)
            for (int i = 0; i < rowRects.Length; i++) if (rowRects[i].Contains(e.Location)) hover = i;
        segHover = segInput.Contains(e.Location) ? (e.Location.X < segInput.X + segInput.Width / 2 ? 0 : 1) : -1;
        bool oldTopTip = topTipHover;
        topTipHover = btnTopTip.Contains(e.Location);
        if (oldTopTip != topTipHover) Invalidate();
        bool oldBinds = bindsHover;
        bindsHover = btnBinds.Contains(e.Location);
        if (oldBinds != bindsHover) Invalidate();
        Cursor = (topTipHover || bindsHover || hover >= 0 || railHover >= 0 || segHover >= 0 || (page == 0 && (btnStart.Contains(e.Location) || btnKill.Contains(e.Location) || btnRestart.Contains(e.Location) || btnClearCache.Contains(e.Location) || btnReloadShaders.Contains(e.Location) || btnRescue.Contains(e.Location)))) ? Cursors.Hand : Cursors.Default;
        bool oldKill = killHover, oldRestart = restartHover, oldClear = clearHover, oldReload = reloadHover, oldRescue = rescueHover;
        killHover = page == 0 && btnKill.Contains(e.Location);
        restartHover = page == 0 && btnRestart.Contains(e.Location);
        clearHover = page == 0 && btnClearCache.Contains(e.Location);
        reloadHover = page == 0 && btnReloadShaders.Contains(e.Location);
        rescueHover = page == 0 && btnRescue.Contains(e.Location);
        if (oldRow != hover || oldRail != railHover || oldKill != killHover || oldRestart != restartHover || oldClear != clearHover || oldReload != reloadHover || oldRescue != rescueHover) Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        for (int i = 0; i < railIcons.Length; i++)
        {
            if (railIcons[i].Contains(e.Location)) { SetPage(i); return; }
        }
        if (segInput.Contains(e.Location))
        {
            SetInputMode(e.Location.X < segInput.X + segInput.Width / 2 ? 0 : 1);
            return;
        }
        if (btnTopTip.Contains(e.Location)) { OpenTipWindow(); return; }
        if (btnBinds.Contains(e.Location)) { OpenBindsWindow(); return; }
        if (page == 0)
        {
            for (int i = 0; i < rowRects.Length; i++)
            {
                if (rowRects[i].Contains(e.Location))
                {
                    selected = i;
                    // 4.3.20：选了普通挡位就退出救命档，避免 960×540 残留到正常画质
                    if (rescueOn) SetRescue(false, false);
                    status = (modes[i].Key == "ai" && planText != "") ? ("已选择：【AI推荐启动】 " + planShort + " 插帧") : ("已选择：【" + modes[i].Name + "】 点击下方按钮执行");
                    SaveUiState();
                    Invalidate();
                    return;
                }
            }
            if (btnRestart.Contains(e.Location)) { RestartGame(); return; }
            if (btnKill.Contains(e.Location)) { KillGame(); return; }
            if (btnClearCache.Contains(e.Location)) { ClearShaderCache(); return; }
            if (btnReloadShaders.Contains(e.Location)) { ReloadShaders(); return; }
            if (btnRescue.Contains(e.Location)) { ToggleRescue(); return; }
            if (btnStart.Contains(e.Location)) { Execute(); return; }
        }
        for (int i = 0; i < topIcons.Length; i++)
        {
            if (topIcons[i].Contains(e.Location)) { TopIconClick(i); return; }
        }
        if (e.Y < 70)
        {
            dragging = true;
            dragOffset = e.Location;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        dragging = false;
    }

    private void TopIconClick(int i)
    {
        if (i == 0)
        {
            // 日光 / 黑夜：写进 theme.txt，然后重开一份自己（控件颜色是建的时候定的，重启最干净）
            lightMode = !lightMode;
            WriteLightFlag();
            try
            {
                // 重开只换皮肤，不再放第二遍开屏视频
                Process.Start(Application.ExecutablePath, "--no-splash");
                Close();
            }
            catch { }
            return;
        }
        else if (i == 1) { PickGameDir(); }
        else { Close(); }
    }

    // 重新识别配置和版本（工具页【重检测配置】用；顶栏的刷新图标已经去掉了）
    private void ReDetect()
    {
        LoadConfig();
        DetectInfo();
        DetectHardware();
        ComputePlan();
        SetPage(page);
        if (selected == 7) status = "已选择：【AI推荐启动】 " + planShort + " 插帧";
        else status = ReadyStatus();
        Invalidate();
    }

    private void PickGameDir()
    {
        // 4.3.23：首页右上角文件夹和设置页的「选择…」走同一条路 —— 都开启动器自己的选择窗，
        // 选完统一走 ApplyGameDir（同时写 gamepath.txt / victory.toml / paths.txt）。
        // 以前这里先弹一个「选 exe」的系统框，取消后才轮到选目录，和设置页两套逻辑打架。
        string p = PickFolderSmart("请选择 GTA6 游戏目录（里面有 game_scarlett_master.exe）", gameDir);
        if (p == "") return;
        ApplyGameDir(p, "首页选了目录");
        DetectInfo();
        status = GameReady() ? "目录已保存：" + gameDir : ReadyStatus();
        Log("游戏目录已设置（首页）：" + gameDir);
        SetPage(page);
    }

    // 强制结束：游戏本体 + victory（含崩溃留下的空壳），杀不掉的再用 taskkill /F 补一刀。
    private void KillGame()
    {
        int n = KillGameProcesses();
        if (n > 0) SetFlow(3, "已强制结束");
        status = n > 0 ? ("已强制结束 " + n + " 个游戏进程，可以直接重新启动") : "没有找到在跑的游戏进程";
        Log(status);
        Invalidate();
    }

    private int KillGameProcesses()
    {
        int n = 0;
        foreach (string name in new string[] { "game_scarlett_master", "victory" })
        {
            foreach (Process p in Process.GetProcessesByName(name))
            {
                try { p.Kill(); n++; continue; } catch { }
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("taskkill", "/F /T /PID " + p.Id);
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                    n++;
                }
                catch { }
            }
        }
        return n;
    }

    // 结束并重启：一步搞定，卡死之后不用点两次
    private void RestartGame()
    {
        int n = KillGameProcesses();
        Log("结束并重启：先清掉 " + n + " 个进程");
        System.Threading.Thread.Sleep(1200);
        autoRetryUsed = false;
        if (GameReady()) RunGame();
        else status = "游戏目录没配好，先选目录";
        Invalidate();
    }

    // 自动降档重试：启动后 40 秒内自己退了，且日志里有内存申请被拒 → 降一档再起一次
    private bool autoRetryUsed = false;

    // 进程优先级提到 High：提交线程是瓶颈时，把 CPU 从系统杂事手里抢回来。
    private void RaisePriority(Process p)
    {
        System.Threading.Thread t = new System.Threading.Thread(delegate()
        {
            for (int i = 0; i < 20; i++)
            {
                try { System.Threading.Thread.Sleep(1500); p.PriorityClass = ProcessPriorityClass.High; Log("游戏进程已提到 High 优先级"); return; }
                catch { }
            }
        });
        t.IsBackground = true;
        t.Start();
    }

    private void StartWatchdog(Process p)
    {
        DateTime started = DateTime.Now;
        System.Threading.Thread t = new System.Threading.Thread(delegate()
        {
            // 4.4.4：不再无超时 p.WaitForExit()。之前一开插帧，引擎退出时会卡在句柄回收，
            // 这个线程就永远挂住 p 的句柄，游戏进程和启动器都变成杀不掉的僵尸（"退出后卡死"）。
            // 这里改成 40 秒轮询，超时直接放掉句柄。
            while (true)
            {
                try { if (p.HasExited) break; } catch { return; }
                if ((DateTime.Now - started).TotalSeconds > 40) return;
                try { System.Threading.Thread.Sleep(500); } catch { return; }
            }
            if ((DateTime.Now - started).TotalSeconds > 40) return;
            if (autoRetryUsed) return;
            if (!LogRefusedMemory(started)) return;
            autoRetryUsed = true;
            try { BeginInvoke(new MethodInvoker(delegate { DowngradeAndRetry(); })); } catch { }
        });
        t.IsBackground = true;
        t.Start();
    }

    // 空壳检查：启动后 90 秒还没窗口、日志也没内容、CPU 也没烧 → 那个进程是空壳，清掉再起一次。
    // 容错放宽：日志 > 4 KB 或比刚启动时长了、或 CPU ≥ 10 秒任一条成立就当它在正常干活，不打断。
    private void StartHollowCheck(Process p)
    {
        System.Threading.Thread t = new System.Threading.Thread(delegate()
        {
            int pid = 0;
            long startBytes = 0;
            try { pid = p.Id; startBytes = LogBytes(pid); } catch { return; }
            try { System.Threading.Thread.Sleep(180000); } catch { return; }
            try { if (p.HasExited) return; } catch { return; }
            if (autoRetryUsed) return;
            if (Win.Find(pid) != IntPtr.Zero) return;
            if (LogIsWorking(pid)) return;
            if (LogBytes(pid) > startBytes + 256) return;
            long cpu = 0;
            try { cpu = (long)p.TotalProcessorTime.TotalSeconds; } catch { }
            if (cpu >= 3) return;
            autoRetryUsed = true;
            string msg = "第一次启动是空壳（3 分钟没窗口、日志没内容、CPU 也没动），已自动清掉重起一次";
            Log(msg);
            try { BeginInvoke(new MethodInvoker(delegate { status = msg; Invalidate(); })); } catch { }
            KillGameProcesses();
            try { System.Threading.Thread.Sleep(1500); } catch { return; }
            try { BeginInvoke(new MethodInvoker(delegate { if (GameReady()) RunGame(); })); } catch { }
        });
        t.IsBackground = true;
        t.Start();
    }

    // 这个 pid 的日志现在多大（没有就是 0）
    private long LogBytes(int pid)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "logs");
            if (!Directory.Exists(dir)) return 0;
            foreach (FileInfo f in new DirectoryInfo(dir).GetFiles("*-" + pid + ".log"))
                return f.Length;
        }
        catch { }
        return 0;
    }

    // 这个 pid 的日志有没有在长（翻译着色器、加载关卡都会一直写）
    private bool LogIsWorking(int pid)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "logs");
            if (!Directory.Exists(dir)) return false;
            foreach (FileInfo f in new DirectoryInfo(dir).GetFiles("*-" + pid + ".log"))
                if (f.Length > 4096) return true;
        }
        catch { }
        return false;
    }

    private bool LogRefusedMemory(DateTime since)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "logs");
            if (!Directory.Exists(dir)) return false;
            DirectoryInfo d = new DirectoryInfo(dir);
            foreach (FileInfo f in d.GetFiles("*.log"))
            {
                if (f.LastWriteTime < since.AddSeconds(-10)) continue;
                string text = File.ReadAllText(f.FullName);
                if (text.Contains("XMemVirtualAlloc refused")) return true;
            }
        }
        catch { }
        return false;
    }

    private void DowngradeAndRetry()
    {
        Dictionary<string, string> cur = ReadPairs(SettingsPath());
        Dictionary<string, string> set = new Dictionary<string, string>();
        set["VICTORY_MENU_FRAMEGEN"] = "0";
        // 拒内存的那一条是 Series X 的 6.2GB 连续预留（size=6538919936）：
        // 这台机器上它一次都没成功过，光降分辨率救不了，必须换 Series S 模式。
        string con = cur.ContainsKey("VICTORY_MENU_CONSOLE") ? cur["VICTORY_MENU_CONSOLE"] : "";
        bool toSeriesS = con == "series-x";
        if (toSeriesS)
        {
            set["VICTORY_MENU_CONSOLE"] = "series-s";
            set["VICTORY_MENU_S_RES"] = "720";
        }
        string res = cur.ContainsKey("VICTORY_MENU_RES") ? cur["VICTORY_MENU_RES"] : "";
        List<string> rm = new List<string>();
        bool downToS = toSeriesS;
        if (toSeriesS)
        {
            // Series S 走 S_RES（画面档），RES 这条引擎不认 Series S，一并删掉
            set["VICTORY_MENU_S_RES"] = "720";
            rm.Add("VICTORY_MENU_RES");
        }
        else if (res == "4k") { set["VICTORY_MENU_RES"] = "1440"; }
        else if (res == "1440") { set["VICTORY_MENU_RES"] = "1080to1440"; }
        else
        {
            // 再往下没有合法档（RES 只认 1440 / 1080to1440 / 4k），只能换 Series S + 720
            set["VICTORY_MENU_CONSOLE"] = "series-s";
            set["VICTORY_MENU_S_RES"] = "720";
            rm.Add("VICTORY_MENU_RES");
            downToS = true;
        }
        set["VICTORY_MENU_DLSS"] = "quality";
        set["VICTORY_TEXTURE_ROOM_PERCENT"] = "70";
        set["VICTORY_LEVELS_ON_DEMAND"] = "1";
        ApplySettings(set, rm, true);
        status = "上次启动被系统拒绝（内存不足），已自动换成 " + (downToS ? "Series S 720P" : "更低分辨率") + " + 不插帧，重试中…";
        Log("自动降档重试：" + status);
        Invalidate();
        System.Threading.Thread.Sleep(1000);
        RunGame();
    }

    // 只有真在玩才算“运行中”：游戏本体在跑，或者 victory 有窗口 / 刚启动不到 3 分钟。
    // 崩溃后残留的空壳 victory（0 内存、没窗口、挂了很久）不算，不然面板会一直显示“游戏运行中”。
    private bool GameRunning()
    {
        if (Process.GetProcessesByName("game_scarlett_master").Length > 0) return true;
        foreach (Process p in Process.GetProcessesByName("victory"))
        {
            if (p.MainWindowHandle != IntPtr.Zero) return true;
            try { if ((DateTime.Now - p.StartTime).TotalSeconds < 180) return true; }
            catch { continue; }
        }
        return false;
    }

    // 顺手清掉崩溃残留的空壳 victory 进程（没窗口、内存几乎为 0、挂了 3 分钟以上）。
    private int CleanZombies()
    {
        int n = 0;
        foreach (Process p in Process.GetProcessesByName("victory"))
        {
            try
            {
                if (p.MainWindowHandle != IntPtr.Zero) continue;
                if ((DateTime.Now - p.StartTime).TotalSeconds < 180) continue;
                if (p.WorkingSet64 > 200L * 1024 * 1024) continue;
                p.Kill();
                n++;
            }
            catch { }
        }
        return n;
    }

    // ================= 执行 =================
    private void Execute()
    {
        RunAction(modes[selected].Key);
    }

    private string ModeNameOf(string key)
    {
        foreach (Mode m in modes) if (m.Key == key) return m.Name;
        if (key == "preload") return "预渲染着色器";
        if (key == "ai") return "AI 推荐画质";
        if (key == "repair") return "修复打不开";
        return key;
    }

    // 主页 4 个挡位和下面 3 个工具按钮都走这里
    private void RunAction(string key)
    {
        if (!GameReady())
        {
            // 用户明明有游戏，先自己再找一遍，再谈“选目录”
            if (!IsGameDir(gameDir)) AutoFindGame();
            if (!GameReady())
            {
                status = ReadyStatus();
                Invalidate();
                if (gameDir == "" || !Directory.Exists(gameDir)) PickGameDir();
                return;
            }
            Log("自动定位到游戏：" + gameDir);
            status = ReadyStatus();
        }
        if (GameRunning())
        {
            status = "游戏已经在运行了，别重复启动";
            Invalidate();
            return;
        }
        int zombies = CleanZombies();
        if (zombies > 0) Log("清理崩溃残留进程：" + zombies + " 个 victory（没窗口也没游戏，属于空壳）");
        Log("执行：【" + ModeNameOf(key) + "】");
        if (key == "repair") { DoRepair(); return; }
        string note;
        if (!EnsureVictory(out note))
        {
            Log(note);
            status = note;
            Invalidate();
            return;
        }
        Log(note);
        autoRetryUsed = false;
        SaveUiState();
        if (key == "preload") { DoPreload(); return; }
        if (key == "ai")
        {
            // AI 推荐只负责写配置，不直接进游戏，也不在这里弹虚拟内存；用户看清楚后再点启动。
            ApplyAiPlan();
            status = "AI 推荐已写入：" + planShort + "。回主页点「启动游戏」才会进游戏";
            Log("AI 推荐已写入，等待用户点启动");
            Invalidate();
            return;
        }
        WriteModeSettings(key);
        RunGame();
    }

    // 主页挡位下面那排工具按钮（预渲染 / AI 推荐 / 修复），只在家页显示
    private void BuildHomeTools()
    {
        HomeToolsPanel hp = new HomeToolsPanel();
        hp.Host = this;
        pnlHomeTools = hp;
        pnlHomeTools.Location = new Point(CX, 320);
        pnlHomeTools.Size = new Size(CW, 84);
        pnlHomeTools.BackColor = CardSolid;
        int bw = (CW - 36) / 3;
        // 4.3：跟上面四个挡位卡一样高（80），不再是一排扁按钮；下面补一行小字说明
        Button b1 = MakeBtn("预渲染着色器", 0, 2, bw, 80, 1);
        b1.Font = UI(11.5f, FontStyle.Bold);
        ((RButton)b1).SubText = "提前编译，进游戏少卡一下";
        b1.Click += delegate { RunAction("preload"); };
        Button b2 = MakeBtn("AI 推荐画质", bw + 18, 2, bw, 80, 1);
        b2.Font = UI(11.5f, FontStyle.Bold);
        ((RButton)b2).SubText = "按显卡和显存自动配一套";
        b2.Click += delegate { RunAction("ai"); };
        Button b3 = MakeBtn("修复打不开", (bw + 18) * 2, 2, bw, 80, 2);
        b3.Font = UI(11.5f, FontStyle.Bold);
        ((RButton)b3).SubText = "重置设置，清掉崩溃转储";
        b3.Click += delegate { RunAction("repair"); };
        pnlHomeTools.Controls.Add(b1);
        pnlHomeTools.Controls.Add(b2);
        pnlHomeTools.Controls.Add(b3);
        // 底板已经把窗体渐变画出来了，三张卡圆角外也按同一把渐变补齐，别再铺父色。
        ((RButton)b1).BgPanel = hp;
        ((RButton)b2).BgPanel = hp;
        ((RButton)b3).BgPanel = hp;
        b1.BackColor = Color.Transparent;
        b2.BackColor = Color.Transparent;
        b3.BackColor = Color.Transparent;
        pnlHomeTools.Visible = false;
        Controls.Add(pnlHomeTools);
    }

    private static string SettingsPath()
    {
        string home = Environment.GetEnvironmentVariable("VICTORY_HOME");
        string root = (home != null && home.Trim() != "") ? home.Trim() : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
        return Path.Combine(root, "victory-settings.txt");
    }

    // 2026.12 起的引擎改名了：进程从 victory.exe 变成 darner.exe，设置前缀 VICTORY_ 换成
    // DARNER_，设置文件也换成 darner-settings.txt。旧名字它自己会搬一次（文件夹做 junction），
    // 但两边的设置文件它只搬一次，之后 F1 写的都是 darner-settings.txt。
    // 所以启动器两边都写：victory-settings.txt 给老引擎，darner-settings.txt 给新引擎；
    // 读的时候以 darner 那份为准（F1 改的就是它），少了再用老的。
    private static string DarnerSettingsPath()
    {
        string home = Environment.GetEnvironmentVariable("VICTORY_HOME");
        string root = (home != null && home.Trim() != "") ? home.Trim() : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
        return Path.Combine(root, "darner-settings.txt");
    }

    // ================= 启动动画（主题视频） =================
    // 开关存在 launcher.ini 的 splash=1/0，默认开。视频放在 exe 旁边：主题动画.mp4，
    // 没有就依次找 rx2.mp4 / theme.mp4；都没有就不播（不影响启动）。
    internal static string IniPathStatic()
    {
        string home = Environment.GetEnvironmentVariable("VICTORY_HOME");
        string root = (home != null && home.Trim() != "") ? home.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
        return Path.Combine(root, "launcher.ini");
    }

    internal static bool SplashOn()
    {
        try
        {
            string f = IniPathStatic();
            bool has = false, on = true;
            if (File.Exists(f))
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    string s = line.Trim();
                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;
                    if (s.Substring(0, eq).Trim() == "splash") { has = true; on = s.Substring(eq + 1).Trim() != "0"; }
                }
            return has ? on : true;
        }
        catch { return true; }
    }

    internal static void SetSplash(bool on)
    {
        try
        {
            string f = IniPathStatic();
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            List<string> lines = new List<string>();
            if (File.Exists(f))
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    if (line.Trim().StartsWith("splash=")) continue;
                    lines.Add(line);
                }
            lines.Add("splash=" + (on ? "1" : "0"));
            File.WriteAllText(f, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
        }
        catch { }
    }

    internal static string SplashVideo()
    {
        string dir = Path.GetDirectoryName(Application.ExecutablePath);
        foreach (string n in new string[] { "主题动画.mp4", "rx2.mp4", "theme.mp4" })
        {
            string p = Path.Combine(dir, n);
            if (File.Exists(p)) return p;
        }
        return "";
    }

    internal static void PlaySplash()
    {
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "splash-log.txt"), DateTime.Now.ToString("HH:mm:ss") + " PlaySplash on=" + SplashOn() + " video=" + SplashVideo() + "\r\n"); } catch { }
        if (!SplashOn()) return;
        string v = SplashVideo();
        if (v == "") return;
        try
        {
            using (SplashForm f = new SplashForm(v)) f.ShowDialog();
        }
        catch (Exception ex) { try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "splash-log.txt"), "EX " + ex + "\r\n"); } catch { } }
    }

    // 开机自检：老版本留下的“两套值并存”要清掉，不然 F1 里显示的还是旧档
    // 1) series-s 就不该同时有 RES；series-x 就不该同时有 S_RES
    // 2) 键盘模式不许留 CONTROLS / MENU_PAD / PADS_ONLY；手柄模式不许留 MNK 那一套
    private void NormalizeSettingsFile()
    {
        try
        {
            string f = SettingsPath();
            if (!File.Exists(f)) return;
            Dictionary<string, string> cur = ReadPairs(f);
            bool change = false;
            string con = CurVal(cur, "VICTORY_MENU_CONSOLE");
            if (con == "series-s" && cur.ContainsKey("VICTORY_MENU_RES")) { cur.Remove("VICTORY_MENU_RES"); change = true; }
            if (con == "series-x" && cur.ContainsKey("VICTORY_MENU_S_RES")) { cur.Remove("VICTORY_MENU_S_RES"); change = true; }
            if (inputMode == 0)
            {
                foreach (string k in new string[] { "VICTORY_CONTROLS", "VICTORY_MENU_PAD", "VICTORY_PADS_ONLY" })
                    if (cur.ContainsKey(k)) { cur.Remove(k); change = true; }
            }
            else
            {
                foreach (string k in new string[] { "VICTORY_MNK", "VICTORY_MNK_BINDINGS", "VICTORY_NATIVE_MOUSE", "VICTORY_MOUSE_CAPTURE" })
                    if (cur.ContainsKey(k)) { cur.Remove(k); change = true; }
                if (CurVal(cur, "VICTORY_CONTROLS") != "gamepad") { cur["VICTORY_CONTROLS"] = "gamepad"; change = true; }
                if (CurVal(cur, "VICTORY_PROMPTS") != "pad") { cur["VICTORY_PROMPTS"] = "pad"; change = true; }
            }
            if (!change) return;
            List<string> lines = new List<string>();
            lines.Add("# Saved by the launcher; applied over the play settings at every start.");
            foreach (KeyValuePair<string, string> kv in cur) lines.Add(kv.Key + "=" + kv.Value);
            File.WriteAllText(f, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
            Log("设置自检：清掉了互相打架的旧值（" + (con == "" ? "console 未设" : con) + "）");
        }
        catch (Exception ex) { Log("设置自检跳过：" + ex.Message); }
    }

    // 统一的选择目录：用自己的选择窗（纯 WinForms，点了一定有反应），失败才回退系统对话框
    private string PickFolderSmart(string title, string initial)
    {
        try
        {
            using (FolderPickForm f = new FolderPickForm(title, initial))
            {
                if (f.ShowDialog(this) == DialogResult.OK) return f.Selected;
                return "";
            }
        }
        catch
        {
            try
            {
                using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                {
                    dlg.Description = title;
                    dlg.ShowNewFolderButton = true;
                    if (initial != "" && Directory.Exists(initial)) dlg.SelectedPath = initial;
                    if (dlg.ShowDialog(this) == DialogResult.OK) return dlg.SelectedPath;
                }
            }
            catch { }
            return "";
        }
    }

    // 选游戏本体 exe（也可以直接拖 exe 到窗口里，两种都行）
    private string PickExeSmart()
    {
        try
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选游戏的 exe（game_scarlett_master.exe）";
                dlg.Filter = "游戏本体 (game_*.exe)|game_*.exe|所有 exe|*.exe";
                if (gameDir != "" && Directory.Exists(gameDir)) dlg.InitialDirectory = gameDir;
                if (dlg.ShowDialog(this) == DialogResult.OK) return dlg.FileName;
            }
        }
        catch { }
        return "";
    }

    // ---- 拖放：把 game exe（或游戏目录）拖进窗口就能自动识别 ----
    private void HookDrop(Control c)
    {
        if (c == null) return;
        try
        {
            c.AllowDrop = true;
            c.DragEnter += DropEnter;
            c.DragDrop += DropFiles;
        }
        catch { }
    }

    // 递归：所有控件都允许接拖放（拖到标签、空白处也认，不用瞄准输入框）
    private void HookDropDeep(Control root)
    {
        if (root == null) return;
        HookDrop(root);
        foreach (Control c in root.Controls) HookDropDeep(c);
    }

    private void DropEnter(object s, DragEventArgs e)
    {
        e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void DropFiles(object s, DragEventArgs e)
    {
        string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (files == null || files.Length == 0) return;
        string first = files[0];
        Control target = s as Control;
        try
        {
            if (File.Exists(first))
            {
                // 拖进来的是 exe：按 game 本体处理（目录 = 它的上一级）
                if (first.ToLower().EndsWith(".exe"))
                {
                    ApplyGameExe(first);
                    if (tbGame != null) tbGame.Text = gameDir;
                    if (pnlSettings != null && page != 1) SetPage(1);
                    return;
                }
                status = "只认 exe 或文件夹，这个拖不进来：" + Path.GetFileName(first);
                Invalidate();
                return;
            }
            if (Directory.Exists(first))
            {
                string found = "";
                if (File.Exists(Path.Combine(first, "game_scarlett_master.exe"))) found = first;
                else
                {
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(first))
                            if (File.Exists(Path.Combine(sub, "game_scarlett_master.exe"))) { found = sub; break; }
                    }
                    catch { }
                }
                // 落点在哪个框里就填哪个框（缓存/存档），否则有 game 本体就当游戏目录
                if (found == "" && tbData != null && target == tbData) { tbData.Text = first; status = "已填入存档目录（点保存生效）"; Invalidate(); return; }
                if (found == "" && tbCache != null && target == tbCache) { tbCache.Text = first; status = "已填入缓存目录（点保存生效）"; Invalidate(); return; }
                if (found != "") { ApplyGameDir(found, "拖入目录"); if (tbGame != null) tbGame.Text = gameDir; return; }
                // 没 game 本体：落在设置页里就当缓存目录，其它情况当存档目录
                if (tbCache != null && page == 1) { tbCache.Text = first; status = "已填入缓存目录（点保存生效）"; }
                else if (tbData != null) { tbData.Text = first; status = "已填入存档目录（点保存生效）"; }
                Invalidate();
            }
        }
        catch (Exception ex)
        {
            status = "拖入失败：" + ex.Message;
            Invalidate();
        }
    }

    // 启动器上的“操作方式”二选一：
    // 键盘鼠标 = 开 VICTORY_MNK（原生 1:1 鼠标 + 键盘），F1 里对应显示“鼠标键盘 开 / 鼠标锁定 开 / 操作方式 键盘”；
    // 手柄 = 关掉 MNK，走内置替身手柄，F1 里显示“鼠标键盘 关 / 操作方式 手柄”。
    // 两套不能同时开，否则键位打架。
    private void AddInputSettings(Dictionary<string, string> set, List<string> remove)
    {
        if (inputMode == 0)
        {
            set["VICTORY_MNK"] = "1";
            // 游戏里那行“按 X”的引导图标画成键帽（回车、Shft、M1）。
            set["VICTORY_PROMPTS"] = "key";
            set["VICTORY_NATIVE_MOUSE"] = "1";
            set["VICTORY_MOUSE_CAPTURE"] = "1";
            // 中文输入法会在游戏窗口里把英文按键吃掉：默认让引擎在游戏窗口内挂英文键盘布局，
            // 玩家在 F1 里仍可关掉这一项。
            set["VICTORY_IME_ENGLISH"] = "1";
            // 键位走游戏自己的键盘设备（这一版标题是能读它的），鼠标走原生钩子。
            // 不要再开 PADS_ONLY：一开就没有键盘设备，选择账户那屏回车整个失效。
            remove.Add("VICTORY_PADS_ONLY");
            remove.Add("VICTORY_CONTROLS");
            remove.Add("VICTORY_MENU_PAD");
        }
        else
        {
            set["VICTORY_CONTROLS"] = "gamepad";
            // F1 菜单也要认手柄：VICTORY_MENU_PAD=menu 时菜单底部提示是“十字键选/A 执行”，
            // 不会写着“回车执行”；不设这个，菜单就按键盘那套文案和操作走。
            set["VICTORY_MENU_PAD"] = "menu";
            // 引导图标保留游戏自己的 A/B/X/Y，不画键帽。
            set["VICTORY_PROMPTS"] = "pad";
            remove.Add("VICTORY_MNK");
            remove.Add("VICTORY_NATIVE_MOUSE");
            remove.Add("VICTORY_MOUSE_CAPTURE");
            remove.Add("VICTORY_IME_ENGLISH");
            remove.Add("VICTORY_PADS_ONLY");
        }
    }

    // 点开关的一瞬间就写进 victory-settings.txt，不用等到点启动
    private void WriteInputSettings()
    {
        Dictionary<string, string> set = new Dictionary<string, string>();
        List<string> remove = new List<string>();
        AddInputSettings(set, remove);
        ApplySettings(set, remove);
        Log("操作方式写入 victory-settings.txt：" + (inputMode == 0 ? "键盘鼠标（VICTORY_MNK=1）" : "手柄（VICTORY_MNK 已清掉，操作方式=gamepad）"));
    }

    // 启动前静默写一遍操作方式（不刷日志，每次开游戏都会走）
    private void EnsureInput()
    {
        try
        {
            Dictionary<string, string> set = new Dictionary<string, string>();
            List<string> remove = new List<string>();
            AddInputSettings(set, remove);
            AddTextureRoom(set, remove);
            AddStage(set, remove);
            ApplySettings(set, remove);
        }
        catch { }
        EnsureBindings();
    }

    // 4.3 引擎的 bindings 只认 BUTTONS + 六个 AXES（LT/RT/四个 Move）。
    // 以前为了右摇杆往文件里加了 LookUp/LookDown/LookLeft/LookRight，
    // 这四行名字不在白名单里，parse 整份文件直接失败，引擎会把键鼠整个关掉。
    // 现在键鼠按 4.2 的键位表写，手柄模式清空键盘，绝不加白名单外的行。
    private void EnsureBindings()
    {
        EnsureBindings(false);
    }

    // force = true：刚切了操作方式（键鼠 ↔ 手柄），文件必须按新模式重写；
    // force = false：每次启动只保证文件“存在”，用户/F1 改过的键位一律不动。
    private void EnsureBindings(bool force)
    {
        try
        {
            string f = BindsFile();
            string want;
            if (inputMode == 0)
            {
                want = DefaultBinds();
            }
            else
            {
                // 手柄模式：键盘一项都不绑，F1 的键位表就留空，不再显示“回车/ENT”。
                // 手柄自己的 A 就是确认，跟键盘无关。
                want = "# 手柄模式：键盘键位全部留空，手柄直通（F1 里空的格子就是手柄原生键）。\r\n" +
                       "Sensitivity = 0.135\r\n" +
                       "MoveUp = \r\nMoveDown = \r\nMoveLeft = \r\nMoveRight = \r\n" +
                       "LookUp = \r\nLookDown = \r\nLookLeft = \r\nLookRight = \r\n" +
                       "RT = \r\nLT = \r\nA = \r\nB = \r\nX = \r\nY = \r\n" +
                       "LB = \r\nRB = \r\nLS = \r\nRS = \r\nMenu = \r\nView = \r\n" +
                       "DpadUp = \r\nDpadDown = \r\nDpadLeft = \r\nDpadRight = \r\n";
            }
            // 切操作方式时，force 以前会把玩家改好的整份键位写回默认。
            // 现在：键鼠模式有自定义键位就不动；从手柄切回来优先恢复切换前的键盘键位。
            string kbdBackup = f + ".keyboard-backup";
            if (force && inputMode == 0)
            {
                bool blank = !File.Exists(f) || IsBlankBindFile(File.ReadAllText(f));
                if (!blank)
                {
                    force = false;
                }
                else if (File.Exists(kbdBackup))
                {
                    try
                    {
                        File.Copy(kbdBackup, f, true);
                        want = File.ReadAllText(f);
                        force = false;
                        Log("bindings.ini：从手柄切回键盘，已恢复切换前的键位");
                    }
                    catch { }
                }
            }
            else if (force && inputMode == 1 && File.Exists(f) && !IsBlankBindFile(File.ReadAllText(f)))
            {
                try { File.Copy(f, kbdBackup, true); } catch { }
            }
            // 4.3.15 键位迁移：旧默认“视角 Y/U/O/P + 十字键 IJKL”或“视角 IJKL + 方向键”
            // 都在没有方向键的 60% 键盘上用不了；只在值仍是旧默认时改，自定义键一律保留。
            if (File.Exists(f) && inputMode == 0) MigrateLegacyBinds(f);
            if (File.Exists(f) && inputMode == 0)
            {
                string[] lines = File.ReadAllLines(f, Encoding.UTF8);
                bool hasLook = false;
                foreach (string ln in lines)
                {
                    string t = ln.Trim();
                    if (t.StartsWith("#") || t.IndexOf('=') <= 0) continue;
                    string nm = t.Substring(0, t.IndexOf('=')).Trim();
                    if (nm == "LookUp" || nm == "LookDown" || nm == "LookLeft" || nm == "LookRight") { hasLook = true; break; }
                }
                if (!hasLook)
                {
                    List<string> keep = new List<string>(lines);
                    keep.Add("LookUp = I");
                    keep.Add("LookDown = K");
                    keep.Add("LookLeft = J");
                    keep.Add("LookRight = L");
                    try { File.Copy(f, f + ".bak-addlook", true); } catch { }
                    File.WriteAllText(f, string.Join("\r\n", keep).TrimEnd() + "\r\n", new UTF8Encoding(false));
                    Log("bindings.ini：已补上 IJKL 视角四行（LookUp/Down/Left/Right），其它键位不动");
                }
            }

            string cur = File.Exists(f) ? File.ReadAllText(f) : "";
            if (cur.Replace("\r\n", "\n").Trim() == want.Replace("\r\n", "\n").Trim()) return;
            // 文件里有内容但和默认不同 = 用户在 F1 里改过：没切模式就别动它
            if (!force && File.Exists(f) && cur.Trim() != "")
            {
                Log("bindings.ini 里有你自己改的键位，保留不动（要回默认在“按键绑定”点恢复）");
                return;
            }
            if (File.Exists(f)) File.Copy(f, f + ".bak-mode", true);
            File.WriteAllText(f, want, new UTF8Encoding(false));
            Log("bindings.ini 已按" + (inputMode == 0 ? "键鼠（视角 IJKL / 十字 UOPZ）" : "手柄（键盘清空、手柄直通）") + "重写");
        }
        catch (Exception ex) { Log("bindings.ini 写入失败：" + ex.Message); }
    }

    // 只迁移“还是旧默认值”的行；玩家自己改过的键不动。
    // 旧默认有两代：视角 Y/U/O/P + 十字 IJKL；视角 IJKL + 方向键。
    // 现在统一成：视角 I/K/J/L + 十字 U/O/P/Z（60% 键盘没有方向键也能用）。
    private void MigrateLegacyBinds(string f)
    {
        try
        {
            string[] lines = File.ReadAllLines(f, Encoding.UTF8);
            Dictionary<string, string> val = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string ln in lines)
            {
                string t = ln.Split('#')[0];
                int eq = t.IndexOf('=');
                if (eq <= 0) continue;
                string nm = t.Substring(0, eq).Trim();
                if (nm != "") val[nm] = t.Substring(eq + 1).Trim();
            }
            bool lookOld = val.ContainsKey("LookUp") && val["LookUp"].Equals("Y", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("LookDown") && val["LookDown"].Equals("U", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("LookLeft") && val["LookLeft"].Equals("O", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("LookRight") && val["LookRight"].Equals("P", StringComparison.OrdinalIgnoreCase);
            bool dpadArrows = val.ContainsKey("DpadUp") && val["DpadUp"].Equals("Up", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("DpadDown") && val["DpadDown"].Equals("Down", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("DpadLeft") && val["DpadLeft"].Equals("Left", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("DpadRight") && val["DpadRight"].Equals("Right", StringComparison.OrdinalIgnoreCase);
            bool dpadOld = val.ContainsKey("DpadUp") && val["DpadUp"].Equals("I", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("DpadDown") && val["DpadDown"].Equals("K", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("DpadLeft") && val["DpadLeft"].Equals("J", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("DpadRight") && val["DpadRight"].Equals("L", StringComparison.OrdinalIgnoreCase);
            bool dpadLetters = val.ContainsKey("DpadUp") && val["DpadUp"].Equals("U", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("DpadDown") && val["DpadDown"].Equals("O", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("DpadLeft") && val["DpadLeft"].Equals("P", StringComparison.OrdinalIgnoreCase)
                && val.ContainsKey("DpadRight") && val["DpadRight"].Equals("Z", StringComparison.OrdinalIgnoreCase);
            if (!lookOld && !dpadArrows && !dpadOld && !dpadLetters) return;

            string[] look = new string[] { "I", "K", "J", "L" };
            // 4.3.31：迁移目标和默认表统一成 U/O/P/0xDB（手机上 U），
            // 之前迁移成 Up/Down/Left/Right，会和默认表打架，来回改。
            string[] dpad = new string[] { "U", "O", "P", "0xDB" };
            string[] lookNames = new string[] { "LookUp", "LookDown", "LookLeft", "LookRight" };
            string[] dpadNames = new string[] { "DpadUp", "DpadDown", "DpadLeft", "DpadRight" };
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Split('#')[0];
                int eq = t.IndexOf('=');
                if (eq <= 0) continue;
                string nm = t.Substring(0, eq).Trim();
                int idx = -1;
                if (lookOld && (idx = Array.FindIndex(lookNames, x => x.Equals(nm, StringComparison.OrdinalIgnoreCase))) >= 0)
                {
                    lines[i] = lookNames[idx] + " = " + look[idx]; changed = true;
                }
                else if ((dpadArrows || dpadOld || dpadLetters) && (idx = Array.FindIndex(dpadNames, x => x.Equals(nm, StringComparison.OrdinalIgnoreCase))) >= 0)
                {
                    lines[i] = dpadNames[idx] + " = " + dpad[idx]; changed = true;
                }
            }
            if (!changed) return;
            try { File.Copy(f, f + ".bak-migrate-4.3.15", true); } catch { }
            File.WriteAllText(f, string.Join("\r\n", lines).TrimEnd() + "\r\n", new UTF8Encoding(false));
            Log("bindings.ini：旧默认键位已迁移（十字键回 ↑↓←→），自定义键未动");
        }
        catch (Exception ex) { Log("bindings.ini 迁移失败：" + ex.Message); }
    }


    // 手柄模式那份文件所有动作都是空值；用它判断“键盘键位是不是被清空了”。
    private static bool IsBlankBindFile(string text)
    {
        foreach (string ln in text.Split('\n'))
        {
            string t = ln.Split('#')[0];
            int eq = t.IndexOf('=');
            if (eq <= 0) continue;
            string nm = t.Substring(0, eq).Trim();
            string vl = t.Substring(eq + 1).Trim();
            if (nm == "" || nm.Equals("Sensitivity", StringComparison.OrdinalIgnoreCase)) continue;
            if (vl != "") return false;
        }
        return true;
    }

    // 12G 卡的保护：只要文件里是 Series X + 1440P/4K，就压成 1080 渲染 + balanced + 纹理 62。
    // 这不是改用户的 F1，是启动器在启动前把必然爆显存的组合改掉；日志里会写清楚。
    private bool ApplyTight12Guard(Dictionary<string, string> set)
    {
        if (!TightVram12()) return false;
        string con = set.ContainsKey("VICTORY_MENU_CONSOLE") ? set["VICTORY_MENU_CONSOLE"].Trim() : "";
        string res = set.ContainsKey("VICTORY_MENU_RES") ? set["VICTORY_MENU_RES"].Trim() : "";
        if (con != "series-x" || (res != "1440" && res != "4k")) return false;
        set["VICTORY_MENU_CONSOLE"] = "series-x";
        set["VICTORY_MENU_RES"] = "1080to1440";
        set["VICTORY_MENU_DLSS"] = "balanced";
        set["VICTORY_MENU_FRAMEGEN"] = "0";
        set["VICTORY_TEXTURE_QUALITY"] = "full";
        Log("12G 显存保护：Series X + " + (res == "4k" ? "4K" : "1440P") + " 必爆显存，改成 1080 渲染 → 1440 输出，纹理保持 full（降纹理反而更慢）");
        return true;
    }

    private void WriteModeSettings(string key)
    {
        Dictionary<string, string> set = new Dictionary<string, string>();
        List<string> inRemove = new List<string>();
        AddInputSettings(set, inRemove);

        set["VICTORY_MENU_FPS"] = "1000";
        set["VICTORY_FRAME_INTERVAL_MS"] = "0";
        set["VICTORY_MENU_DLSS"] = "quality";
        set["VICTORY_MENU_FG_TYPE"] = "auto";
        string room = "";
        string lv = "0";
        bool fgQuickClamped = false;
        string fgQuickUse = "";
        if (key == "quick")
        {
            // 一键启动 = 完全用画质页那一套（不额外写画质、也不碰贴图），只保证帧率不锁
            string[] keep = new string[] { "VICTORY_MENU_CONSOLE", "VICTORY_MENU_RES", "VICTORY_MENU_S_RES", "VICTORY_MENU_DLSS", "VICTORY_MENU_FRAMEGEN", "VICTORY_MENU_FG_TYPE", "VICTORY_MENU_FPS", "VICTORY_TEXTURE_ROOM_PERCENT", "VICTORY_LEVELS_ON_DEMAND" };
            Dictionary<string, string> cur = ReadPairs(SettingsPath());
            foreach (string k in keep) if (cur.ContainsKey(k)) set[k] = cur[k];
            // 4.3.7：一键启动原来会把 F1 里的 6X 原样带进游戏，8GB 卡直接爆显存；这里也压回上限
            string fgQuick = set.ContainsKey("VICTORY_MENU_FRAMEGEN") ? set["VICTORY_MENU_FRAMEGEN"] : "";
            fgQuickUse = ClampFramegen(fgQuick);
            if (fgQuickUse != fgQuick)
            {
                set["VICTORY_MENU_FRAMEGEN"] = fgQuickUse;
                fgQuickClamped = true;
                Log("一键启动：显存 " + vramGb.ToString("0.0") + "GB，插帧 " + fgQuick + "X 会超显存预算 → 按 " + fgQuickUse + "X 启动");
            }
            // AMD 帧生成由游戏内 FidelityFX 跑，引擎侧 FRAMEGEN 留 0，别让一键启动把它改成数值
            string fgTQ = set.ContainsKey("VICTORY_MENU_FG_TYPE") ? set["VICTORY_MENU_FG_TYPE"] : "";
            if ((fgTQ == "fsr" || fgTQ == "fsr4") && set.ContainsKey("VICTORY_MENU_FRAMEGEN"))
                set["VICTORY_MENU_FRAMEGEN"] = "0";
        }
        else if (key == "smooth")
        {
            // 最低档：照 victory 2.1.9 那套出厂档位来 —— Series S + 540 渲染 + DLSS performance。
            // 关键是不再覆盖它自带的线程与上传流水（RELAY=2 / POOL_SMALL=0 / TEXTURE_CATCHUP=1 /
            // LIBRARY_MAP=1 都是引擎出厂调好的，压成 0/1 会把并行提交拆成串行，实测掉 10fps）。
            // 纹理给 medium：full 在 16G 卡上会把纹理池吃到 13.5GB 只剩几百 MB，进而每帧换页归零。
            // 4.3.30：最低档不再用 Series S。实测同机同开关，series-s + 540 只有 11-13，
            // series-x + 1440 + quality 是 25-26 —— Series S 模式走的是模拟主机 GPU 的那条
            // 慢路径（资源格式和 draw 都更多），分辨率低了反而更慢。所以最低档 = 它跑得快那档。
            // 4.3.31：1440 + DLSS quality 真正只渲染约 960P（边长 2/3），不是原生 2K，
            // 16G 卡实测最快。但 8-10G 卡连展示层都吃紧，自动降到 1080 渲染放大到 1440。
            set["VICTORY_MENU_CONSOLE"] = "series-x";
            // 4.4：最低档统一「1080 渲染 → 1440 输出 + DLSS 均衡」。
            // 之前 16G 卡走 1440 + quality，结果低画质档比均衡档还重，层级是倒的。
            // 1440 + performance 会报 getOptimalSettings 0x0（帧率塌），series-s 更慢，都不能用。
            set["VICTORY_MENU_RES"] = "1080to1440";
            set["VICTORY_MENU_DLSS"] = "quality";
            set["VICTORY_MENU_FRAMEGEN"] = LowProfileFramegen();
            set["VICTORY_MENU_FPS"] = "1000";
            set["VICTORY_PICKED_MB"] = "16";
            set["VICTORY_KEEP_SNAPSHOTS_MB"] = "64";
            // 4.4：空值不能写进设置文件。写一行 "VICTORY_VRAM_BUDGET_MB=" 出去，引擎会读到一个
            // 空预算，直接退回它自己的 6144 默认值 —— 15.9GB 的卡只用 6GB 显存，纹理池被挤到
            // 反复换入换出，表现就是 GPU 占用和显存都上不去、帧率比以前低一截。
            // 预算算不出来时就把这个键整个删掉，让引擎按卡自探。
            string budMb = LowProfileBudgetMb();
            if (budMb != "") set["VICTORY_VRAM_BUDGET_MB"] = budMb;
            else if (set.ContainsKey("VICTORY_VRAM_BUDGET_MB")) set.Remove("VICTORY_VRAM_BUDGET_MB");
            // 4.3.31 实测：medium/low 在 16G 卡上是「CPU 现解压」路径，比 full 慢近一倍；
            // 纹理池份额、按需加载、帧率上限一律不写死，交给引擎自己探（它会拿 15GB 池）。
            set["VICTORY_TEXTURE_QUALITY"] = "full";
            set["VICTORY_LEVELS_ON_DEMAND"] = "0";
            // 4.4.4：纹理预算默认只给 80%（留 20% 给插帧和展示层，避免每帧换页）。
            room = LowProfileTextureRoom();
            lv = "0";
        }
        else if (key == "balanced")
        {
            // 4.4.1：均衡档从 quality 降到 balanced。实测量化：最低档 1080to1440+balanced 是 21.9，
            // 均衡档 1440+quality（内部 1706x960）只有 15 左右，梯度是倒的。
            set["VICTORY_MENU_CONSOLE"] = "series-x";
            set["VICTORY_MENU_RES"] = "1440";
            set["VICTORY_MENU_DLSS"] = "balanced";
            set["VICTORY_MENU_FRAMEGEN"] = "0";
            set["VICTORY_TEXTURE_QUALITY"] = "full";
        }
        else if (key == "quality")
        {
            set["VICTORY_MENU_CONSOLE"] = "series-x";
            set["VICTORY_MENU_RES"] = "4k";
            // 4.4.4：4K 档就是 4K，内部渲染不再降级换帧（用户明确要求"该给 4K 就 4K"）。
            // 帧率靠"显存全放给引擎、不设上限"来兜，而不是靠砍内部渲染尺寸。
            set["VICTORY_MENU_DLSS"] = "quality";
            set["VICTORY_MENU_FRAMEGEN"] = "0";
            set["VICTORY_TEXTURE_QUALITY"] = "full";
        }
        // 4.3.31：贴图份额、按需加载不再写死。实测把池压窄 = 每帧换入换出，反而更慢，
        // 交引擎自探（16G 卡自己会拿 15GB 池）。只有 8-11G 卡跑 4K 会真爆，退回 1440。
        if (key == "quality" && vramGb > 0 && vramGb < 11.5) set["VICTORY_MENU_RES"] = "1440";
        if (key == "smooth")
        {
            set["VICTORY_LEVELS_ON_DEMAND"] = "0";
        }
        ApplyTight12Guard(set);
        // 一键启动不改画质也不改贴图/快照，直接沿用文件里的整套值，所以不清任何键
        // 4.4.4：档位不再把插帧一律写成 0。画质页选了 2X/3X 和 FSR/DLSS 就以用户为准，
        // 否则"选了 AMD 补帧没反应"（档位分支的 FRAMEGEN="0" 会把它覆盖掉）。选 0 才强制关。
        if (cbFg != null && cbFg.SelectedIndex >= 0 && VFgValues[cbFg.SelectedIndex] != "0")
        {
            string fgTypeSel = (cbFgType != null && cbFgType.SelectedIndex >= 0) ? VFgTypeValues[cbFgType.SelectedIndex] : "";
            if (fgTypeSel == "fsr" || fgTypeSel == "fsr4")
            {
                // 4.4.4 实测定位：AMD 的帧生成是游戏自带 FidelityFX 那条路（日志 ffxCreateContext 被接管），
                // 引擎侧 FRAMEGEN 必须留 0；写成 2 会先去开 DLSS 多帧生成，AMD 补帧压根不触发
                // —— 这就是"选了 AMD 补帧没反应"。倍数由游戏内 FidelityFX 自己按 2X 跑。
                set["VICTORY_MENU_FRAMEGEN"] = "0";
                set["VICTORY_MENU_FG_TYPE"] = fgTypeSel;
                Log("AMD 帧生成：引擎侧 FRAMEGEN=0，交给游戏内 FidelityFX（按 2X 跑）");
            }
            else
            {
                set["VICTORY_MENU_FRAMEGEN"] = ClampFramegen(VFgValues[cbFg.SelectedIndex], fgTypeSel);
                if (cbFgType != null && cbFgType.SelectedIndex >= 0)
                    set["VICTORY_MENU_FG_TYPE"] = VFgTypeValues[cbFgType.SelectedIndex];
            }
        }
        List<string> remove = (key == "quick") ? new List<string>() : ModeRemove(set);
        remove.AddRange(inRemove);
        // 挡位是用户明确点的，必须整套覆盖；只有“一键启动”继续保留 F1 里改过的值。
        ApplySettings(set, remove, key != "quick");
        // 插帧封顶必须强写：ApplySettings 默认“F1 改过就留”，不然文件里还是 6X，封顶只封了个日志
        if (fgQuickClamped)
        {
            try
            {
                Dictionary<string, string> fgOnly = new Dictionary<string, string>();
                string fgTFix = set.ContainsKey("VICTORY_MENU_FG_TYPE") ? set["VICTORY_MENU_FG_TYPE"] : "";
                fgOnly["VICTORY_MENU_FRAMEGEN"] = (fgTFix == "fsr" || fgTFix == "fsr4") ? "0" : fgQuickUse;
                ApplySettings(fgOnly, new List<string>(), true);
            }
            catch { }
        }
        // 最后再强写一次贴图两项：挡位就是挡位，以这次点选为准，不做“F1 改过就留”判断
        // 一键启动不动贴图（上面已经把文件里现有的值原样并回 set），所以这里跳过
        if ((key == "balanced" || key == "quality" || key == "smooth") && room != "")
        {
            try
            {
                Dictionary<string, string> ts = new Dictionary<string, string>();
                ts["VICTORY_TEXTURE_ROOM_PERCENT"] = room;
                ts["VICTORY_LEVELS_ON_DEMAND"] = lv;
                ApplySettings(ts, new List<string>(), true);
            }
            catch { }
        }
        Log("挡位写入：" + DescribeVideoSet(set));
    }

    // 那 6.2GB 申请被拒是 commit 上限顶到了：物理 31.8GB + 虚拟 32GB。
    // 这里把虚拟内存开到 64GB（需要管理员，重启后生效）。
    private static bool IsAdmin()
    {
        try
        {
            System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
            System.Security.Principal.WindowsPrincipal pr = new System.Security.Principal.WindowsPrincipal(id);
            return pr.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private void SetPagefile64()
    {
        if (MessageBox.Show(this,
            "把虚拟内存改成 64GB？\r\n\r\n改完要重启电脑才生效。改大以后 1440P + 4X/6X 插帧才不容易被“内存不足”顶掉。",
            "虚拟内存 → 64GB", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

        if (!IsAdmin())
        {
            MessageBox.Show(this,
                "启动器现在不是管理员身份，改不了虚拟内存。\r\n\r\n我打开启动器自己的虚拟内存窗口，你可以先看当前设置；\r\n要改的话，请关掉启动器，右键「以管理员身份运行」再进来点【应用】。",
                "需要管理员权限", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            OpenWindowsPagefileSettings();
            return;
        }

        string drive = "";
        long best = 0;
        foreach (DriveInfo d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                if (d.Name.StartsWith("C:", StringComparison.OrdinalIgnoreCase)) continue;
                if (d.AvailableFreeSpace > best) { best = d.AvailableFreeSpace; drive = d.Name; }
            }
            catch { }
        }
        if (drive == "" || best < 70L * 1024 * 1024 * 1024)
        {
            MessageBox.Show(this, "没找到有 70GB 以上空闲的非系统盘，先清理一下空间再试。", "空间不够", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            ManagementScope scope = new ManagementScope("\\\\.\\root\\cimv2");
            scope.Connect();

            ManagementObject cs = new ManagementObject(scope, new ManagementPath("Win32_ComputerSystem.Name='" + Environment.MachineName + "'"), null);
            cs["AutomaticManagedPagefile"] = false;
            cs.Put();

            bool set = false;
            foreach (ManagementObject o in new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_PageFileSetting")).Get())
            {
                string name = Convert.ToString(o["Name"]);
                if (name.StartsWith(drive, StringComparison.OrdinalIgnoreCase))
                {
                    o["InitialSize"] = (uint)65536;
                    o["MaximumSize"] = (uint)65536;
                    o.Put();
                    set = true;
                }
            }
            if (!set)
            {
                ManagementClass mc = new ManagementClass(scope, new ManagementPath("Win32_PageFileSetting"), null);
                ManagementObject mo = mc.CreateInstance();
                mo["Name"] = drive + "pagefile.sys";
                mo["InitialSize"] = (uint)65536;
                mo["MaximumSize"] = (uint)65536;
                mo.Put();
            }
            status = "虚拟内存已设为 64GB（" + drive + "），重启后生效";
            Log(status);
            MessageBox.Show(this, "已经把虚拟内存设成 64GB（放在 " + drive + "）。\r\n重启电脑后生效。", "设置好了", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            status = "改虚拟内存失败：" + ex.Message;
            Log(status);
            MessageBox.Show(this, "改失败：" + ex.Message + "\r\n\r\n可以用管理员身份重新打开启动器再点一次。", "失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        Invalidate();
    }

    // 虚拟内存手改：Windows 10 的 sysdm.cpl,EditPageFileSettings 在这台机器上直接退出、不建窗口，
    // 改成打开系统自带的「性能选项」；用户在【高级】页点虚拟内存【更改】就是原生手改窗口。
    private void OpenWindowsPagefileSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("SystemPropertiesPerformance.exe")
            {
                UseShellExecute = true,
                WorkingDirectory = Environment.SystemDirectory
            });
            // 新进程的窗口不一定抢到前台，等一下把它拉到最前
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    for (int i = 0; i < 20; i++)
                    {
                        System.Threading.Thread.Sleep(150);
                        IntPtr h = Win.FindByTitle("性能选项");
                        if (h == IntPtr.Zero) h = Win.FindByTitle("Performance Options");
                        if (h != IntPtr.Zero)
                        {
                            Win.BringToFront(h);
                            break;
                        }
                    }
                }
                catch { }
            });
            status = "已打开 Windows「性能选项」：点【高级】→ 虚拟内存【更改】，就是原生手改窗口";
            Log(status);
            Invalidate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "打不开 Windows 的虚拟内存设置：" + ex.Message,
                "打开失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
    // ================= 画质页 =================
    // 每一项同时决定“主机档（Series X / Series S）”和引擎真正认识的那个值。
    // 旧版写过 RES=1080 / RES=720 这种引擎不认的值，于是“画质页设了、进游戏 F1 没变”。
    private static readonly string[] VResValues = new string[] { "4k", "1440", "1080to1440", "720", "540", "360" };
    private static readonly string[] VResLabels = new string[] {
        "4K 3840×2160（Series X · 最清）",
        "1440P 原生（Series X）",
        "1080P 渲染→1440P（Series X · 均衡）",
        "720P（Series S）",
        "540P（Series S · 更省）",
        "360P（Series S · 最快）" };
    private static readonly string[] VDlssValues = new string[] { "quality", "balanced", "performance", "ultraperformance", "dlaa", "off" };
    private static readonly string[] VDlssLabels = new string[] {
        "画质优先 quality", "均衡 balanced", "性能优先 performance", "极速 ultraperformance", "DLAA 原生抗锯齿", "关闭 DLSS" };
    private static readonly string[] VFgValues = new string[] { "0", "2", "3", "4", "5", "6" };
    private static readonly string[] VFgLabels = new string[] { "不插帧", "2X 插帧", "3X 插帧", "4X 插帧", "5X 插帧", "6X 插帧（最多）" };
    // 上游 2026.11.30.03 的合法值：auto / dlss / fsr(FSR3) / fsr4(实验)
    private static readonly string[] VFgTypeValues = new string[] { "auto", "dlss", "fsr", "fsr4" };
    private static readonly string[] VFgTypeLabels = new string[] {
        "自动（按显卡决定）", "NVIDIA DLSS 帧生成（40/50 系，最高 6X）", "AMD FSR 3 帧生成（最高 2X，3X 以上不可用）", "AMD FSR 4 帧生成（实验，最高 2X）" };

    private static bool ResIsSeriesS(string v) { return v == "720" || v == "540" || v == "360"; }

    // Series S 的 S_RES 必须和 DLSS 档位配套（引擎里 720↔quality、626↔balanced、540↔performance、360↔ultra）
    private static string ResInlineDlss(string v)
    {
        if (v == "720") return "quality";
        if (v == "540") return "performance";
        if (v == "360") return "ultraperformance";
        return "";
    }

    // 把“分辨率选择”翻译成一套一致的 F1 值：console + RES 或 S_RES + 配套 DLSS
    private void ApplyResSelection(Dictionary<string, string> set, List<string> remove, int idx, bool forceDlss)
    {
        if (idx < 0 || idx >= VResValues.Length) return;
        string res = VResValues[idx];
        if (ResIsSeriesS(res))
        {
            set["VICTORY_MENU_CONSOLE"] = "series-s";
            set["VICTORY_MENU_S_RES"] = res;
            remove.Add("VICTORY_MENU_RES");
            string d = ResInlineDlss(res);
            if (forceDlss && d != "") set["VICTORY_MENU_DLSS"] = d;
        }
        else
        {
            set["VICTORY_MENU_CONSOLE"] = "series-x";
            set["VICTORY_MENU_RES"] = res;
            remove.Add("VICTORY_MENU_S_RES");
        }
    }

    private ComboBox MakeCombo(int x, int y, int w, int h)
    {
        ComboBox c = new NoWheelCombo();
        c.DropDownStyle = ComboBoxStyle.DropDownList;
        c.FlatStyle = FlatStyle.Flat;
        c.BackColor = lightMode ? Color.FromArgb(255, 255, 255) : Color.FromArgb(38, 29, 62);
        c.ForeColor = Ink;
        c.Font = UI(9);
        c.Location = new Point(x, y);
        c.Size = new Size(w, h);
        return c;
    }

    private static int IndexOfValue(string[] values, string v)
    {
        for (int i = 0; i < values.Length; i++) if (values[i] == v) return i;
        return -1;
    }

    private void BuildVideoPage()
    {
        pnlVideo = new Panel();
        pnlVideo.Location = new Point(CX, CY);
        pnlVideo.Size = new Size(CW, CH);
        MakeGlassPanel(pnlVideo);
        pnlVideo.Visible = false;
        Controls.Add(pnlVideo);

        pnlVideo.Controls.Add(MakeLabel("启动与工具", 24, 10, 300, 30, true, 13f, Ink));
        pnlVideo.Controls.Add(MakeLabel("画面设置并进【自定义画质】页了；这一页放启动、进程、缓存、虚拟内存、目录这些杂活。", 24, 46, CW - 60, 22, false, 9f, Dim));

        int bw = (CW - 48 - 56) / 3, bh = 38;
        int x1 = 24, x2 = 24 + bw + 28, x3 = 24 + 2 * (bw + 28);

        // 分组标题：上排是“启动与缓存”，下排是“修复与系统”，按钮不再一锅糊
        pnlVideo.Controls.Add(MakeLabel("启动与缓存", 24, 82, 200, 24, true, 10.5f, (lightMode ? Color.FromArgb(56, 52, 68) : Color.FromArgb(198, 182, 252))));
        pnlVideo.Controls.Add(MakeLabel("修复与系统", 24, 216, 200, 24, true, 10.5f, (lightMode ? Color.FromArgb(56, 52, 68) : Color.FromArgb(198, 182, 252))));
        int y1 = 112, y2 = 160, y3 = 248, y4 = 296;

        Button bGameDir = MakeBtn("打开游戏目录", x1, y1, bw, bh, 1);
        bGameDir.Click += delegate
        {
            if (gameDir != "" && Directory.Exists(gameDir)) Process.Start("explorer.exe", gameDir);
            else MessageBox.Show(this, "还没找到游戏目录，先点下面的「换游戏目录」。", "游戏目录", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        Button bClear = MakeBtn("清理全部缓存", x2, y1, bw, bh, 2);
        bClear.Click += delegate { ClearShaderCache(); };
        Button bReload = MakeBtn("重新翻译着色器", x3, y1, bw, bh, 1);
        bReload.Click += delegate { ReloadShaders(); };

        Button bCache = MakeBtn("打开着色器缓存目录", x1, y2, bw, bh, 1);
        bCache.Click += delegate { OpenCacheDir(); };
        Button bLogs = MakeBtn("打开日志目录", x2, y2, bw, bh, 1);
        bLogs.Click += delegate
        {
            string d = logsDir == "" ? Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "logs") : logsDir;
            if (Directory.Exists(d)) Process.Start("explorer.exe", d);
            else MessageBox.Show(this, "日志目录还没有：" + d, "日志", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        Button bPick = MakeBtn("换游戏目录", x3, y2, bw, bh, 1);
        bPick.Click += delegate { PickGameDir(); };

        Button bRepair = MakeBtn("修复打不开", x1, y3, bw, bh, 1);
        bRepair.Click += delegate { DoRepair(); };
        Button bPf = MakeBtn("虚拟内存 → 64GB", x2, y3, bw, bh, 0);
        bPf.Click += delegate { SetPagefile64(); };
        Button bPfDlg = MakeBtn("虚拟内存（手改窗口）", x3, y3, bw, bh, 1);
        bPfDlg.Click += delegate { OpenWindowsPagefileSettings(); };

        Button bRedetect = MakeBtn("重检测配置", x1, y4, bw, bh, 1);
        bRedetect.Click += delegate { ReDetect(); };
        // 4.3：键位设置、强制结束、录制/回放这几项在顶栏和主页各有入口，
        // 工具页再放一遍就是重复，删掉；mods 目录挪到这一排补位。
        Button bMods = MakeBtn("打开 mods 目录", x2, y4, bw, bh, 1);
        bMods.Click += delegate { OpenModsDir(); };

        foreach (Control c in new Control[] { bGameDir, bClear, bReload, bCache, bLogs, bPick, bRepair, bPf, bPfDlg, bRedetect, bMods })
            pnlVideo.Controls.Add(c);

        lblVideoInfo = MakeLabel("", 24, 396, CW - 48, 60, false, 8.8f, lightMode ? Color.FromArgb(102, 96, 118) : Color.FromArgb(228, 178, 120));
        pnlVideo.Controls.Add(lblVideoInfo);
    }

    private void RefreshVideoUi()
    {
        if (cbRes == null) return;
        bool syncOld = syncingSettings;
        syncingSettings = true;
        try
        {
        Dictionary<string, string> cur = ReadPairs(SettingsPath());
        string console = cur.ContainsKey("VICTORY_MENU_CONSOLE") ? cur["VICTORY_MENU_CONSOLE"] : "";
        string res = cur.ContainsKey("VICTORY_MENU_RES") ? cur["VICTORY_MENU_RES"] : "";
        string sres = cur.ContainsKey("VICTORY_MENU_S_RES") ? cur["VICTORY_MENU_S_RES"] : "";
        string dlss = cur.ContainsKey("VICTORY_MENU_DLSS") ? cur["VICTORY_MENU_DLSS"] : "";
        string fg = cur.ContainsKey("VICTORY_MENU_FRAMEGEN") ? cur["VICTORY_MENU_FRAMEGEN"] : "";
        string fgt = cur.ContainsKey("VICTORY_MENU_FG_TYPE") ? cur["VICTORY_MENU_FG_TYPE"] : "";
        string fps = cur.ContainsKey("VICTORY_MENU_FPS") ? cur["VICTORY_MENU_FPS"] : "";

        // Series S 看 S_RES，Series X 看 RES；两个都空就默认 1440
        string shown = (console == "series-s") ? (sres == "" ? "720" : sres) : res;
        int i = IndexOfValue(VResValues, shown);
        cbRes.SelectedIndex = (i < 0) ? IndexOfValue(VResValues, "1440") : i;
        i = IndexOfValue(VDlssValues, dlss);
        cbDlss.SelectedIndex = (i < 0) ? 0 : i;
        i = IndexOfValue(VFgValues, fg);
        cbFg.SelectedIndex = (i < 0) ? IndexOfValue(VFgValues, "2") : i;
        i = IndexOfValue(VFgTypeValues, fgt);
        cbFgType.SelectedIndex = (i < 0) ? 0 : i;
        tbVideoFps.Text = (fps == "") ? "1000" : fps;

        lblVideoInfo.Text = "当前 victory-settings.txt：" + SettingsPath() + "\r\n"
            + "主机=" + (console == "" ? "(未设)" : console) + "   RES=" + (res == "" ? "(未设)" : res)
            + (sres == "" ? "" : "   S_RES=" + sres)
            + "   DLSS=" + (dlss == "" ? "(默认)" : dlss) + "   FRAMEGEN=" + (fg == "" ? "(默认)" : fg)
            + "   FG_TYPE=" + (fgt == "" ? "(默认)" : fgt) + "   FPS=" + (fps == "" ? "(默认)" : fps)
            + "\r\n（这几项就是进游戏按 F1 看到的同一份文件；这里改会立刻写过去，F1 改也会同步回来）";
        }
        finally { syncingSettings = syncOld; }
    }

    // 启动器这边改画面设置：不等“保存”，立刻写 victory-settings.txt（F1 读同一份）
    private void SaveVideoQuick()
    {
        if (syncingSettings || cbRes == null || cbRes.SelectedIndex < 0) return;
        try
        {
            Dictionary<string, string> set = new Dictionary<string, string>();
            List<string> remove = new List<string>();
            string res = VResValues[cbRes.SelectedIndex];
            bool ss = ResIsSeriesS(res);
            set["VICTORY_MENU_CONSOLE"] = ss ? "series-s" : "series-x";
            if (ss)
            {
                set["VICTORY_MENU_S_RES"] = res;
                remove.Add("VICTORY_MENU_RES");
            }
            else
            {
                set["VICTORY_MENU_RES"] = res;
                remove.Add("VICTORY_MENU_S_RES");
            }
            if (cbDlss != null && cbDlss.SelectedIndex >= 0)
            {
                string dlss = ss ? ResInlineDlss(res) : VDlssValues[cbDlss.SelectedIndex];
                if (dlss != "") set["VICTORY_MENU_DLSS"] = dlss;
            }
            string fgTypeNow = (cbFgType != null && cbFgType.SelectedIndex >= 0) ? VFgTypeValues[cbFgType.SelectedIndex] : "";
            if (cbFg != null && cbFg.SelectedIndex >= 0)
            {
                string wantFg = ClampFramegen(VFgValues[cbFg.SelectedIndex], fgTypeNow);
                // AMD 帧生成走游戏内 FidelityFX，引擎侧 FRAMEGEN 必须 0（见 WriteModeSettings 注释）
                set["VICTORY_MENU_FRAMEGEN"] = (fgTypeNow == "fsr" || fgTypeNow == "fsr4") && wantFg != "0" ? "0" : wantFg;
                // AMD 补帧只有 2X：选了 3X 以上就自动退回 2X，别让界面显示一个引擎做不到的值
                if (wantFg != VFgValues[cbFg.SelectedIndex])
                {
                    int idx2 = IndexOfValue(VFgValues, wantFg);
                    if (idx2 >= 0) cbFg.SelectedIndex = idx2;
                }
            }
            if (cbFgType != null && cbFgType.SelectedIndex >= 0)
                set["VICTORY_MENU_FG_TYPE"] = VFgTypeValues[cbFgType.SelectedIndex];
            string fps = tbVideoFps == null ? "" : tbVideoFps.Text.Trim();
            int pv;
            set["VICTORY_MENU_FPS"] = (fps != "" && int.TryParse(fps, out pv) && pv > 0) ? fps : "1000";
            ApplySettings(set, remove, true);
            status = "画面设置已同步到 F1：" + DescribeVideoSet(set);
            Log("画面设置即时同步：" + DescribeVideoSet(set));
            Invalidate();
        }
        catch (Exception ex) { Log("画面设置同步失败：" + ex.Message); }
    }

    private void HookVideoSync()
    {
        if (cbRes != null) cbRes.SelectedIndexChanged += delegate { SaveVideoQuick(); };
        if (cbDlss != null) cbDlss.SelectedIndexChanged += delegate { SaveVideoQuick(); };
        if (cbFg != null) cbFg.SelectedIndexChanged += delegate { SaveVideoQuick(); };
        if (cbFgType != null) cbFgType.SelectedIndexChanged += delegate { SaveVideoQuick(); };
        if (tbVideoFps != null)
        {
            tbVideoFps.Leave += delegate { SaveVideoQuick(); };
            tbVideoFps.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { SaveVideoQuick(); e.SuppressKeyPress = true; }
            };
        }
    }

    // F1 改了 victory-settings.txt：把画面页和 42 项自定义画质的控件全部拉回文件里的值
    private void SyncUiFromSettings()
    {
        if (syncingSettings) return;
        syncingSettings = true;
        try
        {
            Dictionary<string, string> cur = ReadPairs(SettingsPath());
            rescueOn = RescueChecked(cur);
            RefreshVideoUi();
            RefreshCustomUi();
            string room = cur.ContainsKey("VICTORY_TEXTURE_ROOM_PERCENT") ? cur["VICTORY_TEXTURE_ROOM_PERCENT"].Trim() : "";
            texRoom = room;
            if (tbTexRoom != null) tbTexRoom.Text = room;
            string stage = cur.ContainsKey("VICTORY_TEXTURE_STAGE_MS") ? cur["VICTORY_TEXTURE_STAGE_MS"].Trim() : "";
            stageMs = stage;
            if (tbStage != null) tbStage.Text = stage;
            string lv = cur.ContainsKey("VICTORY_LEVELS_ON_DEMAND") ? cur["VICTORY_LEVELS_ON_DEMAND"].Trim() : "";
            levels = lv;
            if (cbLevels != null) cbLevels.SelectedIndex = lv == "0" ? 1 : (lv == "1" ? 2 : 0);
            string vb = cur.ContainsKey("VICTORY_VRAM_BUDGET_MB") ? cur["VICTORY_VRAM_BUDGET_MB"].Trim() : "";
            vramBudget = vb;
            if (tbVram != null) tbVram.Text = vb;
            if (lblCusTip != null) lblCusTip.Text = "已同步 F1 的修改";
            status = "F1 设置已同步到启动器";
            Invalidate();
        }
        catch (Exception ex) { Log("F1 设置同步失败：" + ex.Message); }
        finally { syncingSettings = false; }
    }

    private void StartSettingsSync()
    {
        try { settingsStamp = File.Exists(SettingsPath()) ? File.GetLastWriteTimeUtc(SettingsPath()) : DateTime.MinValue; }
        catch { settingsStamp = DateTime.MinValue; }
        HookVideoSync();
        settingsSync = new System.Windows.Forms.Timer();
        settingsSync.Interval = 1200;
        settingsSync.Tick += delegate
        {
            try
            {
                string f = SettingsPath();
                if (!File.Exists(f)) return;
                DateTime st = File.GetLastWriteTimeUtc(f);
                if (st == settingsStamp) return;
                settingsStamp = st;
                // 正在启动器上手动调，不要把当前选择冲掉；F1 在游戏里改时启动器没有焦点
                if (ContainsFocus) return;
                SyncUiFromSettings();
            }
            catch { }
        };
        settingsSync.Start();
    }

    // 一行字说清这次写进 victory-settings.txt 的画质值（日志和状态栏共用）
    private static string DescribeVideoSet(Dictionary<string, string> set)
    {
        string console = set.ContainsKey("VICTORY_MENU_CONSOLE") ? set["VICTORY_MENU_CONSOLE"] : "?";
        string res = set.ContainsKey("VICTORY_MENU_RES") ? set["VICTORY_MENU_RES"] : "";
        string sres = set.ContainsKey("VICTORY_MENU_S_RES") ? set["VICTORY_MENU_S_RES"] : "";
        return "主机=" + console + (res == "" ? "" : "，RES=" + res) + (sres == "" ? "" : "，S_RES=" + sres)
            + "，DLSS=" + (set.ContainsKey("VICTORY_MENU_DLSS") ? set["VICTORY_MENU_DLSS"] : "-")
            + "，插帧=" + (set.ContainsKey("VICTORY_MENU_FRAMEGEN") ? set["VICTORY_MENU_FRAMEGEN"] : "-")
            + "，类型=" + (set.ContainsKey("VICTORY_MENU_FG_TYPE") ? set["VICTORY_MENU_FG_TYPE"] : "-")
            + "，FPS=" + (set.ContainsKey("VICTORY_MENU_FPS") ? set["VICTORY_MENU_FPS"] : "-");
    }

    private static string CurVal(Dictionary<string, string> d, string k)
    {
        return d.ContainsKey(k) ? d[k] : "";
    }

    private static Dictionary<string, string> ReadPairs(string f)
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        if (!(f == "" || !File.Exists(f)))
        {
            foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
            {
                string t = line.Trim();
                if (t == "" || t.StartsWith("#")) continue;
                int eq = t.IndexOf('=');
                if (eq <= 0) continue;
                d[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
            }
        }
        // 改名后的引擎（darner）：F1 存的是 darner-settings.txt，键名是 DARNER_ 开头。
        // 读设置时把它压在上面，再换回 VICTORY_ 的名字，启动器里其它代码不用动。
        try
        {
            if (DarnerEngine && f != "" && SamePath(f, SettingsPath()))
            {
                string nf = DarnerSettingsPath();
                if (File.Exists(nf))
                {
                    foreach (KeyValuePair<string, string> kv in ReadPairs(nf))
                    {
                        string k = kv.Key.StartsWith("DARNER_") ? "VICTORY_" + kv.Key.Substring(7) : kv.Key;
                        d[k] = kv.Value;
                    }
                }
            }
        }
        catch { }
        return d;
    }

    // 启动器上次写进去的值，用来判断某一项是不是被用户在游戏里 F1 改过
    // 上次的选择（模式 + 画质页那几个值），下次打开就是这个样子
    private static string UiPath()
    {
        string home = Environment.GetEnvironmentVariable("VICTORY_HOME");
        string root = (home != null && home.Trim() != "") ? home.Trim() : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
        return Path.Combine(root, "launcher-ui.txt");
    }

    private void SaveUiState()
    {
        try
        {
            List<string> lines = new List<string>();
            lines.Add("mode=" + modes[selected].Key);
            if (cbRes != null && cbRes.SelectedIndex >= 0) lines.Add("res=" + VResValues[cbRes.SelectedIndex]);
            if (cbDlss != null && cbDlss.SelectedIndex >= 0) lines.Add("dlss=" + VDlssValues[cbDlss.SelectedIndex]);
            if (cbFg != null && cbFg.SelectedIndex >= 0) lines.Add("fg=" + VFgValues[cbFg.SelectedIndex]);
            if (cbFgType != null && cbFgType.SelectedIndex >= 0) lines.Add("fgt=" + VFgTypeValues[cbFgType.SelectedIndex]);
            if (tbVideoFps != null) lines.Add("fps=" + tbVideoFps.Text.Trim());
            lines.Add("input=" + (inputMode == 0 ? "mnk" : "pad"));
            File.WriteAllText(UiPath(), string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
        }
        catch { }
    }

    private void LoadUiState()
    {
        try
        {
            string f = UiPath();
            DetectInputMode();
            // 打开启动器就把操作方式写回去：文件里 VICTORY_MNK 缺了（被别的写入删过），
            // 这里立刻补上，不用等到点启动。
            EnsureInput();
            if (!File.Exists(f)) return;
            Dictionary<string, string> d = ReadPairs(f);
            if (d.ContainsKey("mode"))
            {
                int idx = modes.FindIndex(delegate (Mode m) { return m.Key == d["mode"]; });
                if (idx >= 0) selected = idx;
            }
            if (cbRes != null && d.ContainsKey("res"))
            {
                int i = IndexOfValue(VResValues, d["res"]);
                if (i >= 0) cbRes.SelectedIndex = i;
            }
            if (cbDlss != null && d.ContainsKey("dlss"))
            {
                int i = IndexOfValue(VDlssValues, d["dlss"]);
                if (i >= 0) cbDlss.SelectedIndex = i;
            }
            if (cbFg != null && d.ContainsKey("fg"))
            {
                int i = IndexOfValue(VFgValues, d["fg"]);
                if (i >= 0) cbFg.SelectedIndex = i;
            }
            if (cbFgType != null && d.ContainsKey("fgt"))
            {
                int i = IndexOfValue(VFgTypeValues, d["fgt"]);
                if (i >= 0) cbFgType.SelectedIndex = i;
            }
            if (tbVideoFps != null && d.ContainsKey("fps") && d["fps"] != "") tbVideoFps.Text = d["fps"];
            if (d.ContainsKey("input")) inputMode = (d["input"] == "pad") ? 1 : 0;
        }
        catch { }
    }

    // 第一次打开（还没有界面记忆）时，按当前 victory-settings.txt 判断：有 VICTORY_MNK=1 就是键盘鼠标
    private void DetectInputMode()
    {
        try
        {
            Dictionary<string, string> d = ReadPairs(SettingsPath());
            inputMode = (d.ContainsKey("VICTORY_MNK") && d["VICTORY_MNK"] == "1") ? 0 : 1;
        }
        catch { inputMode = 0; }
    }

    // 纹理预算（贴图队列最多占显存的百分比）存在 launcher.ini，不写 victory.toml：
    // 引擎对 victory.toml 是 deny_unknown_fields，多一个键就直接起不来。
    private static string LauncherIniPath()
    {
        string home = Environment.GetEnvironmentVariable("VICTORY_HOME");
        string root = (home != null && home.Trim() != "") ? home.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
        return Path.Combine(root, "launcher.ini");
    }

    private void LoadTexRoom()
    {
        texRoom = "";
        try
        {
            string f = LauncherIniPath();
            if (!File.Exists(f)) return;
            foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
            {
                string s = line.Trim();
                int eq = s.IndexOf('=');
                if (eq <= 0) continue;
                if (s.Substring(0, eq).Trim() == "tex_room") texRoom = s.Substring(eq + 1).Trim().Trim('"');
            }
            int n;
            if (texRoom != "" && (!int.TryParse(texRoom, out n) || n < 50 || n > 97)) texRoom = "";
        }
        catch { texRoom = ""; }
    }

    // 把这一项同时落到 launcher.ini（启动器自己的记录）和 victory-settings.txt（引擎读的那份）
    private void SaveTexRoom()
    {
        string v = (tbTexRoom == null ? "" : tbTexRoom.Text).Trim();
        if (v != "")
        {
            int n;
            if (!int.TryParse(v, out n) || n < 50 || n > 97)
            {
                status = "纹理预算要 50–97 的整数，留空表示自动";
                Invalidate();
                return;
            }
            v = n.ToString();
        }
        texRoom = v;
        try
        {
            string f = LauncherIniPath();
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            List<string> lines = new List<string>();
            if (File.Exists(f))
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    string s = line.Trim();
                    if (s.StartsWith("tex_room=")) continue;
                    lines.Add(line);
                }
            lines.Add("tex_room=" + texRoom);
            File.WriteAllText(f, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
        }
        catch { }
        try
        {
            Dictionary<string, string> set = new Dictionary<string, string>();
            List<string> remove = new List<string>();
            AddTextureRoom(set, remove);
            ApplySettings(set, remove, true);
        }
        catch { }
        if (tbTexRoom != null) tbTexRoom.Text = texRoom;
        status = texRoom == "" ? "纹理预算：自动（默认 90%）" : "纹理预算：" + texRoom + "%（重启游戏生效）";
        Log("纹理预算写入：" + (texRoom == "" ? "自动" : texRoom + "%"));
        Invalidate();
    }

    // 显存预算（MB）：写 VICTORY_VRAM_BUDGET_MB。留空 = 按显卡自动算（约 90%）。
    private void SaveVramBudget()
    {
        string v = (tbVram == null ? "" : tbVram.Text).Trim();
        int n;
        if (v != "")
        {
            if (!int.TryParse(v, out n) || n < 2048 || n > 65536)
            {
                status = "显存预算要 2048–65536 的整数（MB），留空表示自动";
                Invalidate();
                return;
            }
            if (vramGb > 0 && n > (int)(vramGb * 1024.0) - 512)
            {
                status = "显存预算不能超过 " + ((int)(vramGb * 1024.0) - 512) + "MB（要给系统留余量）";
                Invalidate();
                return;
            }
            v = n.ToString();
        }
        vramBudget = v;
        try
        {
            Dictionary<string, string> set = new Dictionary<string, string>();
            List<string> remove = new List<string>();
            if (vramBudget == "") remove.Add("VICTORY_VRAM_BUDGET_MB");
            else set["VICTORY_VRAM_BUDGET_MB"] = vramBudget;
            ApplySettings(set, remove, true);
        }
        catch { }
        if (tbVram != null) tbVram.Text = vramBudget;
        status = vramBudget == "" ? "显存预算：自动（" + AutoVramBudgetMb() + "MB）" : "显存预算：" + vramBudget + "MB（重启游戏生效）";
        Log("显存预算写入：" + (vramBudget == "" ? "自动 " + AutoVramBudgetMb() + "MB" : vramBudget + "MB"));
        Invalidate();
    }

    // 按显卡算一个安全上限：约 90%，向下取 512 的倍数，并给系统留 1GB。
    private string AutoVramBudgetMb()
    {
        if (vramGb <= 0) return "";
        if (EngineSelfDetectsVram()) return "";   // 11.5MB 老引擎自己探显存，硬塞预算只会限制它
        int total = (int)(vramGb * 1024.0);
        int b = (int)(total * 0.9);
        // 物理内存封顶：引擎会把纹理池的宿主镜像一起驻留。实测 15.9GB 卡给 14336MB 时，
        // 进程私有内存冲到 29GB，31GB 机器直接触发内存守卫 —— 推迟着色器编译、丢绘制，
        // 表现就是 GPU 占用 0/100 抖动、显存上不去、帧率腰斩。
        // 所以留 12GB 给系统和游戏本体，剩下的按双份镜像折算。
        if (ramGb > 0)
        {
            long cap = (long)((ramGb * 1024.0 - 12288.0) / 2.0);
            if (cap < 4096) cap = 4096;
            if (b > cap) b = (int)cap;
        }
        b = (b / 512) * 512;
        if (b > total - 1024) b = total - 1024;
        if (b < 4096) b = 4096;
        return b.ToString();
    }

    // 2026.11.28.01 那一版（11.5MB）会自己探显存，硬塞 VICTORY_VRAM_BUDGET_MB 反而把它锁死在
    // 给定值上，纹理池被压制；只有 12/1 之后那批（16MB 以上）不认这个键、一律按 6144 跑，
    // 才需要启动器替它算。
    private bool EngineSelfDetectsVram()
    {
        try
        {
            string[] cand = new string[] {
                gameDir == "" ? null : Path.Combine(gameDir, "victory.exe")
            };
            foreach (string p in cand)
            {
                if (p != null && File.Exists(p) && new FileInfo(p).Length < 13000000L) return true;
            }
        }
        catch { }
        return false;
    }

    // 挡位选出来的贴图数值：直接落到状态、控件和 launcher.ini，不走 SaveTexRoom()
    // （那边是从空文本框读值，会把挡位写的值再清成“自动”）
    private void SyncTexFields(string room, string lv)
    {
        texRoom = room;
        levels = lv;
        if (tbTexRoom != null) tbTexRoom.Text = room;
        if (cbLevels != null) cbLevels.SelectedIndex = lv == "0" ? 1 : (lv == "1" ? 2 : 0);
        try
        {
            string f = LauncherIniPath();
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            List<string> lines = new List<string>();
            if (File.Exists(f))
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    string s = line.Trim();
                    if (s.StartsWith("tex_room=") || s.StartsWith("levels=")) continue;
                    lines.Add(line);
                }
            lines.Add("tex_room=" + room);
            lines.Add("levels=" + lv);
            File.WriteAllText(f, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
        }
        catch { }
        Log("贴图策略：" + room + "% 预算，" + (lv == "0" ? "全部一次上" : "按需加载"));
        Invalidate();
    }

    // 只补这一项：留空就交回引擎自己决定（并把上次写进去的那行清掉）
    private void AddTextureRoom(Dictionary<string, string> set, List<string> remove)
    {
        if (texRoom != null && texRoom.Trim() != "") set["VICTORY_TEXTURE_ROOM_PERCENT"] = texRoom.Trim();
        else remove.Add("VICTORY_TEXTURE_ROOM_PERCENT");
    }

    private void LoadStage()
    {
        stageMs = "";
        try
        {
            string f = LauncherIniPath();
            if (File.Exists(f))
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    string s = line.Trim();
                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;
                    if (s.Substring(0, eq).Trim() == "stage_ms") stageMs = s.Substring(eq + 1).Trim().Trim('"');
                }
            int n;
            if (stageMs != "" && (!int.TryParse(stageMs, out n) || n < 4 || n > 400)) stageMs = "";
        }
        catch { stageMs = ""; }
    }

    private void SaveStage()
    {
        string v = (tbStage == null ? "" : tbStage.Text).Trim();
        if (v != "")
        {
            int n;
            if (!int.TryParse(v, out n) || n < 4 || n > 400)
            {
                status = "上传限时要 4–400 的整数（毫秒），留空用 32";
                Invalidate();
                return;
            }
            v = n.ToString();
        }
        stageMs = v;
        try
        {
            string f = LauncherIniPath();
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            List<string> lines = new List<string>();
            if (File.Exists(f))
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    if (line.Trim().StartsWith("stage_ms=")) continue;
                    lines.Add(line);
                }
            lines.Add("stage_ms=" + stageMs);
            File.WriteAllText(f, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
        }
        catch { }
        try
        {
            Dictionary<string, string> set = new Dictionary<string, string>();
            List<string> remove = new List<string>();
            AddStage(set, remove);
            ApplySettings(set, remove, true);
        }
        catch { }
        if (tbStage != null) tbStage.Text = stageMs;
        status = "上传限时：" + StageValue() + " ms（重启游戏生效）";
        Log("贴图上传限时写入：" + StageValue() + " ms");
        Invalidate();
    }

    // 留空按 32：引擎默认 250ms 会让带贴图负载的帧超过 100ms，插帧随即被关掉
    private string StageValue() { return stageMs == "" ? "24" : stageMs; }

    private void AddStage(Dictionary<string, string> set, List<string> remove)
    {
        set["VICTORY_TEXTURE_STAGE_MS"] = StageValue();
    }

    // ---- 纹理加载（VICTORY_LEVELS_ON_DEMAND） ----
    // 0 = 全部贴图一次上显存（清晰、吃显存）；1 = 按需加载（省显存、新区域糊一下）；空 = 自动
    private void LoadLevels()
    {
        levels = "";
        try
        {
            string f = LauncherIniPath();
            if (File.Exists(f))
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    string s = line.Trim();
                    int eq = s.IndexOf('=');
                    if (eq <= 0) continue;
                    if (s.Substring(0, eq).Trim() == "levels") levels = s.Substring(eq + 1).Trim().Trim('"');
                }
            if (levels != "0" && levels != "1") levels = "";
        }
        catch { levels = ""; }
        try
        {
            if (cbLevels != null) cbLevels.SelectedIndex = levels == "0" ? 1 : (levels == "1" ? 2 : 0);
        }
        catch { }
    }

    private void SaveLevels()
    {
        int i = cbLevels == null ? 0 : cbLevels.SelectedIndex;
        levels = i == 1 ? "0" : (i == 2 ? "1" : "");
        try
        {
            string f = LauncherIniPath();
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            List<string> lines = new List<string>();
            if (File.Exists(f))
                foreach (string line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    if (line.Trim().StartsWith("levels=")) continue;
                    lines.Add(line);
                }
            lines.Add("levels=" + levels);
            File.WriteAllText(f, string.Join("\r\n", lines.ToArray()) + "\r\n", new UTF8Encoding(false));
        }
        catch { }
        try
        {
            Dictionary<string, string> set = new Dictionary<string, string>();
            List<string> remove = new List<string>();
            AddLevels(set, remove);
            ApplySettings(set, remove, true);
        }
        catch { }
        string what = levels == "" ? "自动" : (levels == "0" ? "全部加载" : "按需加载");
        status = "纹理加载：" + what + "（重启游戏生效）";
        Log("纹理加载写入：" + what);
        Invalidate();
    }

    private void AddLevels(Dictionary<string, string> set, List<string> remove)
    {
        if (levels == "0" || levels == "1") set["VICTORY_LEVELS_ON_DEMAND"] = levels;
        else remove.Add("VICTORY_LEVELS_ON_DEMAND");
    }

    // ---- 额外开关：一行一个 NAME=value（VICTORY_ 前缀可以省），不用等新版本 ----
    private string ExtraPath() { return Path.Combine(exeDir, "extra-switches.txt"); }

    private void LoadExtra()
    {
        extraSwitches = "";
        try
        {
            string f = ExtraPath();
            if (File.Exists(f)) extraSwitches = File.ReadAllText(f, Encoding.UTF8).Replace("\r\n", "\n");
        }
        catch { extraSwitches = ""; }
    }

    // 把文本解析成 名字->值；不认识的行（空行、# 注释、没有等号）跳过
    private static void ParseExtra(string text, Dictionary<string, string> into)
    {
        if (text == null) return;
        foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string s = raw.Trim();
            if (s == "" || s.StartsWith("#") || s.StartsWith(";")) continue;
            int eq = s.IndexOf('=');
            if (eq <= 0) continue;
            string k = s.Substring(0, eq).Trim();
            string v = s.Substring(eq + 1).Trim().Trim('"');
            if (k == "") continue;
            if (!k.StartsWith("VICTORY_")) k = "VICTORY_" + k;
            into[k] = v;
        }
    }

    // 只改 extra-switches.txt 里某一行：注释、其他行都原样保留；val 为空就删掉这一行
    private void SetExtraSwitch(string key, string val)
    {
        List<string> lines = new List<string>(extraSwitches.Replace("\r", "").Split('\n'));
        List<string> outp = new List<string>();
        bool done = false;
        foreach (string raw in lines)
        {
            string s = raw.Trim();
            if (s != "" && !s.StartsWith("#") && !s.StartsWith(";"))
            {
                int eq = s.IndexOf('=');
                if (eq > 0)
                {
                    string k = s.Substring(0, eq).Trim();
                    if (!k.StartsWith("VICTORY_")) k = "VICTORY_" + k;
                    if (k == key)
                    {
                        if (!done)
                        {
                            if (val != "") outp.Add(key + "=" + val);
                            done = true;
                        }
                        continue;
                    }
                }
            }
            outp.Add(raw);
        }
        if (!done && val != "") outp.Add(key + "=" + val);
        extraSwitches = string.Join("\n", outp.ToArray()).TrimEnd('\n');
        if (extraSwitches != "") extraSwitches += "\n";
        try { File.WriteAllText(ExtraPath(), extraSwitches, new UTF8Encoding(false)); } catch { }
    }

    // 上游现在会自动加载 %LOCALAPPDATA%\victory\mods 里所有 dll（2026.11.29 起）
    private static string ModsDir()
    {
        try { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "mods"); }
        catch { return ""; }
    }

    private void OpenModsDir()
    {
        string d = ModsDir();
        if (d == "")
        {
            MessageBox.Show(this, "取不到 %LOCALAPPDATA% 路径。", "mods", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            if (!Directory.Exists(d)) Directory.CreateDirectory(d);
            Process.Start("explorer.exe", d);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "打不开 mods 目录：\r\n" + d + "\r\n\r\n" + ex.Message, "mods", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // 录一局输入：用引擎自己的 VICTORY_INPUT_RECORD，文件放存档根目录下
    private void RecordInputOnce()
    {
        string dir = Path.GetDirectoryName(SettingsPath());
        string file = Path.Combine(dir, "input-record-" + DateTime.Now.ToString("MMdd-HHmm") + ".txt");
        DialogResult r = MessageBox.Show(this,
            "接下来这一局会把你的手柄/键盘输入录下来，存到：\r\n" + file +
            "\r\n\r\n录完关掉游戏，回放时选这个文件就能原样重放（用来复现键位重复、手柄不认这类问题）。\r\n\r\n现在开始录？",
            "录制输入", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
        if (r != DialogResult.OK) return;
        inputRecordPath = file;
        inputReplayPath = "";
        try
        {
            RunGame();
            status = "已开始录制输入 → " + Path.GetFileName(file);
        }
        finally { inputRecordPath = ""; inputReplayPath = ""; }
        Invalidate();
    }

    private void ReplayInputOnce()
    {
        string dir = Path.GetDirectoryName(SettingsPath());
        string picked = "";
        try
        {
            OpenFileDialog ofd = new OpenFileDialog();
            ofd.Title = "选一个录制好的输入文件";
            ofd.InitialDirectory = Directory.Exists(dir) ? dir : "";
            ofd.Filter = "输入记录 (*.txt)|*.txt|所有文件 (*.*)|*.*";
            if (ofd.ShowDialog(this) != DialogResult.OK) return;
            picked = ofd.FileName;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "打不开选文件窗口：\r\n" + ex.Message, "回放输入", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (picked == "" || !File.Exists(picked)) return;
        inputReplayPath = picked;
        inputRecordPath = "";
        try
        {
            RunGame();
            status = "正在回放输入 ← " + Path.GetFileName(picked);
        }
        finally { inputRecordPath = ""; inputReplayPath = ""; }
        Invalidate();
    }

    private void OpenExtraWindow()
    {
        Form w = new Form();
        w.Text = "额外开关";
        w.StartPosition = FormStartPosition.CenterParent;
        w.FormBorderStyle = FormBorderStyle.FixedDialog;
        w.MaximizeBox = false; w.MinimizeBox = false;
        w.ClientSize = new Size(640, 420);
        w.BackColor = PanelBg;

        Label tip = new Label();
        tip.Text = "一行一个开关，写作 NAME=value（VICTORY_ 可以省，写 74 就是 VICTORY_TEXTURE_ROOM_PERCENT=74）。\n" +
                   "以 # 开头的行是注释。这里写的值会盖过上面所有选项，重启游戏生效。";
        tip.Location = new Point(12, 10);
        tip.Size = new Size(616, 44);
        tip.ForeColor = Dim;
        tip.Font = UI(8.5f);

        TextBox box = new TextBox();
        box.Multiline = true;
        box.ScrollBars = ScrollBars.Vertical;
        box.Location = new Point(12, 58);
        box.Size = new Size(616, 300);
        box.BackColor = Color.FromArgb(32, 24, 54);
        box.ForeColor = Ink;
        box.Font = new Font("Consolas", 9f);
        box.Text = extraSwitches.Replace("\n", "\r\n");
        box.AcceptsReturn = true;

        Button ok = new Button();
        ok.Text = "保存";
        ok.Location = new Point(444, 370);
        ok.Size = new Size(90, 32);
        ok.FlatStyle = FlatStyle.Flat;
        ok.BackColor = Accent1;
        ok.ForeColor = Color.White;
        ok.DialogResult = DialogResult.OK;

        Button cancel = new Button();
        cancel.Text = "取消";
        cancel.Location = new Point(540, 370);
        cancel.Size = new Size(88, 32);
        cancel.FlatStyle = FlatStyle.Flat;
        cancel.BackColor = Color.FromArgb(60, 50, 92);
        cancel.ForeColor = Ink;
        cancel.DialogResult = DialogResult.Cancel;

        w.Controls.Add(tip);
        w.Controls.Add(box);
        w.Controls.Add(ok);
        w.Controls.Add(cancel);
        w.AcceptButton = ok;
        w.CancelButton = cancel;

        if (w.ShowDialog(this) != DialogResult.OK) return;

        // 先校验：名字只能是大写字母数字下划线，值里不能有换行（已经拆成行了）
        Dictionary<string, string> pairs = new Dictionary<string, string>();
        ParseExtra(box.Text, pairs);
        extraSwitches = box.Text.Replace("\r\n", "\n");
        try
        {
            File.WriteAllText(ExtraPath(), extraSwitches, new UTF8Encoding(false));
        }
        catch { }
        try
        {
            Dictionary<string, string> set = new Dictionary<string, string>();
            List<string> remove = new List<string>();
            ParseExtra(extraSwitches, set);
            ApplySettings(set, remove, true);
        }
        catch { }
        status = pairs.Count == 0 ? "额外开关已清空" : ("额外开关：" + pairs.Count + " 条（重启游戏生效）");
        Log("额外开关写入：" + pairs.Count + " 条");
        Invalidate();
    }

    private const string CusTable = @"
#显示与输入
谁在拖帧率F2|VICTORY_ADVISOR|关=0|开=1|屏幕顶部一行说明什么在拖帧率（显卡、CPU、还在编译的着色器），以及什么可能有帮助。游戏
过场停插帧|VICTORY_MOVIE_GATE|关=|开=1|开：游戏播过场影片时暂停插帧。在世界里几乎每帧都当影片处理，所以开了可能等于全程不插帧。
顶部帧率|VICTORY_FPS_LINE|开=1|关=0|屏幕顶部那一行：帧率，以及每帧花的时间。
数据面板F3|VICTORY_PANEL|关=0|开=1|一屏数字：帧时间、显卡和内存占用、哪些步骤被跳过或在等。游戏中按 F3开关。
全屏无边框|VICTORY_FULLSCREEN|关=|开=1|开：游戏无边框铺满整个屏幕。关：普通窗口，可以移动、改大小。
引导图标|VICTORY_PROMPTS|自动=|键盘键=key|手柄键=pad|游戏里“按 X”的引导图标画成什么。键盘键：键帽（回车、Shft、M1）。手柄键：游戏自
鼠标锁定|VICTORY_MOUSE_CAPTURE|关=|开=1|开：鼠标锁在游戏窗口里，指针在游戏中隐藏。关：指针自由。
鼠标键盘|VICTORY_MNK|关=|开=1|开：用键盘鼠标玩（键位在“按键绑定”），游戏显示键盘提示。关：只用控制器，显示手柄提示。
载具自动回正|VICTORY_VEHICLE_AUTO_CENTER|关=|开=1|开：开车时镜头自动摆回车后方。关：镜头停在你转到的角度。
英文键盘|VICTORY_IME_ENGLISH|关=|开=1|开：游戏窗口内按英文键盘布局处理，别的输入法不会抢走按键。
界面鼠标|VICTORY_MENU_MOUSE|开=|关=0|开：游戏自己的菜单、地图可以用鼠标悬停点选，滚轮上下翻（默认开）。关：只用手柄/键盘。
滚轮反向|VICTORY_WHEEL_SCROLL_INVERT|关=|开=1|滚轮上下翻反了就用它（界面菜单和地图缩放都跟着变）。
地图拖动灵敏度|VICTORY_MAP_DRAG_SENS|2.5=2.5|1.5=1.5|1.0（更稳）=1.0|3.5（更快）=3.5|5.0=5.0|地图上按住左键拖动的跟手程度，默认 2.5。
地图拖动反向|VICTORY_MAP_DRAG_INVERT|关=|开=1|拖地图时画面往反方向跑就打开。
原生鼠标瞄准|VICTORY_NATIVE_MOUSE|开=|关=0|开：鼠标直接转镜头（默认）。关：改用 bindings.ini 里的 I/K/J/L 转镜头。
#画质与光照
DLSS模型|VICTORY_DLSS_PRESET|默认=|自动(按档)=auto|K=k|J=j|M=m|L=l|负责放大的 DLSS 模型。默认：游戏自带那个。自动：按当前 DLSS 模式取 NVID
光照估算|VICTORY_AMBIENT|0.8=0.8|1=1|0.5=0.5|关=|给靠光追照亮的地方补一份估的光，是不开光追时做的。越高阴影里越亮。关：不补，房间和阴影更
暗部提亮|VICTORY_SHADOW_LIFT|0%(关)=0|10%=0.03|20%=0.06|30%=0.09|40%=0.12|50%=0.15|60%=0.18|70%=0.21|80%=0.24|90%=0.27|100%(最大)=0.3|
中性补光|VICTORY_PROBE_NEUTRAL|开=0.3|关=0|开：光照估算没有的地方补纯灰光，代替偏色的补光。开光追或关光照估算时无效。
反射估算|VICTORY_AMBIENT_SPECULAR|开=1|关=|开：反射用一张近似图代替本该显示的内容，代替天空。有时会偏色：反射看着不对就关掉。
雾气上限|VICTORY_AMBIENT_AIR|1=1|1.5=1.5|2=2|无=|雾和热浪最亮能到多少。压低可以避免雾发白。无：按游戏原本的样子。
光线追踪|VICTORY_BVH_BUILDER|关=|开=1|游戏的光线追踪：光照、阴影、反射。最好看，但更慢，也更吃显存。关：用光照估算顶上。
水面光照|VICTORY_WATER_LIGHT|开=|关=0|开：水面按自身深度取光。关：水更暗更蓝，快一点。
脸部重定位热浪|VICTORY_LEAVE_OUT|跳过=02384a60fda6f2d0,731a39171b568298|运行(更慢/拖影)=|跳过：省掉游戏的两步——脸部重定位和热浪。更快，但在某些卡上会坏画面。运行：两步都做。
提前深度测试|VICTORY_EARLY_DEPTH|开=1|关=|开：被挡住的像素在着色前就丢掉，和主机一样。更快。只有测试时才关。
#贴图与显存
跳过大批回拷|VICTORY_WC_NO_BACK|开=1|关=|开：着色器写进大缓冲的数据留在显卡，不再每帧拷回电脑。更快。只有排查缺画面时才关。
柔和视图|VICTORY_SOFT_VIEWS|开=copies|关=|开：游戏两次映射的内存用拷贝保存，不用窗口视图——那会在过场卡死。
贴图不等|VICTORY_TEXTURE_NO_WAIT|开=1|关=|开：还在加载的贴图先拿现有的顶上，不等。少卡顿，代价是贴图一瞬间糊。
重绘贴图|VICTORY_PAINTED_EVERY|关=|每帧=1|每4帧=4|游戏偷偷重画的贴图按这个频率检查。越频繁越早发现变化，但更费时间。关：按常规检查。
小缓冲合并|VICTORY_BUDGET_PACK|关=|开=1|小缓冲合并分配，显存省一点
闲置槽回收|VICTORY_SLOT_EVICT|关=|开=1|不用的贴图槽还回去，内存显存都降
分配器轮换|VICTORY_ALLOCATOR_TRIM|关=|开=1|旧命令分配器换掉，长玩不涨内存
#提交与线程
中继(速度/三角)|VICTORY_RELAY|2=2|1=1|0 关=0|把游戏的绘制从我们自己的线程发给显卡。档位越高越快，可能显示破三角，出现了就调低。
显卡步骤|VICTORY_CARD_STEPS|2=2|1=1|0 关=0|本来在 CPU 上等显卡的步骤，改在显卡上按序做。档位越高越快：画面坏了就调低。
常量放完再拷贝|VICTORY_PLACED_FILLS|关=|开=1|开：读到刚写进缓冲的内容时直接从显卡取，不用先等。某些机器上更快。
窄GPU屏障|VICTORY_NARROW_BARRIERS|关=|开=1|开：GPU 之间的等待只覆盖实际用到的部分，不是全部。可能更快。试验项：画面坏了就关。
间接批处理|VICTORY_INDIRECT_BATCH|2=2|1=1|0 关=0|游戏让显卡计算的绘制分批发送。档位越高批得越多、越快。画面缺块就调低。
比对阈值KB|VICTORY_CARD_BUFFERS_MIN_KB|64=64|1024=1024|在显卡上（而不是 CPU）检查变化的最小缓冲。64 会让更多缓冲在显卡查：省 CPU，多
常量堆原地|VICTORY_PORT_CONSTANTS|关=|开=1|开：游戏的小常量堆原地放在显存里，不做拷贝。试验项：画面坏了就关。
THIN 列表|VICTORY_THIN|开=1|关=|开：游戏的绘制调用记录在我们自己的线程上。通常更快。插帧要靠它，或者靠异步提交。
合并提交块|VICTORY_JOIN_PARTS|8=8|1(关)=|游戏的活按几块一起发给显卡。8 表示更少、更大的块：省 CPU 时间。
异步提交(无THIN)|VICTORY_ASYNC_SUBMIT|关=|开=1|开：给显卡的活由我们自己的线程按顺序发。让插帧在关掉 THIN 列表时也能跑。
";

    // ================= 自定义画质页（第 5 页）：整份引擎开关表 =================
    // 自定义页滚动状态
    private double cusOffset, cusOffsetTarget;
    private System.Windows.Forms.Timer cusAnim;
    private Panel cusView, cusBody, cusBar;
    private int cusMaxOffset;

    private void BuildCustomPage()
    {
        pnlCustom = new Panel();
        pnlCustom.Location = new Point(CX, CY);
        pnlCustom.Size = new Size(CW, CH);
        MakeGlassPanel(pnlCustom);
        pnlCustom.Visible = false;
        Controls.Add(pnlCustom);

        pnlCustom.Controls.Add(MakeLabel("自定义画质", 24, 14, 300, 30, true, 13f, Ink));
        Label cusDesc = MakeLabel("画面与插帧 + 42 项引擎开关，滚轮上下滑。保存以启动器这套为准；F1 改了这里会同步显示。", 24, 46, CW - 340, 18, false, 8.5f, Dim);
        cusDesc.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        pnlCustom.Controls.Add(cusDesc);

        cusView = new Panel();
        cusView.Location = new Point(8, 72);
        cusView.Size = new Size(CW - 18, CH - 132);
        cusView.BackColor = Color.Transparent;
        SetDb(cusView);
        pnlCustom.Controls.Add(cusView);

        cusBody = new Panel();
        cusBody.Location = new Point(0, 0);
        cusBody.Size = new Size(Math.Max(320, cusView.ClientSize.Width - 4), 0);
        cusBody.BackColor = Color.Transparent;
        SetDb(cusBody);
        cusView.Controls.Add(cusBody);

        cusCards = new List<Rectangle>();
        cusRowBands = new List<Rectangle>();
        List<ComboBox> cusList = new List<ComboBox>();

        int bodyW = cusView.ClientSize.Width - 14;
        // 第一块：画面与插帧（原来单独一页，现在并到自定义画质最上面）
        int vy = 2;
        int vRows = 5;
        cusCards.Add(new Rectangle(4, vy, bodyW, 44 + vRows * 36 + 4));
        cusBody.Controls.Add(MakeLabel("画面与插帧", 20, vy + 13, 300, 22, true, 10f, (lightMode ? Color.FromArgb(56, 52, 68) : Color.FromArgb(200, 184, 252))));
        int ry0 = vy + 42;
        string[] vTitles = new string[] { "渲染分辨率", "DLSS", "插帧倍数", "插帧类型", "帧率上限" };
        string[] vHints = new string[] {
            "显卡渲多少像素再放大，越高越清晰、越吃显存",
            "AI 放大画面：画质优先最清，性能优先最流畅",
            "两帧之间补画面，倍数越高越顺，显存和延迟也越吃",
            "NVIDIA 40/50 系用 DLSS；20/30 系或 A 卡用 AMD FSR 3/4",
            "1000 = 不锁帧；锁 60 更省电也更稳"
        };
        cbRes = MakeCombo(190, ry0, 262, 26);
        foreach (string s in VResLabels) cbRes.Items.Add(s);
        cbDlss = MakeCombo(190, ry0 + 36, 262, 26);
        foreach (string s in VDlssLabels) cbDlss.Items.Add(s);
        cbFg = MakeCombo(190, ry0 + 72, 262, 26);
        foreach (string s in VFgLabels) cbFg.Items.Add(s);
        cbFgType = MakeCombo(190, ry0 + 108, 262, 26);
        foreach (string s in VFgTypeLabels) cbFgType.Items.Add(s);
        tbVideoFps = MakeBox(190, ry0 + 144, 100, 26, false, false);
        for (int i = 0; i < vRows; i++)
        {
            cusBody.Controls.Add(MakeLabel(vTitles[i], 20, ry0 + i * 36 + 5, 166, 20, false, 9f, Ink));
            cusBody.Controls.Add(MakeLabel(vHints[i], 470, ry0 + i * 36 + 6, bodyW - 484, 20, false, 8.1f, Dim));
            cusRowBands.Add(new Rectangle(14, ry0 + i * 36 + 2, bodyW - 24, 32));
        }
        cusBody.Controls.Add(cbRes);
        cusBody.Controls.Add(cbDlss);
        cusBody.Controls.Add(cbFg);
        cusBody.Controls.Add(cbFgType);
        cusBody.Controls.Add(tbVideoFps);
        DressInput(cusBody, tbVideoFps);
        int y = vy + 44 + vRows * 36 + 4 + 8;

        // 贴图与显存三项（原来在设置页，搬到这里和画质放一起）
        int texY = y;
        int texH = 44 + 4 * 36 + 4;
        cusCards.Add(new Rectangle(4, texY, bodyW, texH));
        cusBody.Controls.Add(MakeLabel("贴图与显存", 20, texY + 13, 300, 22, true, 10f, (lightMode ? Color.FromArgb(56, 52, 68) : Color.FromArgb(200, 184, 252))));
        int texRowY = texY + 42;
        cusRowBands.Add(new Rectangle(14, texRowY + 2, bodyW - 24, 32));
        cusRowBands.Add(new Rectangle(14, texRowY + 38, bodyW - 24, 32));
        cusRowBands.Add(new Rectangle(14, texRowY + 74, bodyW - 24, 32));

        cusBody.Controls.Add(MakeLabel("纹理预算", 20, texRowY + 5, 166, 20, false, 9f, Ink));
        tbTexRoom = MakeBox(190, texRowY, 96, 26, false, false);
        tbTexRoom.Text = texRoom;
        Button trApply = MakeBtn("应用", 296, texRowY - 1, 70, 28, 0);
        trApply.Click += delegate { SaveTexRoom(); };
        tbTexRoom.Leave += delegate { if (!syncingSettings) SaveTexRoom(); };
        cusBody.Controls.Add(tbTexRoom);
        DressInput(cusBody, tbTexRoom);
        cusBody.Controls.Add(trApply);
        cusBody.Controls.Add(MakeLabel("贴图最多占多少显存%；空=自动，8G 卡开插帧建议 74（50–97）", 398, texRowY + 8, bodyW - 412, 20, false, 8.1f, Dim));

        cusBody.Controls.Add(MakeLabel("上传限时", 20, texRowY + 43, 166, 20, false, 9f, Ink));
        tbStage = MakeBox(190, texRowY + 36, 96, 26, false, false);
        tbStage.Text = stageMs;
        Button stApply = MakeBtn("应用", 296, texRowY + 35, 70, 28, 0);
        stApply.Click += delegate { SaveStage(); };
        tbStage.Leave += delegate { if (!syncingSettings) SaveStage(); };
        cusBody.Controls.Add(tbStage);
        DressInput(cusBody, tbStage);
        cusBody.Controls.Add(stApply);
        cusBody.Controls.Add(MakeLabel("每帧最多花多少毫秒传贴图；空=32，太大单帧超 100ms 插帧会被关（4–400）", 398, texRowY + 48, bodyW - 412, 20, false, 8.1f, Dim));

        cusBody.Controls.Add(MakeLabel("纹理加载", 20, texRowY + 79, 166, 20, false, 9f, Ink));
        cbLevels = MakeCombo(190, texRowY + 72, 130, 26);
        cbLevels.Items.Add("自动");
        cbLevels.Items.Add("全部加载");
        cbLevels.Items.Add("按需加载");
        cbLevels.SelectedIndex = levels == "0" ? 1 : (levels == "1" ? 2 : 0);
        Button lvApply = MakeBtn("应用", 330, texRowY + 71, 70, 28, 0);
        lvApply.Click += delegate { SaveLevels(); };
        cbLevels.SelectedIndexChanged += delegate { if (!syncingSettings) SaveLevels(); };
        cusBody.Controls.Add(cbLevels);
        cusBody.Controls.Add(lvApply);
        cusBody.Controls.Add(MakeLabel("全部=一次进显存更清晰；按需=省显存，新区域糊一下（8G 卡选按需）", 398, texRowY + 88, bodyW - 412, 20, false, 8.1f, Dim));

        // 显存预算（MB）：这是引擎的 VICTORY_VRAM_BUDGET_MB，决定纹理池能有多大。
        // 留空 = 按显卡自动算（约 90%）；引擎自己的默认只有 6144，15.9G 的卡会被当成小卡，
        // 显存和 GPU 都吃不满、帧率明显偏低。
        cusRowBands.Add(new Rectangle(14, texRowY + 110, bodyW - 24, 32));
        cusBody.Controls.Add(MakeLabel("显存预算", 20, texRowY + 113, 166, 20, false, 9f, Ink));
        tbVram = MakeBox(190, texRowY + 108, 96, 26, false, false);
        tbVram.Text = vramBudget;
        Button vmApply = MakeBtn("应用", 296, texRowY + 107, 70, 28, 0);
        vmApply.Click += delegate { SaveVramBudget(); };
        tbVram.Leave += delegate { if (!syncingSettings) SaveVramBudget(); };
        cusBody.Controls.Add(tbVram);
        DressInput(cusBody, tbVram);
        cusBody.Controls.Add(vmApply);
        cusBody.Controls.Add(MakeLabel("给引擎的显存上限 MB；空=自动（显卡显存约 90%），填 2/3 显存也能留余量（2048 起）", 398, texRowY + 116, bodyW - 412, 20, false, 8.1f, Dim));
        y = texY + texH + 6;

        // 实验开关：上游 11.29 之后新加的几项，写进 extra-switches.txt，下次启动生效
        int expY = y;
        int expH = 44 + 5 * 36 + 8;
        cusCards.Add(new Rectangle(4, expY, bodyW, expH));
        cusBody.Controls.Add(MakeLabel("实验开关", 20, expY + 13, 300, 22, true, 10f, (lightMode ? Color.FromArgb(56, 52, 68) : Color.FromArgb(200, 184, 252))));
        Dictionary<string, string> curExtra = new Dictionary<string, string>();
        ParseExtra(extraSwitches, curExtra);
        string[] expLabels = new string[] {
            "波形折叠", "渲染目标别名", "懒生成彩色孪生", "新描述符分配器", "NaN 清理"
        };
        string[] expHints = new string[] {
            "把计算着色器按 64 路折叠；新卡更快，老卡会掉帧。默认关",
            "允许渲染目标复用同一块显存；画面出块状色块时设成关",
            "深度贴图等用到才配彩色副本；出块状色块时设成关",
            "用新的位图式槽分配器；花屏/丢 draw 时设成关",
            "把着色器写出的 NaN 归零；脸上/空气里出现黑斑时设成开"
        };
        cusExpCombos = new List<ComboBox>();
        for (int ei = 0; ei < 5; ei++)
        {
            int ry2 = expY + 42 + ei * 36;
            cusRowBands.Add(new Rectangle(14, ry2 + 2, bodyW - 24, 32));
            cusBody.Controls.Add(MakeLabel(expLabels[ei], 20, ry2 + 5, 166, 20, false, 9f, Ink));

            ComboBox ecb = new NoWheelCombo();
            ecb.DropDownStyle = ComboBoxStyle.DropDownList;
            ecb.Location = new Point(190, ry2);
            ecb.Size = new Size(130, 26);
            ecb.BackColor = lightMode ? Color.FromArgb(255, 255, 255) : Color.FromArgb(38, 30, 62);
            ecb.ForeColor = Ink;
            ecb.FlatStyle = FlatStyle.Flat;
            ecb.Font = UI(8.5f);
            ecb.Cursor = Cursors.Hand;
            ecb.Items.Add("跟随引擎");
            ecb.Items.Add("开");
            ecb.Items.Add("关");
            string cv = curExtra.ContainsKey(ExpKeys[ei]) ? curExtra[ExpKeys[ei]] : "";
            ecb.SelectedIndex = cv == "1" ? 1 : (cv == "0" ? 2 : 0);
            ecb.Tag = ExpKeys[ei];
            cusBody.Controls.Add(ecb);
            cusExpCombos.Add(ecb);

            cusBody.Controls.Add(MakeLabel(expHints[ei], 398, ry2 + 8, bodyW - 412, 20, false, 8.1f, Dim));
        }
        foreach (ComboBox ecb in cusExpCombos)
        {
            ecb.SelectedIndexChanged += delegate (object s2, EventArgs e2)
            {
                ComboBox c2 = (ComboBox)s2;
                if (c2.Tag == null) return;
                string key = (string)c2.Tag;
                string val = c2.SelectedIndex == 1 ? "1" : (c2.SelectedIndex == 2 ? "0" : "");
                SetExtraSwitch(key, val);
                status = "实验开关已写进 extra-switches.txt：" + key + (val == "" ? "（跟随引擎）" : "=" + val) + "，下次启动生效";
                Log(status);
                Invalidate();
            };
        }
        y = expY + expH + 10;

        List<string[]> rows = CusRows();
        List<List<string[]>> groups = new List<List<string[]>>();
        List<string> titles = new List<string>();
        foreach (string[] r in rows)
        {
            if (r[1] == "") { groups.Add(new List<string[]>()); titles.Add(r[0]); continue; }
            if (groups.Count == 0) { groups.Add(new List<string[]>()); titles.Add(""); }
            groups[groups.Count - 1].Add(r);
        }

        for (int gi = 0; gi < groups.Count; gi++)
        {
            int h = 44 + groups[gi].Count * 40 + 4;
            Rectangle card = new Rectangle(4, y, bodyW, h);
            cusCards.Add(card);
            cusBody.Controls.Add(MakeLabel(titles[gi], 20, y + 13, 300, 22, true, 10f, (lightMode ? Color.FromArgb(56, 52, 68) : Color.FromArgb(200, 184, 252))));
            int ry = y + 42;
            foreach (string[] r in groups[gi])
            {
                cusRowBands.Add(new Rectangle(14, ry + 2, bodyW - 24, 36));
                cusBody.Controls.Add(MakeLabel(r[0], 20, ry + 7, 166, 20, false, 9f, Ink));

                string[] names; string[] values;
                CusParse(r[2], out names, out values);
                ComboBox cb = new NoWheelCombo();
                cb.DropDownStyle = ComboBoxStyle.DropDownList;
                cb.Location = new Point(190, ry);
                cb.Size = new Size(198, 26);
                cb.BackColor = lightMode ? Color.FromArgb(255, 255, 255) : Color.FromArgb(38, 30, 62);
                cb.ForeColor = Ink;
                cb.FlatStyle = FlatStyle.Flat;
                cb.Font = UI(8.5f);
                cb.Cursor = Cursors.Hand;
                cb.Tag = new string[] { r[1], r[2] };
                foreach (string s in names) cb.Items.Add(s);
                cusBody.Controls.Add(cb);
                cusList.Add(cb);

                string hh = r[3];
                if (hh.Length > 44)
                {
                    int cut = hh.LastIndexOfAny(new char[] { '。', '，', '；' }, 43);
                    hh = cut > 10 ? hh.Substring(0, cut + 1) : (hh.Substring(0, 43) + "…");
                }
                cusBody.Controls.Add(MakeLabel(hh, 398, ry + 8, bodyW - 412, 20, false, 8.1f, Dim));
                ry += 40;
            }
            y += h + 10;
        }
        cusBody.Size = new Size(bodyW + 10, y + 6);
        // 右侧说明文字跟随窗口宽度伸缩；窗口缩到最小或放大都不会被切掉/压到别的控件上。
        foreach (Control c in cusBody.Controls)
        {
            if (c is Label && c.Left >= 300)
                c.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        }
        cusBody.Paint += delegate(object s, PaintEventArgs pe)
        {
            foreach (Rectangle rc in cusCards)
                GlassCard(pe.Graphics, new RectangleF(rc.X, rc.Y, rc.Width, rc.Height), 16f, 34);
            // 每行一条浅紫底 + 细描边：日光版整页太白，字和控件会“飘”在一起看不清
            pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (Rectangle rb in cusRowBands)
            {
                using (GraphicsPath p = RoundRect(new RectangleF(rb.X, rb.Y, rb.Width, rb.Height), 8))
                {
                    using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(242, 236, 250) : Color.FromArgb(16, 255, 255, 255)))
                        pe.Graphics.FillPath(b, p);
                    if (lightMode)
                        using (Pen pen = new Pen(Color.FromArgb(84, 168, 152, 200), 1f))
                            pe.Graphics.DrawPath(pen, p);
                }
            }
        };
        cusBoxes = cusList.ToArray();
        // 42 项开关也即时同步：选中就写 victory-settings.txt，F1 打开时读同一份
        foreach (ComboBox cb in cusBoxes)
            cb.SelectedIndexChanged += delegate { SaveCustom(); };

        // 细滚动条（自绘，鼠标可拖）
        cusBar = new Panel();
        cusBar.Size = new Size(8, cusView.ClientSize.Height);
        cusBar.Location = new Point(cusView.ClientSize.Width - 10, 0);
        cusBar.BackColor = Color.Transparent;
        cusView.Controls.Add(cusBar);
        cusBar.BringToFront();
        cusBar.Paint += delegate(object s, PaintEventArgs pe)
        {
            pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int vh = cusView.ClientSize.Height;
            using (SolidBrush tr = new SolidBrush(G(40)))
                pe.Graphics.FillRectangle(tr, new RectangleF(2, 0, 4, vh));
            if (cusMaxOffset <= 0) return;
            double ratio = (double)vh / (vh + cusMaxOffset);
            int th = Math.Max(42, (int)(vh * ratio));
            int ty = 0;
            if (cusMaxOffset > 0) ty = (int)((vh - th) * (cusOffset / cusMaxOffset));
            using (GraphicsPath p = RoundRect(new RectangleF(1.6f, ty, 4.8f, th), 2.4f))
            using (SolidBrush br = new SolidBrush(lightMode ? Color.FromArgb(190, 138, 134, 152) : Color.FromArgb(190, 190, 170, 255)))
                pe.Graphics.FillPath(br, p);
        };
        cusBar.MouseDown += delegate(object s, MouseEventArgs me) { cusBar.Tag = me.Y; };
        cusBar.MouseMove += delegate(object s, MouseEventArgs me)
        {
            if (me.Button != MouseButtons.Left || cusBar.Tag == null || cusMaxOffset <= 0) return;
            int vh = cusView.ClientSize.Height;
            int th = Math.Max(42, (int)(vh * ((double)vh / (vh + cusMaxOffset))));
            int span = Math.Max(1, vh - th);
            int dy = me.Y - (int)cusBar.Tag;
            cusBar.Tag = me.Y;
            cusOffsetTarget = Math.Max(0, Math.Min(cusMaxOffset, cusOffsetTarget + dy * (double)cusMaxOffset / span));
        };
        cusBar.MouseUp += delegate { cusBar.Tag = null; };

        // 滚轮统一在 WndProc 里处理，滚轮区（cusView）内滚它自己
        Panel fade = new Panel();
        fade.Size = new Size(cusView.ClientSize.Width, 30);
        fade.Location = new Point(0, cusView.ClientSize.Height - 30);
        fade.BackColor = Color.Transparent;
        fade.Paint += delegate(object s, PaintEventArgs pe)
        {
            using (LinearGradientBrush b = new LinearGradientBrush(
                new Rectangle(0, 0, fade.Width, fade.Height),
                lightMode ? Color.FromArgb(0, 243, 239, 252) : Color.FromArgb(0, 12, 8, 26),
                lightMode ? Color.FromArgb(170, 243, 239, 252) : Color.FromArgb(150, 12, 8, 26), 90f))
                pe.Graphics.FillRectangle(b, 0, 0, fade.Width, fade.Height);
        };
        fade.Enabled = false;
        cusView.Controls.Add(fade);
        fade.BringToFront();

        EnsureCusAnim();

        int by = CH - 50;
        Button save = MakeBtn("保存并应用", 24, by, 120, 36, 0);
        save.Click += delegate { SaveCustom(); };
        Button lean = MakeBtn("省内存", 152, by, 88, 36, 1);
        lean.Click += delegate { ApplyCusPreset(0); };
        Button bal = MakeBtn("均衡", 248, by, 88, 36, 1);
        bal.Click += delegate { ApplyCusPreset(1); };
        Button pretty = MakeBtn("画质", 344, by, 88, 36, 1);
        pretty.Click += delegate { ApplyCusPreset(2); };
        Button restore = MakeBtn("还原 F1 设置", 440, by, 116, 36, 2);
        restore.Click += delegate { RestoreF1Defaults(); };
        // 这一页的配置直接进游戏
        Button launch = MakeBtn("用这套配置进游戏", 564, by, 150, 36, 0);
        launch.Click += delegate
        {
            SaveCustom();
            RunGame();
        };
        Button back = MakeBtn("回到首页", 722, by, 110, 36, 1);
        back.Click += delegate { SetPage(0); };
        pnlCustom.Controls.Add(save);
        pnlCustom.Controls.Add(lean);
        pnlCustom.Controls.Add(bal);
        pnlCustom.Controls.Add(pretty);
        pnlCustom.Controls.Add(restore);
        pnlCustom.Controls.Add(launch);
        pnlCustom.Controls.Add(back);

        lblCusTip = MakeLabel("", CW - 330, 46, 250, 20, false, 8f, Color.FromArgb(240, 190, 130));
        pnlCustom.Controls.Add(lblCusTip);
        // 上下翻页按钮：滚轮路由不靠谱的时候（焦点在别的控件上）也能翻到最下面的实验开关
        Button cusUp = MakeBtn("▲", CW - 66, 44, 28, 22, 1);
        cusUp.Font = UI(9f);
        cusUp.Click += delegate { ScrollCusDirect(3); };
        Button cusDn = MakeBtn("▼", CW - 34, 44, 28, 22, 1);
        cusDn.Font = UI(9f);
        cusDn.Click += delegate { ScrollCusDirect(-3); };
        pnlCustom.Controls.Add(cusUp);
        pnlCustom.Controls.Add(cusDn);
        RefreshCustomUi();
        ApplyCusOffset();
    }

    private void EnsureCusAnim()
    {
        if (cusAnim != null) return;
        cusAnim = new System.Windows.Forms.Timer();
        cusAnim.Interval = 16;
        cusAnim.Tick += delegate
        {
            double d = cusOffsetTarget - cusOffset;
            if (Math.Abs(d) < 1.2) { cusOffset = cusOffsetTarget; cusAnim.Stop(); }
            else cusOffset += d * 0.22;
            ApplyCusOffset();
        };
    }

    private void StartCusAnim()
    {
        EnsureCusAnim();
        if (cusAnim != null) cusAnim.Start();
    }

    private void ApplyCusOffset()
    {
        if (cusBody == null || cusView == null) return;
        try { cusMaxOffset = Math.Max(0, cusBody.Height - cusView.ClientSize.Height); } catch { return; }
        if (cusOffset > cusMaxOffset) { cusOffset = cusMaxOffset; cusOffsetTarget = cusMaxOffset; }
        cusBody.Location = new Point(0, -(int)cusOffset);
        if (cusBar != null) cusBar.Invalidate();
    }

    private List<string[]> CusRows()
    {
        List<string[]> list = new List<string[]>();
        foreach (string raw in CusTable.Split('\n'))
        {
            string t = raw.Trim();
            if (t == "") continue;
            if (t.StartsWith("#")) { list.Add(new string[] { t.Substring(1), "", "", "" }); continue; }
            int a1 = t.IndexOf('|');
            if (a1 < 0) continue;
            int a2 = t.IndexOf('|', a1 + 1);
            int a3 = t.LastIndexOf('|');
            if (a2 < 0 || a3 <= a2) continue;
            list.Add(new string[] { t.Substring(0, a1), t.Substring(a1 + 1, a2 - a1 - 1), t.Substring(a2 + 1, a3 - a2 - 1), t.Substring(a3 + 1) });
        }
        return list;
    }

    private static void CusParse(string spec, out string[] names, out string[] values)
    {
        string[] parts = spec.Split('|');
        names = new string[parts.Length];
        values = new string[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            int eq = parts[i].IndexOf('=');
            if (eq < 0) { names[i] = parts[i]; values[i] = ""; }
            else { names[i] = parts[i].Substring(0, eq); values[i] = parts[i].Substring(eq + 1); }
        }
    }

    private void RefreshCustomUi()
    {
        if (cusBoxes == null) return;
        bool syncOld = syncingSettings;
        syncingSettings = true;
        try
        {
        Dictionary<string, string> cur = ReadPairs(SettingsPath());
        if (cusStart == null || cusStart.Length != cusBoxes.Length) cusStart = new int[cusBoxes.Length];
        for (int i = 0; i < cusBoxes.Length; i++)
        {
            if (cusBoxes[i] == null) continue;
            string[] tag = (string[])cusBoxes[i].Tag;
            string[] names; string[] values;
            CusParse(tag[1], out names, out values);
            string now = cur.ContainsKey(tag[0]) ? cur[tag[0]].Trim() : "";
            int at = 0;
            for (int k = 0; k < values.Length; k++) if (values[k] == now) { at = k; break; }
            cusBoxes[i].SelectedIndex = at;
            cusStart[i] = at;
        }
        }
        finally { syncingSettings = syncOld; }
    }

    // ================= 日志 / 终端页 =================
    private void BuildLogPage()
    {
        pnlLog = new Panel();
        pnlLog.Location = new Point(CX, CY);
        pnlLog.Size = new Size(CW, CH);
        MakeGlassPanel(pnlLog);
        pnlLog.Visible = false;
        Controls.Add(pnlLog);

        pnlLog.Controls.Add(MakeLabel("终端 · 运行日志", 24, 14, 300, 30, true, 13f, Ink));
        pnlLog.Controls.Add(MakeLabel("引擎每一行都收在这里：红色=危险，橙色=警告。一局结束自动给结论。", 24, 46, CW - 60, 18, false, 8.5f, Dim));
        lblRunHead = MakeLabel("", 24, 72, CW - 60, 18, false, 8.5f, Color.FromArgb(190, 180, 220));
        pnlLog.Controls.Add(lblRunHead);
        lblDiag = MakeLabel("", 24, 94, CW - 56, 92, false, 8.5f, Color.FromArgb(235, 195, 145));
        pnlLog.Controls.Add(lblDiag);

        // 终端输出框：改成圆角 + 浅紫底（以前是方角 FixSingle 的白框，日光版尤其扎眼）
        Panel runBox = new Panel();
        runBox.Location = new Point(24, 196);
        runBox.Size = new Size(CW - 52, CH - 196 - 66);
        runBox.BackColor = Color.Transparent;
        runBox.Paint += delegate(object s, PaintEventArgs pe)
        {
            pe.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF rc = new RectangleF(0.5f, 0.5f, runBox.Width - 1f, runBox.Height - 1f);
            using (GraphicsPath p = RoundRect(rc, 14f))
            {
                using (SolidBrush b = new SolidBrush(lightMode ? Color.FromArgb(244, 238, 251) : Color.FromArgb(26, 16, 46)))
                    pe.Graphics.FillPath(b, p);
                using (Pen pen = new Pen(lightMode ? Color.FromArgb(178, 168, 208) : Color.FromArgb(70, 255, 255, 255), 1f))
                    pe.Graphics.DrawPath(pen, p);
            }
        };
        rtbRun = new RichTextBox();
        rtbRun.Location = new Point(10, 10);
        rtbRun.Size = new Size(runBox.Width - 20, runBox.Height - 20);
        rtbRun.BackColor = lightMode ? Color.FromArgb(244, 238, 251) : Color.FromArgb(26, 16, 46);
        rtbRun.ForeColor = lightMode ? Color.FromArgb(44, 32, 72) : Color.FromArgb(226, 220, 244);
        rtbRun.BorderStyle = BorderStyle.None;
        rtbRun.ReadOnly = true;
        rtbRun.WordWrap = false;
        rtbRun.ScrollBars = RichTextBoxScrollBars.Vertical;
        rtbRun.Font = new Font("Consolas", 10f);
        runBox.Controls.Add(rtbRun);
        pnlLog.Controls.Add(runBox);

        Button re = MakeBtn("重新分析本局", 24, CH - 54, 140, 34, 0);
        re.Click += delegate { RefreshRunView(true); };
        Button cp = MakeBtn("复制全文", 176, CH - 54, 110, 34, 1);
        cp.Click += delegate
        {
            try { Clipboard.SetText(RunTailText(20000)); status = "日志已复制"; Invalidate(); } catch { }
        };
        Button op = MakeBtn("打开日志目录", 298, CH - 54, 140, 34, 1);
        op.Click += delegate
        {
            string d = Path.GetDirectoryName(RunLogPath());
            if (Directory.Exists(d)) Process.Start("explorer.exe", d);
        };
        Button home = MakeBtn("回首页", 450, CH - 54, 100, 34, 1);
        home.Click += delegate { SetPage(0); };
        foreach (Control c in new Control[] { re, cp, op, home }) pnlLog.Controls.Add(c);

        tmrLog = new System.Windows.Forms.Timer();
        tmrLog.Interval = 1200;
        tmrLog.Tick += delegate
        {
            bool running = GameRunning();
            if (page == 5) RefreshRunView(false);
            // 4.4.4：首页有个小终端，跟着这条定时器 1.2 秒刷一次
            else if (page == 0) Invalidate();
            if (logWasRunning && !running && !runAnalyzed)
            {
                runAnalyzed = true;
                string an = AnalyzeRun();
                Log("本局分析：" + an.Replace("\r\n", " / "));
                try
                {
                    File.AppendAllText(RunLogPath(),
                        "\r\n========== 本局分析（启动器自动加的）==========\r\n" + an + "\r\n",
                        new UTF8Encoding(false));
                }
                catch { }
                if (page == 5) RefreshRunView(true);
            }
            logWasRunning = running;
        };
        tmrLog.Start();
    }

    // ================= 修改器页（终端下面） =================
    private void BuildTrainerPage()
    {
        pnlTrainer = new Panel();
        pnlTrainer.Location = new Point(CX, CY);
        pnlTrainer.Size = new Size(CW, CH);
        MakeGlassPanel(pnlTrainer);
        pnlTrainer.Visible = false;
        Controls.Add(pnlTrainer);

        pnlTrainer.Controls.Add(MakeLabel("修改器", 24, 12, 260, 30, true, 13f, Ink));
        pnlTrainer.Controls.Add(MakeLabel("用法：启动游戏 → 点【手动注入】→ 回游戏按 F8 打开菜单。",
            24, 44, CW - 48, 20, false, 9f, Dim));

        // 4.4.4：F5 游戏内菜单整块下线。它要装上游 mod-sdk，实测一装就 device removed，
        // 从 1.9 到现在一直是闪退根源；修改器只保留 F8 注入式这一条路。

        // ---- 区块二：F8 注入式 ----
        Panel cardB = new Panel();
        cardB.Location = new Point(24, 74);
        cardB.Size = new Size(CW - 48, 176);
        MakeGlassPanel(cardB);
        pnlTrainer.Controls.Add(cardB);

        cardB.Controls.Add(MakeLabel("GTAVI Master · F8", 18, 10, 300, 26, true, 10.5f, Ink));
        cardB.Controls.Add(MakeLabel("注入式：这一局游戏起来后点【手动注入】，回游戏按 F8 打开菜单（启动器已把 F8 映射成 Insert）。",
            18, 38, cardB.Width - 36, 20, false, 8.6f, Dim));

        lblTrainerState = MakeLabel("游戏未启动", 18, 64, cardB.Width - 36, 20, false, 8.8f, Dim);
        cardB.Controls.Add(lblTrainerState);

        Button start = MakeBtn("启动游戏", 18, 96, 120, 34, 0);
        start.Click += delegate { RunGame(); };
        Button inject = MakeBtn("手动注入", 150, 96, 120, 34, 1);
        inject.Click += delegate { OpenTrainer(); };
        Button detach = MakeBtn("卸载修改器", 282, 96, 120, 34, 2);
        detach.Click += delegate { DetachTrainer(); };
        Button loader = MakeBtn("打开加载器", 414, 96, 120, 34, 1);
        loader.Click += delegate { OpenTrainerGui(); };
        foreach (Control c in new Control[] { start, inject, detach, loader }) cardB.Controls.Add(c);

        Button back = MakeBtn("回首页", 24, CH - 54, 100, 34, 1);
        back.Click += delegate { SetPage(0); };
        pnlTrainer.Controls.Add(back);

        EnsureTrainerLua();
        RefreshTrainerUi();
    }

    // ===== CheatMenuMod（F5 菜单）安装与状态 =====
    private string CheatMenuSourceDir()
    {
        return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "tools", "cheatmenu");
    }

    private string VictoryModsDir()
    {
        string root = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(root)) root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "victory", "mods");
    }

    private bool CheatMenuInstalled()
    {
        string m = VictoryModsDir();
        return File.Exists(Path.Combine(m, "gta6-mod-sdk.dll"))
            && File.Exists(Path.Combine(m, "gta6-mod-sdk", "CheatMenuMod.dll"));
    }

    private void InstallCheatMenu()
    {
        string src = CheatMenuSourceDir();
        string sdk = Path.Combine(src, "gta6-mod-sdk.dll");
        string mod = Path.Combine(src, "gta6-mod-sdk", "CheatMenuMod.dll");
        if (!File.Exists(sdk) || !File.Exists(mod))
        {
            status = "修改器没打包：缺 tools\\cheatmenu（重新解压完整包）";
            Log("CheatMenu 源缺失：" + src);
            Invalidate();
            return;
        }
        try
        {
            string mods = VictoryModsDir();
            Directory.CreateDirectory(Path.Combine(mods, "gta6-mod-sdk"));
            File.Copy(sdk, Path.Combine(mods, "gta6-mod-sdk.dll"), true);
            File.Copy(mod, Path.Combine(mods, "gta6-mod-sdk", "CheatMenuMod.dll"), true);
            status = "修改器已装到游戏：重启游戏后按 F5 打开";
            Log("安装 CheatMenuMod → " + mods);
        }
        catch (Exception ex)
        {
            status = "安装失败：" + ex.Message;
            Log(status);
        }
        RefreshTrainerUi();
        Invalidate();
    }

    private void UninstallCheatMenu()
    {
        try
        {
            string mods = VictoryModsDir();
            string sdk = Path.Combine(mods, "gta6-mod-sdk.dll");
            string dir = Path.Combine(mods, "gta6-mod-sdk");
            if (File.Exists(sdk)) File.Delete(sdk);
            string cm = Path.Combine(dir, "CheatMenuMod.dll");
            if (File.Exists(cm)) File.Delete(cm);
            status = "修改器已卸载（重启游戏后不再加载）";
            Log("卸载 CheatMenuMod");
        }
        catch (Exception ex)
        {
            status = "卸载失败：" + ex.Message;
            Log(status);
        }
        RefreshTrainerUi();
        Invalidate();
    }

    private void OpenCheatMenuLog()
    {
        string log = Path.Combine(VictoryModsDir(), "gta6-mod-sdk", "gta6-mod-sdk.log");
        if (!File.Exists(log))
        {
            status = "还没有日志：装好后进一次游戏才会生成";
            Invalidate();
            return;
        }
        try { Process.Start("notepad.exe", "\"" + log + "\""); } catch (Exception ex) { Log("打开修改器日志失败：" + ex.Message); }
    }

    private bool TrainerGameReady()
    {
        if (!GameWindowUp())
        {
            MessageBox.Show(this, "请先启动游戏，进入单机剧情，等游戏窗口出来后再改。\r\n现在点了不会生效。",
                "修改器还没准备好", MessageBoxButtons.OK, MessageBoxIcon.Information);
            status = "修改器：先启动游戏再改";
            Invalidate();
            return false;
        }
        int currentPid = GameVictoryPid();
        if (trainerPid <= 0 || (currentPid > 0 && trainerPid != currentPid))
        {
            MessageBox.Show(this, "游戏已经启动，但修改器还没注入到当前这局。\r\n先点上面的【手动注入】，注入成功后再改数值。",
                "修改器还没注入", MessageBoxButtons.OK, MessageBoxIcon.Information);
            status = "修改器：先点手动注入";
            Invalidate();
            return false;
        }
        return true;
    }

    private void RefreshTrainerUi()
    {
        if (lblTrainerState != null)
        {
            bool running = GameWindowUp();
            bool injected = running && trainerPid > 0 && trainerPid == GameVictoryPid();
            lblTrainerState.Text = injected
                ? "本局已注入（PID " + trainerPid + "）· 回游戏按 F8 打开菜单"
                : running
                    ? "游戏窗口已出现 · 还没注入，点【手动注入】"
                    : "游戏未启动 · 先点【启动游戏】，进入单机剧情后再注入";
            lblTrainerState.ForeColor = running ? Color.FromArgb(120, 220, 150) : Color.FromArgb(240, 170, 110);
        }
        if (lblCheatState != null)
        {
            bool on = CheatMenuInstalled();
            lblCheatState.Text = on
                ? "已安装 · 重启游戏后按 F5 打开菜单"
                : "未安装 · 点【安装到游戏】，重启游戏后按 F5";
            lblCheatState.ForeColor = on ? Color.FromArgb(120, 220, 150) : Color.FromArgb(240, 170, 110);
        }
    }

    private void DetachTrainer()
    {
        int pid = GameVictoryPid();
        if (pid <= 0)
        {
            status = "游戏没启动，没东西可卸载";
            Invalidate();
            return;
        }
        string dir = TrainerDir();
        string cli = Path.Combine(dir, "gta6master-cli.exe");
        if (!File.Exists(cli)) { status = "缺 tools\\gta6master\\gta6master-cli.exe"; Invalidate(); return; }
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(cli, "detach " + pid);
            psi.WorkingDirectory = dir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            Process p = Process.Start(psi);
            string said = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(8000);
            status = p.ExitCode == 0 ? "修改器已卸载" : "卸载失败：" + said.Trim();
            if (p.ExitCode == 0) trainerPid = 0;
        }
        catch (Exception ex) { status = "卸载失败：" + ex.Message; }
        Log(status);
        Invalidate();
    }

    private string TrainerCmdPath()
    {
        string root = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrEmpty(root)) root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "gta6master", "launcher_cmd.txt");
    }

    private void WriteTrainerCommand(string line)
    {
        try
        {
            EnsureTrainerLua();
            string f = TrainerCmdPath();
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            File.WriteAllText(f, "seq=" + Environment.TickCount + "\r\n" + line + "\r\n", new UTF8Encoding(false));
            status = "已同步给游戏内修改器：" + line;
            Log("修改器命令：" + line);
            Invalidate();
        }
        catch (Exception ex)
        {
            status = "修改器命令写入失败：" + ex.Message;
            Log(status);
            Invalidate();
        }
    }

    private void EnsureTrainerLua()
    {
        try
        {
            string root = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrEmpty(root)) root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dir = Path.Combine(root, "gta6master", "scripts");
            Directory.CreateDirectory(dir);
            string script = @"
local cmdPath = [[__LAUNCHER_CMD__]]
local last = ''
local function n(hash, sig, args, cb)
  gta6master.native.invoke(hash, sig, args, cb or function() end)
end
local function ped(cb)
  n('0x2DFE46C8D8A0DAA1', { args = { 'int32' }, returns = 'ped' }, { 0 }, function(ok, p)
    if not ok or not p then return end
    if p[1] == 0 and p[2] == 0 then return end
    cb(p)
  end)
end
gta6master.on_tick(800, function()
  local f = io.open(cmdPath, 'r')
  if not f then return end
  local text = f:read('*a') or ''
  f:close()
  if text == '' or text == last then return end
  last = text
  local c = {}
  for k, v in text:gmatch('([%w_]+)=([^\r\n]+)') do c[k] = v end
  if c['invincible'] then
    ped(function(p)
      n('0x3BD903475A3C78C9', { args = { 'ped', 'bool' }, returns = 'void' }, { p, c['invincible'] == '1' })
    end)
  end
  if c['stamina'] == '1' then
    ped(function(p)
      n('0x76405DE098A97F2F', { args = { 'ped', 'float' }, returns = 'void' }, { p, 1.0 })
    end)
  end
  if c['wanted'] then
    ped(function(p)
      n('0x88C97E5E37D82C5F', { args = { 'ped', 'int32' }, returns = 'void' }, { p, tonumber(c['wanted']) })
    end)
  end
  if c['maxwanted'] then
    n('0x11DC91E6D75B42D3', { args = { 'int32' }, returns = 'void' }, { tonumber(c['maxwanted']) })
  end
  gta6master.log('launcher_sync: ' .. text:gsub('[\r\n]+', ' '))
end)
";
            script = script.Replace("__LAUNCHER_CMD__", TrainerCmdPath());
            // 4.3.21：修改器 Lua 沙箱没有 io/os，启动器内数值同步暂时不可用。
            // 直接删掉同步脚本，避免每次注入都在日志里报 io 错；数值改到游戏内 F8 菜单。
            try { File.Delete(Path.Combine(dir, "xiaomo_launcher_sync.lua")); } catch { }
            try { File.Delete(Path.Combine(dir, "zz_probe.lua")); } catch { }
        }
        catch (Exception ex) { Log("修改器 Lua 写入失败：" + ex.Message); }
    }

    private static int RunLineLevel(string line)
    {
        string t = line.ToLower();
        string[] danger = { "panic", "error=", "failed", "could not", "not found", "crash", "exit code -", "另一个 arena" };
        string[] warn = { "warn", "critical", "exceeded", "skip the present", "over 100", "arena could not", "out of memory", "too old", "outdated" };
        foreach (string k in danger) if (t.Contains(k)) return 2;
        foreach (string k in warn) if (t.Contains(k)) return 1;
        return 0;
    }

    private void AppendRunLine(string line, int level)
    {
        Color c = level == 2 ? (lightMode ? Color.FromArgb(176, 32, 56) : Color.FromArgb(255, 120, 120))
            : (level == 1 ? (lightMode ? Color.FromArgb(170, 96, 20) : Color.FromArgb(255, 190, 110))
            : (lightMode ? Color.FromArgb(70, 56, 104) : Color.FromArgb(196, 192, 210)));
        rtbRun.SelectionStart = rtbRun.TextLength;
        rtbRun.SelectionLength = 0;
        rtbRun.SelectionColor = c;
        rtbRun.AppendText(line);
        rtbRun.SelectionColor = rtbRun.ForeColor;
    }

    private string ReadRunFileTail(int lines)
    {
        try
        {
            string f = string.IsNullOrEmpty(runLogFile) ? RunLogPath() : runLogFile;
            if (!File.Exists(f)) return "";
            string[] arr = File.ReadAllText(f, Encoding.UTF8).Replace("\r", "").Split('\n');
            int from = Math.Max(0, arr.Length - lines);
            StringBuilder sb = new StringBuilder();
            for (int i = from; i < arr.Length; i++) if (arr[i].Trim() != "") sb.AppendLine(arr[i]);
            return sb.ToString().Trim();
        }
        catch { return ""; }
    }

    private void RefreshRunView(bool forceAnalyze)
    {
        if (rtbRun == null) return;
        string all = RunTailText(4000);
        if (all == "（没有任何输出）") all = ReadRunFileTail(4000);   // 本局还没跑：把上一局日志读出来看
        if (all == "") all = "（没有任何输出）";
        bool running = GameRunning();
        int red = 0, orange = 0;
        rtbRun.Clear();
        foreach (string ln in all.Replace("\r", "").Split('\n'))
        {
            if (ln.Trim() == "") continue;
            int lv = RunLineLevel(ln);
            if (lv == 2) red++; else if (lv == 1) orange++;
            AppendRunLine(ln + "\r\n", lv);
        }
        rtbRun.SelectionStart = rtbRun.TextLength;
        rtbRun.ScrollToCaret();
        lblRunHead.Text = (running ? "游戏运行中" : "游戏未运行") + " · 危险 " + red + " 行 · 警告 " + orange + " 行 · " + RunLogPath();
        if (forceAnalyze) lblDiag.Text = AnalyzeRun();
        else if (running) lblDiag.Text = "本局正在进行，结束时自动出结论。";
        else if (red + orange == 0) lblDiag.Text = "这一局没有明显异常。";
        else lblDiag.Text = AnalyzeRun();
    }

    // 游戏一停就把这一局的日志按“危险 / 警告”归一次类，给出人话结论
    private string AnalyzeRun()
    {
        string all = RunTailText(20000);
        if (all == "（没有任何输出）") all = ReadRunFileTail(20000);   // 没在本进程跑过：分析磁盘上那一局
        if (all == "") all = "";
        int arena = 0, skip = 0, slow = 0, vram = 0, crit = 0, mem = 0, panic = 0;
        foreach (string ln in all.Replace("\r", "").Split('\n'))
        {
            string t = ln.ToLower();
            // 预留 8GB 不够时，xmem 会先报 "no room at first"，释放预留后重试成功（有 at=0x 地址）。
            // 这条不是致命错误，4K 下每局都会出现一次，不能算成“内存危险”。
            bool recoveredBigBlock = t.Contains("no room at first") && t.Contains(" at=0x") && t.Contains("spare_given_back=true");
            if (t.Contains("another arena could not be had")) arena++;
            else if (t.Contains("will skip the present")) skip++;
            else if (t.Contains("frame rate over")) slow++;
            else if (t.Contains("exceeded vram budget")) vram++;
            else if (t.Contains("room=\"critical\"") || t.Contains("room=critical")) crit++;
            // 只认真正的提交内存失败。以前把 “refused copies … system-memory side” 这种
            // 解释性 WARN 也算成“内存/贴图预留被拒”，朋友那台 5060 的日志就被误报成危险 1 项。
            else if (!recoveredBigBlock
                && (t.Contains("xmemvirtualalloc refused") || t.Contains("mapping physical pages failed")
                || t.Contains("not enough memory") || t.Contains("out of memory")
                || (t.Contains("error=8") && t.Contains("virtualalloc"))
                || (t.Contains("error=8") && t.Contains("mapping")))) mem++;
            else if (t.Contains("panic")) panic++;
        }
        int danger = arena + skip + mem + panic;
        StringBuilder sb = new StringBuilder();
        sb.Append("本局结论：");
        if (danger + slow + vram + crit == 0)
        {
            sb.Append("没抓到明显异常（日志里没有 arena / 内存 / 卡帧 关键词）。");
            return sb.ToString();
        }
        sb.Append("危险 " + danger + " 项，警告 " + (slow + vram + crit) + " 项。\r\n");
        if (panic > 0) sb.Append("· 危险：引擎 panic ×" + panic + "（这局是崩的，先点工具页【修复打不开】）。\r\n");
        if (arena > 0) sb.Append("· 危险：贴图 arena 要不到 ×" + arena + "（贴图会读成 0、画面停住；把虚拟内存开大）。\r\n");
        if (skip > 0) sb.Append("· 危险：单帧超 100ms 导致插帧跳过呈现 ×" + skip + "（降插帧倍数/分辨率）。\r\n");
        if (mem > 0) sb.Append("· 危险：内存/贴图预留被拒 ×" + mem + "（工具页【虚拟内存 → 64GB】）。\r\n");
        if (vram > 0) sb.Append("· 警告：显存超预算 ×" + vram + "（纹理预算降到 70% 以下）。\r\n");
        if (crit > 0) sb.Append("· 警告：内存房间 critical ×" + crit + "（后台程序关一关）。\r\n");
        if (slow > 0) sb.Append("· 警告：单帧超过 100ms ×" + slow + "（这局有卡顿点）。");
        return sb.ToString().Trim();
    }


    private void SaveCustom()
    {
        if (cusBoxes == null || syncingSettings) return;
        Dictionary<string, string> set = new Dictionary<string, string>();
        List<string> remove = new List<string>();
        for (int i = 0; i < cusBoxes.Length; i++)
        {
            if (cusBoxes[i] == null) continue;
            // 画质页保存 = 启动器优先：整页当前值全部落盘，不再“没动就不写”。
            // 旧逻辑只写被动过的项，F1 改过的值会留下来，用户看到的就是“保存了又退回去”。
            string[] tag = (string[])cusBoxes[i].Tag;
            string[] names; string[] values;
            CusParse(tag[1], out names, out values);
            int at = cusBoxes[i].SelectedIndex;
            if (at < 0) continue;
            string v = values[at];
            // 光追这一项：下拉开/关只写到 BVH 构建器，可引擎真正决定光追后端的是
            // VICTORY_MENU_RT（off / software / hardware）。只写 BUILDER 的话，文件里
            // 残留 software 就还是整局用 CPU 算光追 —— 帧率 1fps、GPU 空转就是这么来的。
            if (tag[0] == "VICTORY_BVH_BUILDER")
                set["VICTORY_MENU_RT"] = (v == "") ? "off" : "hardware";
            if (v == "") remove.Add(tag[0]);
            else set[tag[0]] = v;
        }
        // 画面与插帧那 5 项：画质页保存时启动器优先，页面上的值覆盖 F1 里的旧值。
        Dictionary<string, string> curNow = ReadPairs(SettingsPath());
        string fgNote = "";
        if (cbRes != null && cbRes.SelectedIndex >= 0)
        {
            string res = VResValues[cbRes.SelectedIndex];
            bool ss = ResIsSeriesS(res);
            string wantConsole = ss ? "series-s" : "series-x";
            if (CurVal(curNow, "VICTORY_MENU_CONSOLE") != wantConsole) set["VICTORY_MENU_CONSOLE"] = wantConsole;
            if (ss)
            {
                if (CurVal(curNow, "VICTORY_MENU_S_RES") != res) set["VICTORY_MENU_S_RES"] = res;
                if (curNow.ContainsKey("VICTORY_MENU_RES")) remove.Add("VICTORY_MENU_RES");
            }
            else
            {
                if (CurVal(curNow, "VICTORY_MENU_RES") != res) set["VICTORY_MENU_RES"] = res;
                if (curNow.ContainsKey("VICTORY_MENU_S_RES")) remove.Add("VICTORY_MENU_S_RES");
            }
            string wantDlss = ss ? ResInlineDlss(res) : (cbDlss != null && cbDlss.SelectedIndex >= 0 ? VDlssValues[cbDlss.SelectedIndex] : "");
            if (wantDlss != "" && CurVal(curNow, "VICTORY_MENU_DLSS") != wantDlss) set["VICTORY_MENU_DLSS"] = wantDlss;
            if (cbFg != null && cbFg.SelectedIndex >= 0)
            {
                string wantFg = VFgValues[cbFg.SelectedIndex];
                string fgTypeHere = (cbFgType != null && cbFgType.SelectedIndex >= 0) ? VFgTypeValues[cbFgType.SelectedIndex] : "";
                string useFg = ClampFramegen(wantFg, fgTypeHere);
                if (useFg != wantFg)
                {
                    // 8GB 卡：4X/6X 存进来就是整局爆显存；AMD FSR 只到 2X；
                    // 下拉框跟着回到 2X，别让界面和文件不一致
                    if (cbFg.Items.Count > 1) cbFg.SelectedIndex = 1;
                    fgNote = (fgTypeHere == "fsr" || fgTypeHere == "fsr4")
                        ? "AMD 的 FSR 帧生成最高 2X，已按 2X 保存（3X/4X 是 DLSS 多帧生成才有的）"
                        : "显存只有 " + vramGb.ToString("0.0") + "GB，4X/6X 插帧会超显存预算（画面一顿一顿），已按 2X 保存";
                    Log("自定义画质：显存 " + vramGb.ToString("0.0") + "GB，插帧 " + wantFg + "X 会超预算 → 按 " + useFg + "X 保存");
                }
                bool amdFg = (fgTypeHere == "fsr" || fgTypeHere == "fsr4") && useFg != "0";
                string storeFg = amdFg ? "0" : useFg;
                if (CurVal(curNow, "VICTORY_MENU_FRAMEGEN") != storeFg) set["VICTORY_MENU_FRAMEGEN"] = storeFg;
                if (amdFg) Log("自定义画质：AMD 帧生成走游戏内 FidelityFX，引擎侧 FRAMEGEN 写 0（界面按 " + useFg + "X）");
            }
            if (cbFgType != null && cbFgType.SelectedIndex >= 0 && CurVal(curNow, "VICTORY_MENU_FG_TYPE") != VFgTypeValues[cbFgType.SelectedIndex])
                set["VICTORY_MENU_FG_TYPE"] = VFgTypeValues[cbFgType.SelectedIndex];
            if (tbVideoFps != null)
            {
                string fps = tbVideoFps.Text.Trim();
                int pv;
                string fv = (fps != "" && int.TryParse(fps, out pv) && pv > 0) ? fps : "1000";
                if (CurVal(curNow, "VICTORY_MENU_FPS") != fv) set["VICTORY_MENU_FPS"] = fv;
            }
        }

        if (set.Count == 0 && remove.Count == 0)
        {
            status = "这一页没有改动，没有写盘";
            if (lblCusTip != null) lblCusTip.Text = "没改动";
            Invalidate();
            return;
        }
        try { ApplySettings(set, remove, true); } catch { }
        status = fgNote != "" ? ("自定义画质已保存；" + fgNote) : "自定义画质已保存（重启游戏生效）";
        if (lblCusTip != null) lblCusTip.Text = fgNote != "" ? "已保存（插帧 2X）" : "已保存";
        Log("自定义画质写入：" + set.Count + " 项");
        Invalidate();
    }

    // 还原 F1：把 victory-settings.txt 里的调优项清回启动器默认（先备份原文件）。
    // 目的：游戏里 F1 乱调过之后，点这个就能回到“用启动器进去时的那套设置”。
    private void RestoreF1Defaults()
    {
        if (MessageBox.Show(this, "把 F1 里的调优全部清掉、恢复成启动器默认？\r\n（会先把 victory-settings.txt 备份一份）",
            "还原 F1 设置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        string f = SettingsPath();
        try
        {
            if (File.Exists(f)) File.Copy(f, f + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), true);
        }
        catch { }

        Dictionary<string, string> cur = ReadPairs(f);
        List<string> remove = new List<string>();
        foreach (string k in cur.Keys)
        {
            if (!k.StartsWith("VICTORY_")) continue;
            if (Array.IndexOf(InputKeys, k) >= 0) continue;   // 键盘/手柄那几项归启动器，不许删
            remove.Add(k);
        }
        Dictionary<string, string> set = new Dictionary<string, string>();
        foreach (string kv in SeedVars.Split(';'))
        {
            int eq = kv.IndexOf('=');
            if (eq > 0) set[kv.Substring(0, eq)] = kv.Substring(eq + 1);
        }
        if (texRoom != null && texRoom.Trim() != "") set["VICTORY_TEXTURE_ROOM_PERCENT"] = texRoom.Trim();
        set["VICTORY_TEXTURE_STAGE_MS"] = StageValue();
        // 上面把所有 VICTORY_* 都清掉了，光追要显式钉回 off，
        // 否则文件里这项消失后引擎的默认后端不一定是 off（software 就等于 1fps）。
        set["VICTORY_MENU_RT"] = "off";
        if (levels == "0" || levels == "1") set["VICTORY_LEVELS_ON_DEMAND"] = levels;
        Dictionary<string, string> extra = new Dictionary<string, string>();
        ParseExtra(extraSwitches, extra);
        foreach (KeyValuePair<string, string> kv in extra) set[kv.Key] = kv.Value;

        try { ApplySettings(set, remove, true); } catch { }
        RefreshCustomUi();
        status = "F1 设置已还原成启动器默认（原文件已备份）";
        if (lblCusTip != null) lblCusTip.Text = "已还原成启动器默认";
        Log("还原 F1 设置：清掉 " + remove.Count + " 项，回默认 " + set.Count + " 项");
        Invalidate();
    }

    // 0=省内存 1=画质优先（只改这一页的项，点保存才写盘）
    // 三个预设 = 三套完整、互不打架的开关。0 省内存 / 1 均衡 / 2 画质
    private void ApplyCusPreset(int which)
    {
        if (cusBoxes == null) return;
        // 公共：贴图上传不卡单帧、显存满了就把旧贴图挪走、预算按块打包
        SetCus("VICTORY_FPS_LINE", "1");
        SetCus("VICTORY_SOFT_VIEWS", "copies");
        SetCus("VICTORY_TEXTURE_NO_WAIT", "1");
        SetCus("VICTORY_WC_NO_BACK", "1");
        SetCus("VICTORY_SLOT_EVICT", "1");
        SetCus("VICTORY_ALLOCATOR_TRIM", "1");
        SetCus("VICTORY_BUDGET_PACK", "1");
        SetCus("VICTORY_SHADOW_LIFT", "0");

        if (which == 0)
        {
            // 省内存：降环境光、关掉要额外内存的 BVH/早深度，常量堆搬显存
            SetCus("VICTORY_PORT_CONSTANTS", "1");
            SetCus("VICTORY_AMBIENT", "");
            SetCus("VICTORY_BVH_BUILDER", "");
            SetCus("VICTORY_EARLY_DEPTH", "");
            if (lblCusTip != null) lblCusTip.Text = "已套用：省内存（8G 卡/容易闪退选这个）";
        }
        else if (which == 1)
        {
            // 均衡：保留光照质量，开 BVH 与早深度，常量堆不搬
            SetCus("VICTORY_PORT_CONSTANTS", "");
            SetCus("VICTORY_AMBIENT", "0.8");
            SetCus("VICTORY_BVH_BUILDER", "1");
            SetCus("VICTORY_EARLY_DEPTH", "1");
            SetCus("VICTORY_SHADOW_LIFT", "0.09");
            if (lblCusTip != null) lblCusTip.Text = "已套用：均衡（默认推荐）";
        }
        else
        {
            // 画质：光照拉满，BVH/早深度/常量堆都开，阴影提升更明显
            SetCus("VICTORY_PORT_CONSTANTS", "1");
            SetCus("VICTORY_AMBIENT", "1");
            SetCus("VICTORY_BVH_BUILDER", "1");
            SetCus("VICTORY_EARLY_DEPTH", "1");
            SetCus("VICTORY_SHADOW_LIFT", "0.12");
            if (lblCusTip != null) lblCusTip.Text = "已套用：画质（最吃显存）";
        }
    }

    private void SetCus(string key, string value)
    {
        if (cusBoxes == null) return;
        for (int i = 0; i < cusBoxes.Length; i++)
        {
            if (cusBoxes[i] == null) continue;
            string[] tag = (string[])cusBoxes[i].Tag;
            if (tag[0] != key) continue;
            string[] names; string[] values;
            CusParse(tag[1], out names, out values);
            for (int k = 0; k < values.Length; k++)
                if (values[k] == value) { cusBoxes[i].SelectedIndex = k; return; }
        }
    }

    private static string AppliedPath()    {
        string home = Environment.GetEnvironmentVariable("VICTORY_HOME");
        string root = (home != null && home.Trim() != "") ? home.Trim() : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
        return Path.Combine(root, "launcher-applied.txt");
    }

    private void ApplySettings(Dictionary<string, string> set, List<string> remove)
    {
        ApplySettings(set, remove, false);
    }

    // force = false：某一项如果和启动器上次写进去的不一样，就认为用户在游戏里按 F1 改过，
    // 保留用户的值，启动器不再覆盖（F1 优先）。force = true 只给画质页那个按钮用。
    private void ApplySettings(Dictionary<string, string> set, List<string> remove, bool force)
    {
        string f = SettingsPath();
        Directory.CreateDirectory(Path.GetDirectoryName(f));
        // 操作方式（键盘鼠标 / 手柄）是启动器说了算，每次写设置都先把这三项并进去：
        // 之前只有点“操作方式”开关才写，别的写入（降档、画质页、切模式）会把
        // VICTORY_MNK 当成“没设置的键”删掉，结果进游戏就变成鼠标完全没反应。
        {
            Dictionary<string, string> iset = new Dictionary<string, string>();
            List<string> irm = new List<string>();
            AddInputSettings(iset, irm);
            foreach (KeyValuePair<string, string> kv in iset) set[kv.Key] = kv.Value;
            foreach (string k in irm) if (!remove.Contains(k)) remove.Add(k);
        }
        Dictionary<string, string> cur = ReadPairs(f);
        Dictionary<string, string> snap = ReadPairs(AppliedPath());
        List<string> kept = new List<string>();
        List<string> setKeys = new List<string>(set.Keys);
        foreach (string k in setKeys)
        {
            if (force) continue;
            // 启动器上的“操作方式”（键盘鼠标 / 手柄）永远以启动器为准，不被 F1 里的旧值顶回去
            if (Array.IndexOf(InputKeys, k) >= 0) continue;
            if (snap.ContainsKey(k) && cur.ContainsKey(k) && cur[k] != snap[k])
            {
                kept.Add(k + "=" + cur[k]);
                set.Remove(k);
            }
        }
        List<string> removeNow = new List<string>();
        foreach (string k in remove)
        {
            // 输入模式的键（VICTORY_MNK / MNK_BINDINGS / CONTROLS / NATIVE_MOUSE / MOUSE_CAPTURE / PROMPTS）
            // 永远以启动器开关为准，不做“F1 改过就保留”——上次“选键盘却还套着手柄映射”
            // 就是这里把 F1 的旧值留下来的。
            bool isInputKey = Array.IndexOf(InputKeys, k) >= 0;
            if (!force && !isInputKey && snap.ContainsKey(k) && cur.ContainsKey(k) && cur[k] != snap[k])
            {
                kept.Add(k + "=" + cur[k]);
                continue;
            }
            removeNow.Add(k);
            snap.Remove(k);
        }
        // 新版键盘是内置的（WASD/Q/E/R/F + 原生鼠标），旧那套 bindings.ini 会把键位顶成老布局。
        // 选了“手柄”就把 MNK 清干净；选了“键盘鼠标”则保留用户自己配的 bindings 路径。
        foreach (string k in new string[] { "VICTORY_MNK", "VICTORY_MNK_BINDINGS" })
        {
            if (set.ContainsKey(k)) continue;
            if (inputMode == 0) continue;   // 键盘鼠标模式：不删任何一项，缺了上面那段会补
            if (k == "VICTORY_MNK_BINDINGS" && inputMode == 0) continue;
            if (!removeNow.Contains(k)) removeNow.Add(k);
            snap.Remove(k);
        }

        // 这里不再偷偷把 Series X 改成 Series S。
        // 旧版就是这么干的：画质页选了 1440P，落盘却变成 series-s，进游戏按 F1 看到的是别的值，
        // 于是“明明设置了却没变”。Series X 真起不来时由 Watchdog 自动降档重试（DowngradeAndRetry）。
        // 4.3.21：Series S 也可以不写 S_RES（让引擎按 -series-s 自己的 540 跑，
        // 这样 DLSS performance 才不会被 720 强行改成 quality）。只有明确给了 S_RES 才保留。

        List<string> outLines = new List<string>();
        if (File.Exists(f))
        {
            // 以新引擎那份（darner-settings.txt）为底：F1 改的项、DARNER_MENU_SETTINGS_VERSION
            // 那一行都在里面。启动器只动自己管的键，别把 F1 的改动和版本号冲掉。
            string baseFile = (DarnerEngine && File.Exists(DarnerSettingsPath())) ? DarnerSettingsPath() : f;
            foreach (string line in File.ReadAllLines(baseFile, Encoding.UTF8))
            {
                string t = line.Trim();
                if (t == "" || t.StartsWith("#")) { outLines.Add(line); continue; }
                int eq = t.IndexOf('=');
                if (eq <= 0) { outLines.Add(line); continue; }
                string k = t.Substring(0, eq).Trim();
                if (k.StartsWith("DARNER_")) k = "VICTORY_" + k.Substring(7);
                if (set.ContainsKey(k) || removeNow.Contains(k)) continue;
                outLines.Add(line);
            }
        }
        if (outLines.Count == 0) outLines.Add("# Saved by the launcher; applied over the play settings at every start.");
        foreach (KeyValuePair<string, string> kv in set) { outLines.Add(kv.Key + "=" + kv.Value); snap[kv.Key] = kv.Value; }
        // 两份都写：老的 victory-settings.txt（VICTORY_ 前缀）和新的 darner-settings.txt（DARNER_ 前缀）。
        // 前缀不同，内容一一对应，换哪个引擎都能接着用。
        List<string> forVictory = new List<string>();
        List<string> forDarner = new List<string>();
        foreach (string ln in outLines)
        {
            string t = ln.TrimStart();
            int ind = ln.Length - t.Length;
            string pre = ln.Substring(0, ind);
            if (t.StartsWith("DARNER_")) { forDarner.Add(ln); forVictory.Add(pre + "VICTORY_" + t.Substring(7)); }
            else if (t.StartsWith("VICTORY_")) { forVictory.Add(ln); forDarner.Add(pre + "DARNER_" + t.Substring(8)); }
            else { forVictory.Add(ln); forDarner.Add(ln); }
        }
        File.WriteAllText(f, string.Join("\r\n", forVictory.ToArray()) + "\r\n", new UTF8Encoding(false));
        if (DarnerEngine)
        {
            try { File.WriteAllText(DarnerSettingsPath(), string.Join("\r\n", forDarner.ToArray()) + "\r\n", new UTF8Encoding(false)); }
            catch (Exception ex) { Log("写 darner-settings.txt 失败：" + ex.Message); }
        }

        List<string> snapLines = new List<string>();
        snapLines.Add("# 启动器上次写进 victory-settings.txt 的值；和当前值不一致 = 用户在游戏里 F1 改过，启动器不再覆盖。");
        foreach (KeyValuePair<string, string> kv in snap) snapLines.Add(kv.Key + "=" + kv.Value);
        File.WriteAllText(AppliedPath(), string.Join("\r\n", snapLines.ToArray()) + "\r\n", new UTF8Encoding(false));

        if (kept.Count > 0) Log("保留游戏内 F1 改过的设置：" + string.Join("，", kept.ToArray()) + "（换成下面这些）");
    }

    // ---- 游戏窗口守护：被最小化到任务栏 / 跑到屏幕外时，自动拉回来 ----
    private static class Win
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc p, IntPtr l);
        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr h, int cmd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr h, out RECT r);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr parent, EnumProc p, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr h);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint attach, uint attachTo, bool fAttach);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr FindWindow(string cls, string title);
        private struct RECT { public int L, T, R, B; }

        public static bool Visible(IntPtr h) { return IsWindowVisible(h); }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr h);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vk);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr h, int i);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr h, int i, int v);

        // 跨进程鼠标穿透：WS_EX_TRANSPARENT 单独用只对同线程窗口有效，
        // 必须再挂 WS_EX_LAYERED（alpha 给满 255，画面照样不透明）才真的点得穿。
        public static void MakeClickThrough(IntPtr h)
        {
            try
            {
                int ex = GetWindowLong(h, -20);
                if ((ex & 0x80000) == 0) SetWindowLong(h, -20, ex | 0x80000);
                SetLayeredWindowAttributes(h, 0, 255, 0x2);
            }
            catch { }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int flags);

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr LoadKeyboardLayout(string klid, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

        public static void PreloadKlid() { try { LoadKeyboardLayout("00000409", 1); } catch { } }
        public static void BroadcastSettings()
        {
            try { IntPtr r; SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "Keyboard Layout", 2, 1000, out r); } catch { }
        }

        public static string Text(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(512);
            GetWindowText(h, sb, 512);
            return sb.ToString();
        }

        // 跨进程读标题：GetWindowText 是同步消息，游戏主线程忙着渲染时会一直等，
        // 60ms 一次等于每帧往游戏里塞一次阻塞 —— 实测能把帧率压到 0.1。
        // 这里改用带超时的 SendMessageTimeout，超时就当没读到，绝不阻塞游戏。
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, StringBuilder lParam, uint flags, uint timeout, out IntPtr result);

        public static string TextSafe(IntPtr h)
        {
            try
            {
                StringBuilder sb = new StringBuilder(512);
                IntPtr r;
                SendMessageTimeout(h, 0x000D, (IntPtr)512, sb, 0x2, 3, out r); // WM_GETTEXT, 3ms 超时
                return sb.ToString();
            }
            catch { return ""; }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int sz);

        // 取游戏窗口位置。DWM 的扩展边界在拖动/缩放过程中会给出过期的怪值
        // （实测拖动时能把条甩到屏幕最下面），所以只用 GetWindowRect，
        // 那 8 像素隐形边框宁可多盖一点，也不能让条乱跑。
        public static bool FrameBounds(IntPtr h, out int x, out int y, out int w, out int ht)
        {
            return Bounds(h, out x, out y, out w, out ht);
        }

        public static bool Bounds(IntPtr h, out int x, out int y, out int w, out int ht)
        {
            x = 0; y = 0; w = 0; ht = 0;
            RECT r;
            if (!GetWindowRect(h, out r)) return false;
            x = r.L; y = r.T; w = r.R - r.L; ht = r.B - r.T;
            return true;
        }

        public static IntPtr FindByTitle(string title)
        {
            return FindWindow(null, title);
        }

        public static void BringToFront(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            ShowWindow(h, 9);
            SetForegroundWindow(h);
        }

        public static IntPtr Find(int pid)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p == (uint)pid && IsWindowVisible(h))
                {
                    StringBuilder sb = new StringBuilder(512);
                    GetWindowText(h, sb, 512);
                    string t = sb.ToString();
                    if (t.Contains("Americas") || t.Contains("VIctory")) found = h;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static IntPtr FindTrainerOverlay(int pid, IntPtr game)
        {
            IntPtr best = IntPtr.Zero;
            int bestArea = int.MaxValue;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (h == game || !IsWindowVisible(h)) return true;
                uint p;
                GetWindowThreadProcessId(h, out p);
                if (p != (uint)pid) return true;
                RECT r;
                if (!GetWindowRect(h, out r)) return true;
                int w = r.R - r.L, ht = r.B - r.T;
                if (w < 160 || ht < 80 || w > 900 || ht > 820) return true;
                StringBuilder sb = new StringBuilder(512);
                GetWindowText(h, sb, 512);
                string t = sb.ToString();
                if (t.Contains("Americas") || t.Contains("VIctory")) return true;
                if (t.ToLowerInvariant().Contains("gta6master"))
                {
                    best = h;
                    return false;
                }
                if (w * ht < bestArea)
                {
                    best = h;
                    bestArea = w * ht;
                }
                return true;
            }, IntPtr.Zero);
            if (best == IntPtr.Zero)
            {
                EnumChildWindows(game, delegate(IntPtr h, IntPtr l)
                {
                    if (!IsWindowVisible(h)) return true;
                    RECT r;
                    if (!GetWindowRect(h, out r)) return true;
                    int w = r.R - r.L, ht = r.B - r.T;
                    if (w >= 160 && ht >= 80 && w <= 900 && ht <= 820)
                    {
                        IntPtr root = GetAncestor(h, 2);
                        if (root != IntPtr.Zero && root != game)
                        {
                            best = root;
                            return false;
                        }
                    }
                    return true;
                }, IntPtr.Zero);
            }
            return best;
        }

        public static bool FocusTrainerOverlay(int pid, IntPtr game)
        {
            IntPtr h = FindTrainerOverlay(pid, game);
            if (h == IntPtr.Zero) return false;
            IntPtr root = GetAncestor(h, 2);
            if (root != IntPtr.Zero && root != game) h = root;
            uint fgThread = 0;
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fgThread);
            uint myThread = GetCurrentThreadId();
            if (fgThread != 0) AttachThreadInput(myThread, fgThread, true);
            ShowWindow(h, 9);
            BringWindowToTop(h);
            SetForegroundWindow(h);
            if (fgThread != 0) AttachThreadInput(myThread, fgThread, false);
            return true;
        }

        public static void Watch(int pid)
        {
            System.Threading.Thread t = new System.Threading.Thread(delegate()
            {
                while (true)
                {
                    try { Process.GetProcessById(pid); }
                    catch { return; }
                    IntPtr h = Find(pid);
                    // 只做一件事：整个窗口跑到所有屏幕之外时拉回来。
                    // 不动最小化的窗口（不然点最小化会自己弹回来），不抢前台，
                    // 也不改窗口的位置和大小（拖动时更不能重设，否则画面会跑偏）。
                    if (h != IntPtr.Zero && !IsIconic(h))
                    {
                        RECT r;
                        if (GetWindowRect(h, out r))
                        {
                            Rectangle v = SystemInformation.VirtualScreen;
                            if (r.R <= v.Left || r.L >= v.Right || r.B <= v.Top || r.T >= v.Bottom)
                            {
                                int w = Math.Max(320, r.R - r.L), ht = Math.Max(200, r.B - r.T);
                                SetWindowPos(h, IntPtr.Zero, v.Left + 120, v.Top + 120, w, ht, 0x40);
                            }
                        }
                    }
                    System.Threading.Thread.Sleep(1000);
                }
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    // 上游 Play-VIctory.cmd 里那套跑得顺的开关：日志降到 warn（每秒那几十行统计本身就在吃
    // CPU 和写盘）、纹理没就位不等、命令合并成大批、提前上传、间接绘制批量。
    // 只补没设过的，不覆盖用户/系统里已有的值（和 .cmd 的 "if not defined" 一个意思）。
    private const string TuningVars =
        "VICTORY_LOG=warn;VICTORY_WIDE_BACK=1;" +
        "VICTORY_CARD_REHASH_RUNS=1;VICTORY_JOIN_COPIES=1;VICTORY_INDIRECT_WINDOW=1;" +
        "VICTORY_RELAY_COPY=1;VICTORY_MAP_THREADS=1;" +
        "VICTORY_CARD_AWAKE=1;VICTORY_SHOW_AFTER=1;" +
        "VICTORY_UPLOAD_AHEAD=1;" +
        // v0.8.2 官方那套实测开关（launcher/Launcher.cs 的 Base 表）。之前只开了十来个，
        // 少了这组，表现就是日志里的 slow host submission 690ms + 每帧等守卫锁：
        //   SUBMIT_SPLIT  发上一帧的时候备下一帧，提交不再把主线程堵住
        //   FAULT_UNLOCKED 写缺页不抢守卫锁（官方实测每帧 13-17ms -> 2-3ms）
        //   STORE_BESIDE + GUARD_HOT  重复写的块留 50ms，锁等待 8.7 -> 2.5ms
        "VICTORY_SUBMIT_SPLIT=1;VICTORY_ASK_FIRST=1;VICTORY_OFF_LINE=1;" +
        "VICTORY_FAULT_UNLOCKED=1;VICTORY_STORE_BESIDE=1;VICTORY_GUARD_HOT=50;" +
        "VICTORY_CARD_BUFFERS_MIN_KB=64;VICTORY_CARD_STEPS=2;" +
        // 这一组（FRAMEGEN_ROOM_RESERVE / POOL_SMALL / SLOT_EVICT / WINDOW_KB / PIPELINE_LOWEST=0 …）
        // 会改变“要生成哪些管线/缓冲”的集合，引擎按集合算标识，一变就把整批预热记录当成没做过，
        // 于是每台机器第一次都要重做 6,000 多条管线。默认先不开，需要时再单独试。
        "VICTORY_FRAMEGEN_ROOM_RESERVE=1";

    // 低配档开关组：只服务 Series S / 救命档，1440 均衡和 4K 画质不碰。
    // 这一组只给 Series S / 救命档，1440 均衡和 4K 画质不碰；和 Engine 默认值重合的也显式写，
    // 避免以后换引擎默认值又悄悄变回去。会改变“管线集合”的几项（POOL_SMALL/CATCHUP/WINDOW_KB）
    // 第一次启动会重建管线缓存，之后才稳定。
    // 4.3.29：原先前三项是 VICTORY_RELAY=0 / POOL_SMALL=1 / TEXTURE_CATCHUP=0，
    // 和引擎出厂默认（RELAY=2 / POOL_SMALL=0 / CATCHUP=1）正好相反，等于把并行提交
    // 和纹理追帧都关掉，实测同档位少 10fps 以上。现在不碰这三项，交给引擎自己。
    private const string LowProfileVars =
        "VICTORY_TEXTURE_POOL=1;VICTORY_RIPE_BLOCKS=0;VICTORY_TEXTURE_NO_WAIT=1;" +
        "VICTORY_PRELUDE_UPLOADS=1;VICTORY_SHOW_NEW_LATER=1;VICTORY_TABLED_REREAD=1;" +
        "VICTORY_QUEUE_HOST_TEXTURES=0;VICTORY_SOFT_VIEWS=copies;" +
        "VICTORY_WC_NO_BACK=1;VICTORY_WC_NO_BACK_MIN_KB=1024;" +
        "VICTORY_HEAP_SYNC_FIRST=1;VICTORY_SYNC_IN_PLACE=1;VICTORY_SPANS_QUICK=1;" +
        "VICTORY_SYNC_FINE=1;VICTORY_HEAP_SYNC_AT_SUBMIT=1;" +
        "VICTORY_TEXSPK_PASS_MS=8;VICTORY_PASSES_HOT=1;VICTORY_HELPER_PRIORITY=1;" +
        "VICTORY_EARLY_DEPTH=1;VICTORY_SLOT_EVICT=1;" +
        "VICTORY_ALLOCATOR_TRIM=1;VICTORY_BUDGET_PACK=1;" +
        "VICTORY_AMBIENT=0.8;VICTORY_AMBIENT_AIR=1.5;VICTORY_AMBIENT_SPECULAR=1;" +
        "VICTORY_LEAVE_OUT=02384a60fda6f2d0,731a39171b568298;" +
        "VICTORY_PIPELINE_BOOK=1;" +
        // 4.3.29：这几项是它那局实际在跑、我们一直没发的。少掉它们在 CPU 提交上是实打实的差距：
        //   INDIRECT_BATCH=2 间接绘制两步并一步、JOIN_PARTS=8 八片合一次提交、
        //   CARD_ALL=1 整卡记账一次算完、QUIET_WAITS=1 等待不刷日志、
        //   TEXTURE_SOFT_MB/STAGE_MS 给上传留出缓冲而不是每帧硬等。
        "VICTORY_INDIRECT_BATCH=2;VICTORY_JOIN_PARTS=8;VICTORY_KEEP_SHOWN=2;" +
        "VICTORY_LEVELS_ON_DEMAND=0;VICTORY_RELAY=2;VICTORY_THIN=1;" +
        "VICTORY_FRAME_INTERVAL_US=1000";

    // F1 菜单里也有同名项的开关：这些绝对不能再塞环境变量——环境变量会一直压着 F1 存的值，
    // 表现就是“游戏里改了 F1，下次启动又变回去”。只在设置文件里还没有这一项时补一次默认，
    // 之后就完全归 F1 管（F1 优先）。
    private const string SeedVars =
        "VICTORY_TEXTURE_NO_WAIT=1;VICTORY_RELAY=2;VICTORY_CARD_STEPS=2;" +
        "VICTORY_INDIRECT_BATCH=2;VICTORY_THIN=1;VICTORY_JOIN_PARTS=8;" +
        "VICTORY_CARD_BUFFERS_MIN_KB=64";


    // Streamline 的插件目录：DLSS 和插帧的 sl.*.dll / nvngx_dlss*.dll 都从这里加载，
    // 这个变量不设，两样功能等于根本没开（日志里就是 "0 presents with it on"）。
    private string StreamlineDir()
    {
        string env = Environment.GetEnvironmentVariable("VICTORY_STREAMLINE_DIR");
        if (!string.IsNullOrEmpty(env) && File.Exists(Path.Combine(env, "sl.interposer.dll"))) return env;
        string[] cands = new string[]
        {
            Path.Combine(exeDir, "streamline"),
            Path.Combine(gameDir, "streamline"),
            Path.Combine(exeDir, "nvidia-sdk", "Streamline", "bin", "x64"),
            Path.Combine(gameDir, "nvidia-sdk", "Streamline", "bin", "x64"),
            @"E:\gta6\可\GTA6 New\nvidia-sdk\Streamline\bin\x64",
            @"E:\gta6\222\11月29日 最新 K\VIctory-NVIDIA\nvidia-sdk\Streamline\bin\x64",
        };
        foreach (string d in cands)
        {
            try { if (File.Exists(Path.Combine(d, "sl.interposer.dll"))) return d; } catch { }
        }
        return "";
    }

    // 便携缓存：启动器旁边有 cache\pipelines\ 就把引擎的缓存目录指过去，
    // 这样整包可以带着缓存走（着色器、管线、warm-done 断点全在包里），换机器不用重编。
    private string PortableCacheDir()    {
        try
        {
            // 1) 启动器旁边自带 cache（打包分发时用这个）
            string d = Path.Combine(exeDir, "cache");
            if (Directory.Exists(Path.Combine(d, "pipelines"))) return d;
            // 2) K 包那套 Play-VIctory.cmd 把缓存放在 cache-pareto，不认这里就会白预热一遍。
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pareto = Path.Combine(la, "VIctory", "cache-pareto");
            if (File.Exists(Path.Combine(pareto, "pipelines", "warm-done.txt"))) return pareto;
            string pareto2 = Path.Combine(la, "victory", "cache-pareto");
            if (File.Exists(Path.Combine(pareto2, "pipelines", "warm-done.txt"))) return pareto2;
        }
        catch { }
        return "";
    }

    // 起作用的那一个缓存目录。以前这里让“便携缓存”无条件压过设置页里选的目录，
    // 结果用户把缓存改到 D 盘也不生效，引擎还是往老目录写：
    //  · 用户选过、且不是默认那个 → 就听用户的，顺手把目录建出来（选新盘时目录常常还不存在）
    //  · 没选过（等于默认）→ 才回退到便携缓存（启动器旁边 cache / cache-pareto）
    private string EffectiveCacheDir()
    {
        string chosen = (cacheDir == null ? "" : cacheDir).Trim().Trim('"');
        if (chosen.Length > 0)
        {
            try { Directory.CreateDirectory(chosen); } catch { }
            if (!SamePath(chosen, DefCache())) return chosen;
        }
        return PortableCacheDir();
    }

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    private static void Put(ProcessStartInfo psi, string k, string v)
    {
        try { if (!psi.EnvironmentVariables.ContainsKey(k)) psi.EnvironmentVariables[k] = v; } catch { }
    }

    // 统一入口：所有字体都走这里（全局 UIFont），别直接 new Font(名字, …)
    private static Font UI(float pt)
    {
        return UIFont.Make(pt, FontStyle.Regular);
    }

    private static Font UI(float pt, FontStyle style)
    {
        return UIFont.Make(pt, style);
    }

    // 改名后的引擎（darner）认 DARNER_ 开头的环境变量、读 darner.toml。启动器里设的都是
    // VICTORY_*，这里在启动前原样镜像一份，再把配置指到同目录的 victory.toml
    // （两边格式一模一样，只有文件名不同）。老引擎认不出 DARNER_，忽略即可。
    private static void MirrorEnvForDarner(ProcessStartInfo psi, string dir)
    {
        if (!DarnerEngine) return;
        try
        {
            List<string> keys = new List<string>();
            foreach (string k in psi.EnvironmentVariables.Keys) keys.Add(k);
            foreach (string k in keys)
            {
                if (!k.StartsWith("VICTORY_")) continue;
                string nk = "DARNER_" + k.Substring(8);
                if (!psi.EnvironmentVariables.ContainsKey(nk)) psi.EnvironmentVariables[nk] = psi.EnvironmentVariables[k];
            }
            if (dir != null && dir != "")
            {
                string cfg = Path.Combine(dir, "victory.toml");
                if (File.Exists(cfg) && !psi.EnvironmentVariables.ContainsKey("DARNER_CONFIG"))
                    psi.EnvironmentVariables["DARNER_CONFIG"] = cfg;
            }
        }
        catch { }
    }

    // 4.3.30：不再给 16G 卡写死 10240。实测同一档位、同一套开关，预算 10240 只有 12-14fps，
    // 交给引擎自己探测（这块卡探到 15282）是 25-26fps。预算压得越低，纹理池越小，
    // 每帧都在换入换出，反而是最伤帧数的做法。
    private string LowProfileBudgetMb()
    {
        if (vramGb <= 0) return "";
        if (vramGb >= 15.0) return "";
        if (vramGb >= 11.0) return "10240";
        if (vramGb >= 9.0) return "8192";
        if (vramGb >= 7.0) return "7168";
        return "6144";
    }

    private string LowProfileTextureRoom()
    {
        // 4.4.4：默认纹理预算从 90 降到 80。90% 在 4K/插帧下容易把池吃满、每帧换页，
        // 80% 留出插帧和展示层的余量，帧率更稳。
        if (vramGb <= 0 || vramGb >= 11.0) return "80";
        if (vramGb >= 9.0) return "86";
        if (vramGb >= 7.0) return "84";
        return "80";
    }

    private string LowProfileWorkers()
    {
        if (ramGb <= 0) return "8";
        if (ramGb <= 16.5) return "4";
        if (ramGb <= 24.0) return "8";
        return "12";
    }

    // 4.3.30：最低档一律不开帧生成。实测同机同档 series-x/1440/quality：开 2X 只有 11-15fps，
    // 关掉是 25-26fps。插帧要额外一组交换链和约 2GB 显存，在这台 16G 卡上抢的是基础帧，
    // 显示帧看着"翻倍"但一卡顿就更明显。想开的人去 F1 菜单里自己开。
    private string LowProfileFramegen()
    {
        return "0";
    }

    private void ApplyTuning(ProcessStartInfo psi)
    {
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        foreach (string kv in TuningVars.Split(';'))
        {
            int eq = kv.IndexOf('=');
            if (eq <= 0) continue;
            Put(psi, kv.Substring(0, eq), kv.Substring(eq + 1));
        }

        // 4.3.24 实测结论：VICTORY_WAVE_WIDE=1 虽然能把大部分 wave64 计算程序编译出来，
        // 但跑 60 秒就 DXGI_ERROR_DEVICE_REMOVED（0x887A0005，丢卡），上游注释里
        // "lost the card" 说的就是这个。**不要设它**，保持引擎默认（关）。
        psi.EnvironmentVariables.Remove("VICTORY_WAVE_WIDE");

        // Series S / 救命档走低配开关组。
        // 和均衡档的差别主要在：
        // 纹理预算 10GB + 90%、关插帧、POOL_SMALL 开、
        // TEXTURE_CATCHUP 关、pipeline workers 12。先读设置文件判断当前是不是 Series S。
        Dictionary<string, string> lowSet = ReadPairs(SettingsPath());
        string lowConsole = lowSet.ContainsKey("VICTORY_MENU_CONSOLE") ? lowSet["VICTORY_MENU_CONSOLE"].Trim() : "";
        bool lowProfile = rescueOn || selected == 1 || (selected == 0 && lowConsole == "series-s");
        if (lowProfile)
        {
            // 4.4.2：不再注入 LowProfileVars。2.1.9 实测 21 帧那局只带 64 个基础开关，
            // 多了 NATIVE_1440P / TEX_PARK / CARD_ALL 这堆反而把 1080to1440 顶成原生 1440、
            // 把纹理上传压死（曾经整片贴图变黑）。档位交给 WriteModeSettings，开关交给 TuningVars。
            // 4.3.29：这三项不再注入，也不再压制。引擎出厂是 RELAY=2 / CATCHUP=1 / POOL_SMALL=0，
            // 以前低配档反着设成 0 / 0 / 1，把上传并行度和纹理追帧一起关掉，实测同档位少 10fps。
            psi.EnvironmentVariables.Remove("VICTORY_RELAY");
            psi.EnvironmentVariables.Remove("VICTORY_TEXTURE_CATCHUP");
            psi.EnvironmentVariables.Remove("VICTORY_POOL_SMALL");
            // 预算为空 = 交给引擎自己探测这块卡的可用显存（16G 卡会探到 15282）。
            // 空值绝不能写进环境变量，引擎会把它当 0 预算处理。
            string budgetMb = LowProfileBudgetMb();
            // 4.4.2：2.1.9 跑出 21 帧那局根本不带 VICTORY_VRAM_BUDGET_MB，让引擎自探。
            // 硬塞 14336 只会把宿主镜像撑到 29GB，物理内存见底后触发内存守卫，反而更慢。
            if (vramGb >= 12.0) budgetMb = "";
            if (budgetMb == "") psi.EnvironmentVariables.Remove("VICTORY_VRAM_BUDGET_MB");
            else psi.EnvironmentVariables["VICTORY_VRAM_BUDGET_MB"] = budgetMb;
            // 4.3.31 实测：纹理池份额 / 按需加载 / 帧率上限都不再注入。
            // 把池压窄等于每帧换入换出，反而更慢；一律交引擎自探（16G 卡自己会拿 15GB 池）。
            psi.EnvironmentVariables.Remove("VICTORY_TEXTURE_ROOM_PERCENT");
            psi.EnvironmentVariables.Remove("VICTORY_PIPELINE_WORKERS");
            psi.EnvironmentVariables.Remove("VICTORY_LEVELS_ON_DEMAND");
            psi.EnvironmentVariables.Remove("VICTORY_TITLE_FPS");
            // 4.3.23：新引擎 F1 的 TEXTURE QUALITY 接进挡位 —— 低画质运行给 half（半尺寸），
            // 救命档给 low（四分之一尺寸）。它比 TEXTURE_ROOM_PERCENT 更直接地砍纹理占用。
            // 4.3.29 实测：half 纹理在这个引擎上反而更慢 —— 半尺寸层被反复挤出再重传，
            // 日志里一片 "texture ... uploaded again"，帧数从 30 掉到 10 多。低画质统一用 low。
            if (DarnerEngine) psi.EnvironmentVariables["VICTORY_TEXTURE_QUALITY"] = "low";
            // `play` 的默认菜单值会把设置文件/CLI 盖成 1440+quality；低配档要 720+performance。
            // 这里把 F1 菜单那几项也钉死，避免继承到旧的 quality。
            // 4.4.2：档位不再在这里硬钉。2.1.9 跑出 21 帧用的是 series-x + 1080to1440 + quality，
            // 这里钉成 1440 会把 smooth 档刚写的 1080to1440 顶掉，实测掉一截。
            // 4.3.30：纹理给 full。这个引擎把 low/half/medium 当成"要 CPU 现解压的压缩纹理"，
            // 实测 medium 12-14fps、full 25-26fps，降纹理是负优化。显存靠下面的预算兜底。
            psi.EnvironmentVariables["VICTORY_TEXTURE_QUALITY"] = "full";
            psi.EnvironmentVariables["VICTORY_MENU_FRAMEGEN"] = LowProfileFramegen();
            psi.EnvironmentVariables["VICTORY_MENU_FPS"] = "1000";
            // 16GB 以内的机器照 K 的 memory window 收窄；31.8GB 那台不动。
            if (ramGb > 0 && ramGb <= 16.5)
            {
                psi.EnvironmentVariables["VICTORY_WINDOW_KB"] = "1024";
                psi.EnvironmentVariables["VICTORY_WINDOW_TAILS"] = "1";
            }
            // 只有设置文件里本来就有 960×540/库映射关，才注入；普通一键启动不强行改窗口。
            if (lowSet.ContainsKey("VICTORY_DISPLAY_MODE"))
                Put(psi, "VICTORY_DISPLAY_MODE", lowSet["VICTORY_DISPLAY_MODE"].Trim());
            if (lowSet.ContainsKey("VICTORY_LIBRARY_MAP"))
                Put(psi, "VICTORY_LIBRARY_MAP", lowSet["VICTORY_LIBRARY_MAP"].Trim());
            Log("低画质运行：显存" + (psi.EnvironmentVariables.ContainsKey("VICTORY_VRAM_BUDGET_MB") ? psi.EnvironmentVariables["VICTORY_VRAM_BUDGET_MB"] + "MB" : "交引擎自探") + "，纹理 full，Series X / 1440 / DLSS quality，" + (LowProfileFramegen() == "0" ? "不插帧" : "插帧 " + LowProfileFramegen() + "X") + "，纹理池不设上限");
        }

        // 4.3.20 救命兼容档：只在这一个开关打开时注入。
        // 960×540 是引擎读的 VICTORY_DISPLAY_MODE；VICTORY_LIBRARY_MAP=0 关掉着色器库文件映射，
        // 对应 0x887A0006 设备挂起。普通挡位不写这两项，关掉时会从设置文件移除。
        if (rescueOn)
        {
            psi.EnvironmentVariables["VICTORY_DISPLAY_MODE"] = RescueMode;
            psi.EnvironmentVariables["VICTORY_LIBRARY_MAP"] = "0";
            // 4.3.29：显存预算不再无脑压 6GB。16G 卡压到 6G 会让引擎以为卡很小，
            // 纹理被反复挤出再传回来（日志里 "the card has no room for more; they wait"），
            // 反而更慢。只有小卡（<11G）才需要收窄，大卡沿用挡位算出的预算。
            if (vramGb > 0 && vramGb < 11.0)
                psi.EnvironmentVariables["VICTORY_VRAM_BUDGET_MB"] = "6144";
            if (DarnerEngine) psi.EnvironmentVariables["VICTORY_TEXTURE_QUALITY"] = "low";
            psi.EnvironmentVariables["VICTORY_LEVELS_ON_DEMAND"] = "1";
            Log("救命档注入：DISPLAY_MODE=" + RescueMode + "，VRAM " +
                (psi.EnvironmentVariables.ContainsKey("VICTORY_VRAM_BUDGET_MB") ? psi.EnvironmentVariables["VICTORY_VRAM_BUDGET_MB"] : "挡位默认") + "MB，LIBRARY_MAP=0");
        }

        // === 显存预算：所有档位统一收口在这里，放在最后以覆盖上面各分支 ===
        // 这版引擎不会自探，不设就一律按 6144 跑；15.9GB 的卡只吃 6GB，
        // 纹理池反复换入换出，GPU 占用和显存都上不去 —— 这就是“除低画质档外都跑不满”的原因。
        // 顺序：F1 里手填的 > 自动按卡算（约 90%）> 小卡沿用引擎默认。
        // 4.4.3：12GB 以上的卡一律不注入预算，让引擎用满整块显存（它会自探到 ~15GB）。
        // 之前硬塞 9728/14336：塞小了纹理池频繁换入换出，塞大了宿主镜像撑到 29GB 触发内存守卫，
        // 两种都表现为"显存和 GPU 占用上不去"。实测 1080to1440 那局（无预算）才是 21 帧。
        bool selfVram = lowProfile || vramGb >= 12.0;
        string vramUse = selfVram ? "" : vramBudget;
        if (!selfVram && vramUse == "")
        {
            try
            {
                Dictionary<string, string> vd = ReadPairs(SettingsPath());
                if (vd.ContainsKey("VICTORY_VRAM_BUDGET_MB")) vramUse = vd["VICTORY_VRAM_BUDGET_MB"].Trim();
            }
            catch { }
        }
        if (vramUse == "" && !selfVram)
        {
            if (vramGb > 0 && vramGb < 11.0 && rescueOn) vramUse = "6144";
        }
        if (vramUse != "")
        {
            psi.EnvironmentVariables["VICTORY_VRAM_BUDGET_MB"] = vramUse;
            // 这版引擎只认设置文件里的这项，光给环境变量它仍然按 6144 跑，所以同步写进文件。
            try
            {
                Dictionary<string, string> vs = new Dictionary<string, string>();
                vs["VICTORY_VRAM_BUDGET_MB"] = vramUse;
                ApplySettings(vs, new List<string>(), true);
            }
            catch { }
        }
        else
        {
            // 引擎自探：把文件里残留的旧预算删掉，不然引擎照样读到 6144/9728。
            psi.EnvironmentVariables.Remove("VICTORY_VRAM_BUDGET_MB");
            try { ApplySettings(new Dictionary<string, string>(), new List<string> { "VICTORY_VRAM_BUDGET_MB" }, true); }
            catch { }
        }
        Log("显存预算：" + (vramUse == "" ? "不指定（引擎自探）" : vramUse + "MB") + "，显存识别 " + vramGb.ToString("0.0") + "GB");

        // CPU 池调优（上游按 16/24 逻辑核给出的组合，重场景实测 +22~29%）：
        // 提交线程是瓶颈时靠这个把工作分到更多核上，纯 CPU 侧的提升，跟显卡无关。
        int cpus = Environment.ProcessorCount;
        Put(psi, "VICTORY_PLACED_ORDER", "1");
        if (cpus >= 16)
        {
            Put(psi, "VICTORY_THIN_THREADS", "12");
            Put(psi, "VICTORY_UNDER_THREADS", "8");
            Put(psi, "VICTORY_LAND_THREADS", cpus >= 24 ? "12" : "6");
            if (cpus >= 24 && !lowProfile) Put(psi, "VICTORY_PIPELINE_WORKERS", "4");
        }

        string sl = StreamlineDir();
        if (sl != "") Put(psi, "VICTORY_STREAMLINE_DIR", sl);

        string pc = EffectiveCacheDir();
        if (pc != "") { psi.EnvironmentVariables["VICTORY_CACHE_DIR"] = pc; Log("缓存目录：" + pc); }
        // 工作目录万一不是启动器目录（旧快捷方式/从游戏目录起），也让引擎读同一份 toml。
        try { if (File.Exists(TomlPath())) psi.EnvironmentVariables["VICTORY_CONFIG"] = TomlPath(); } catch { }

        // 纹理预算/按需加载：以设置文件里的值为准（F1 改过就按 F1 的来），
        // 文件里没有才退回挡位记的值。注入只是“把文件值原样兜给引擎”，防止文件被别的写入冲掉。
        Dictionary<string, string> texSet = ReadPairs(SettingsPath());

        // 4.3.7：F1 里存下来的 4X/6X，在 8GB 卡上启动前就压回 2X 并写回设置文件，
        // 否则引擎按 6X 开跑，显存从第 1 分钟就超预算（朋友机器 47 分钟 23795 次警告）。
        try
        {
            string fgSaved = texSet.ContainsKey("VICTORY_MENU_FRAMEGEN") ? texSet["VICTORY_MENU_FRAMEGEN"].Trim() : "";
            string fgUse = ClampFramegen(fgSaved);
            if (fgSaved != "" && fgUse != fgSaved)
            {
                Dictionary<string, string> fgSet = new Dictionary<string, string>();
                fgSet["VICTORY_MENU_FRAMEGEN"] = fgUse;
                ApplySettings(fgSet, new List<string>(), true);
                Log("插帧按显存封顶：文件里 " + fgSaved + "X → " + fgUse + "X（显存 " + vramGb.ToString("0.0") + "GB，4X/6X 会超显存预算、画面一顿一顿）");
            }
        }
        catch (Exception ex) { Log("插帧封顶失败：" + ex.Message); }
        string roomEnv = texSet.ContainsKey("VICTORY_TEXTURE_ROOM_PERCENT") ? texSet["VICTORY_TEXTURE_ROOM_PERCENT"].Trim() : "";
        int roomNum;
        if (!(int.TryParse(roomEnv, out roomNum) && roomNum >= 1 && roomNum <= 100))
            roomEnv = (texRoom != null) ? texRoom.Trim() : "";
        if (!lowProfile && roomEnv != "") Put(psi, "VICTORY_TEXTURE_ROOM_PERCENT", roomEnv);

        // 贴图上传限时同理，默认 32ms：引擎自己的 250ms 会让带贴图负载的帧超过 100ms，
        // DLSS 插帧看到就关掉，3x 变 1x。
        Put(psi, "VICTORY_TEXTURE_STAGE_MS", StageValue());
        // 4K / 插帧时 Steamline、NGX、FSR 会在 title 的 6.2GB 窗口之前先占地址空间；
        // 默认 8GB 预留会被挤碎，4K 下第二次 2.5GB 申请直接失败。预留 24GB 地址空间
        // 只占 VA、不占物理内存，给 4K 的 6.2GB + 2.5GB 留出完整连续空洞。
        // 4.4：低画质 / Series S 档以前不注入这条。插帧（或任何额外交换链）一开，
        // Streamline/NGX 先把地址空间切碎，紧接着 185MB 的 XMemVirtualAlloc 被拒 →
        // first-chance 0x80000003 直接闪退（日志：size=193986560 refused, free_runs=102）。
        // 这条只占 VA 不占物理，所有档位都留。
        // 4.4：spare 预留会把地址空间切成 14GB 的洞，title 要 16GB 连续窗口时就再也拿不到
        // （日志：no room at first size=17179869184, largest_free_mb=14335），随后 185MB 也失败闪退。
        // 不预留，交给引擎自己找连续空洞。
        psi.EnvironmentVariables.Remove("VICTORY_TITLE_SPARE_MB");
        // 注意：settings 文件里已有的键优先级高于环境变量（引擎的 MENU_* / 同名键都以文件为准），
        // 所以下面这些 Remove 只能防"新机器没有文件键时被注入"，压不掉文件里的旧值。

        // 纹理加载：空=自动（引擎自己决定）；文件里是什么就用什么，没有才用挡位记的
        string lvEnv = texSet.ContainsKey("VICTORY_LEVELS_ON_DEMAND") ? texSet["VICTORY_LEVELS_ON_DEMAND"].Trim() : "";
        if (lvEnv != "0" && lvEnv != "1") lvEnv = (levels == "0" || levels == "1") ? levels : "";
        if (lvEnv != "" && !lowProfile) Put(psi, "VICTORY_LEVELS_ON_DEMAND", lvEnv);
        Log("注入贴图：预算 " + (roomEnv == "" ? "(自动)" : roomEnv + "%") + "，" +
            (lvEnv == "1" ? "按需加载" : lvEnv == "0" ? "全部一次上" : "引擎默认") + "（跟设置文件一致）");

        // 上游自带的输入录制/回放：只在这一局生效，用来复现「键位重复/手柄不认」这类问题
        if (inputRecordPath != "") { Put(psi, "VICTORY_INPUT_RECORD", inputRecordPath); Log("输入录制写入：" + inputRecordPath); }
        if (inputReplayPath != "") { Put(psi, "VICTORY_INPUT_REPLAY", inputReplayPath); Log("输入回放读取：" + inputReplayPath); }

        // 额外开关最后写，盖过上面所有选项（同时那本 extra-switches.txt 是它的家）
        Dictionary<string, string> extra = new Dictionary<string, string>();
        ParseExtra(extraSwitches, extra);
        foreach (KeyValuePair<string, string> kv in extra)
        {
            try { psi.EnvironmentVariables[kv.Key] = kv.Value; } catch { }
        }

        // 键位：把 bindings.ini 的路径交给游戏。不给路径时引擎根本不读这个文件，
        // F1 的“按键绑定”页就没有可写的对象——表现就是“键位改不了”。
        // 同时只留一条输入通路（VICTORY_ONE_INPUT=1）：键盘/鼠标设备和替身手柄
        // 同时给标题时，一个键会双触发（右键既刹车又换武器）。
        try
        {
            string envName = EngineBinds.EnvName();
            if (inputMode != 0)
            {
                psi.EnvironmentVariables.Remove("VICTORY_MNK_BINDINGS");
                psi.EnvironmentVariables.Remove("VICTORY_CONTROLS_FILE");
                psi.EnvironmentVariables.Remove("VICTORY_ONE_INPUT");
            }
            else if (envName == null)
            {
                // 4.4：认不出引擎就一个都不注入。写错比不写更糟——玩家会以为改成功了，
                // 然后一直找不到原因。
                psi.EnvironmentVariables.Remove("VICTORY_MNK_BINDINGS");
                psi.EnvironmentVariables.Remove("VICTORY_CONTROLS_FILE");
                Log("按键绑定：当前引擎未识别（exe 里既没有 VICTORY_MNK_BINDINGS 也没有 VICTORY_CONTROLS_FILE），" +
                    "启动器不改键位，请在引擎自己的设置里改");
            }
            else if (EngineBinds.Kind() == EngineBinds.Foxhound)
            {
                // foxhound：controls.txt + VICTORY_CONTROLS_FILE。
                // 首次换过来时自动把旧 bindings.ini 转过去（鼠标键会被剥掉），并备份原文件。
                string bf = EngineBinds.BindsPath();
                EngineBinds.EnsureControls(bf);
                psi.EnvironmentVariables["VICTORY_CONTROLS_FILE"] = bf;
                psi.EnvironmentVariables.Remove("VICTORY_MNK_BINDINGS");
                Log("按键绑定文件（foxhound）：" + bf + "（鼠标键不参与映射，右键不再双触发）");
            }
            else
            {
                Dictionary<string, string> cur0 = ReadPairs(SettingsPath());
                string bf = "";
                if (cur0.ContainsKey("VICTORY_MNK_BINDINGS") && cur0["VICTORY_MNK_BINDINGS"].Trim() != "")
                    bf = cur0["VICTORY_MNK_BINDINGS"].Trim();
                if (bf == "") bf = BindsFile();
                psi.EnvironmentVariables["VICTORY_MNK_BINDINGS"] = bf;
                // 4.3 引擎里已经没有 VICTORY_ONE_INPUT 这个键了（上游自己保证 MNK 打开时关掉手柄读取），
                // 再塞进去只是噪音，删掉。
                Log("按键绑定文件：" + bf + "（键盘模式：手柄读取由引擎自动关掉）");
            }
        }
        catch (Exception ex) { Log("按键绑定注入失败：" + ex.Message); }

        // F1 同名项只补“文件里还没有”的默认值：有就绝不碰（F1 优先）
        Dictionary<string, string> seed = new Dictionary<string, string>();
        foreach (string kv in SeedVars.Split(';'))
        {
            int eq = kv.IndexOf('=');
            if (eq <= 0) continue;
            seed[kv.Substring(0, eq)] = kv.Substring(eq + 1);
        }
        Dictionary<string, string> curSet = ReadPairs(SettingsPath());
        foreach (string k in new List<string>(seed.Keys)) if (curSet.ContainsKey(k)) seed.Remove(k);
        if (seed.Count > 0)
        {
            try { ApplySettings(seed, new List<string>()); Log("补齐 F1 默认项：" + seed.Count + " 条"); } catch { }
        }

        // MFG Unlocker（别人的 mod，github.com/dashdogy/MFG-Unlocker，15 MB）：
        // 作用是在 RTX 20/30/40 上强开多帧生成。50 系原生就支持 MFG，开这个没意义、
        // 还可能把 DLSS-G 搅乱，所以本机看到 RTX 50 就写 0，老卡才真正启用。
        string mfgDll = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "MFGUnlocker.dll");
        if (File.Exists(mfgDll))
        {
            string gpu = "";
            try
            {
                ManagementObjectSearcher gs2 = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
                foreach (ManagementObject mo in gs2.Get())
                {
                    string n = (mo["Name"] == null ? "" : mo["Name"].ToString()).ToLower();
                    if (n.Contains("nvidia") || n.Contains("geforce")) { gpu = n; break; }
                }
            }
            catch { }
            if (gpu.Contains("rtx 50") || gpu.Contains("rtx50"))
            {
                Put(psi, "VICTORY_MFG_UNLOCKER", "0");
            }
            else if (gpu != "")
            {
                Put(psi, "VICTORY_MFG_UNLOCKER", "1");
                Put(psi, "VICTORY_MFG_UNLOCKER_DLL", mfgDll);
            }
        }

        // AMD 的 FSR 文件（RTX 20/30 靠它做 2X 插帧，40/50 用 DLSS 就行）：
        // 启动器旁边有 amd-sdk\FidelityFX\bin（或 fidelityfx 目录）就自动指过去，引擎就不会再问“要不要下载”。
        string exeDirPath = Path.GetDirectoryName(Application.ExecutablePath);
        string[] ffxPlaces = new string[] {
            Path.Combine(exeDirPath, "amd-sdk", "FidelityFX", "bin"),
            Path.Combine(exeDirPath, "fidelityfx"),
            Path.Combine(exeDirPath, "FidelityFX", "bin"),
            Path.Combine(gameDir == null ? "" : gameDir, "fidelityfx"),
            Path.Combine(gameDir == null ? "" : gameDir, "amd-sdk", "FidelityFX", "bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "amd-fidelityfx")
        };
        foreach (string c in ffxPlaces)
        {
            if (c != null && c != "" && File.Exists(Path.Combine(c, "amd_fidelityfx_loader_dx12.dll")) &&
                File.Exists(Path.Combine(c, "amd_fidelityfx_framegeneration_dx12.dll")))
            {
                Put(psi, "VICTORY_FIDELITYFX_DIR", c);
                Log("FSR 组件目录：" + c);
                break;
            }
        }
    }

    // 引擎偶尔会在控制台里停下来等一个 y/n（典型是“要不要现在下载 AMD 的 FSR 文件”）。
    // 启动器没有可见控制台，不给答案就是一直挂着——这里替它答 n，把流程放过去。
    private void AnswerPrompts(Process p)
    {
        if (p == null) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            foreach (int wait in new int[] { 0, 1500, 4000, 9000 })
            {
                try
                {
                    if (wait > 0) System.Threading.Thread.Sleep(wait);
                    if (p.HasExited) return;
                    p.StandardInput.WriteLine("n");
                    p.StandardInput.Flush();
                }
                catch { return; }
            }
        });
    }

    // 引擎的输出按行收到这里：一份进启动器日志，一份留在 runTail 里等“没打开”时报给用户。
    private string RunLogPath()
    {
        string dir = Path.GetDirectoryName(logFile);
        if (string.IsNullOrEmpty(dir)) dir = Path.GetDirectoryName(SettingsPath());
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        return Path.Combine(dir, "game-run-latest.log");
    }

    private void RunLine(string d)
    {
        if (d == null) return;
        try
        {
            if (runTail == null) runTail = new StringBuilder();
            lock (runTail)
            {
                runTail.AppendLine(d);
                if (runTail.Length > 24000) runTail.Remove(0, runTail.Length - 20000);
            }
            if (!string.IsNullOrEmpty(runLogFile))
                File.AppendAllText(runLogFile, d + "\r\n", new UTF8Encoding(false));
            string zh = ExplainEngineLine(d);
            if (zh != "" && zhSeen.Add(zh)) Log("引擎报错（中文）：" + zh);
            // 第一次进游戏，引擎会先“预热管线”（动辄几千条、十几分钟）：把它的进度搬到状态栏，
            // 免得玩家以为卡死又去点强制结束。
            string t = d.Trim();
            // 游戏自己的帧率行一出来，就说明已经真的在跑了，马上把流程切到“运行”，
            // 不再等预编译进度自己收尾。
            if (preRunning && preFromGame && (t.Contains("draws/frame") || Regex.IsMatch(t, @"\d+(?:\.\d+)?\s*fps")))
            {
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        preRunning = false; preFinished = true;
                        preStage = "游戏运行中";
                        if (preTotal > 0) preDone = preTotal;
                        prePanelUntil = DateTime.Now.AddSeconds(10);
                        SetFlow(2, "游戏运行中");
                        status = "游戏运行中";
                        Invalidate();
                    }));
                }
                catch { }
            }
            // 游戏启动后的预热也走这里：引擎 stdout 的 “Pipelines x / y” 直接喂给进度条，
            // 不再只改一行状态字。Shaders 那行（如果这一版先翻译着色器）同样接。
            Match pm = Regex.Match(t, @"^(Shaders|Pipelines)\s+([\d,]+)\s*/\s*([\d,]+)\s+[\d.]+%\s+([\d,]*)/s.*?ETA\s+(\S+)");
            // 已经进游戏（流程到“运行”）以后，引擎还会继续吐 Pipelines/Shaders 进度；
            // 这些只代表后台补缓存，绝不能再把流程条拽回“预编译”，也不能覆盖运行状态文案。
            bool gameFlowLocked = preFromGame && flowStage >= 2;
            if (!gameFlowLocked && pm.Success)
            {
                long done = long.Parse(pm.Groups[2].Value.Replace(",", ""));
                long total = long.Parse(pm.Groups[3].Value.Replace(",", ""));
                string stage = pm.Groups[1].Value == "Shaders" ? "翻译着色器" : "编译管线";
                string rate = pm.Groups[4].Value.Replace(",", "");
                string eta = pm.Groups[5].Value;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        if (!preRunning)
                        {
                            preRunning = true;
                            preStarted = DateTime.Now;
                            preFinished = false;
                            prePanelUntil = DateTime.Now.AddMinutes(45);
                            StartPreTick();
                        }
                        preStage = stage; preDone = done; preTotal = total; preRate = rate; preEta = eta;
                        prePanelUntil = DateTime.Now.AddMinutes(45);
                        // 着色器阶段跑满就放行：后面管线让游戏自己按需编，不再等“全部管线”。
                        if (stage == "Shaders" && total > 0 && done >= total)
                        {
                            preDone = preTotal; preRunning = false; preFinished = true; preEta = "";
                            preStage = "着色器已完成";
                            preTail = "着色器已编完，正在进游戏";
                            prePanelUntil = DateTime.Now.AddSeconds(18);
                            SetFlow(2, "游戏运行中");
                            status = "着色器编译完成，正在进入游戏；管线会在游戏里慢慢补";
                        }
                        else
                        {
                            status = "正在预热着色器管线 " + done.ToString("N0") + " / " + total.ToString("N0")
                                + "（编完着色器就进游戏，管线边玩边补）";
                        }
                        Invalidate();
                    }));
                }
                catch { }
            }
            else if (!gameFlowLocked && t.StartsWith("Pipelines") && t.Contains("/"))
            {
                string[] tk = t.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tk.Length >= 4)
                {
                    string cur = tk[1].Replace(",", "");
                    string tot = tk[3].Replace(",", "");
                    try
                    {
                        BeginInvoke(new MethodInvoker(delegate
                        {
                            if (!preRunning)
                            {
                                preRunning = true;
                                preStarted = DateTime.Now;
                                preFinished = false;
                                prePanelUntil = DateTime.Now.AddMinutes(45);
                                StartPreTick();
                            }
                            long cd = long.Parse(cur), td = long.Parse(tot);
                            preStage = "编译管线"; preDone = cd; preTotal = td; preRate = ""; preEta = "";
                            prePanelUntil = DateTime.Now.AddMinutes(45);
                            status = "正在预热着色器管线 " + cur + " / " + tot + "（第一次慢，做完永久缓存，期间黑屏/没窗口都正常）";
                            Invalidate();
                        }));
                    }
                    catch { }
                }
            }
        }
        catch { }
    }

    private string RunTailText(int lines)
    {
        if (runTail == null) return "（没有任何输出）";
        string all;
        lock (runTail) all = runTail.ToString();
        string[] arr = all.Replace("\r", "").Split('\n');
        int from = Math.Max(0, arr.Length - lines);
        StringBuilder sb = new StringBuilder();
        for (int i = from; i < arr.Length; i++)
            if (arr[i].Trim() != "") sb.AppendLine(arr[i]);
        return sb.Length == 0 ? "（没有任何输出）" : sb.ToString().Trim();
    }

    // 15 秒内就退出的，基本就是起不来；把最后几行直接摊给用户看，别让人对着黑屏猜。
    private void WatchEarlyExit(Process p)
    {
        if (p == null) return;
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                if (!p.WaitForExit(15000)) return;
                int code = p.ExitCode;
                string tail = RunTailText(16);
                Log("游戏进程已退出，退出码 " + code + "（输出见 " + runLogFile + "）");
                string diag = DiagnoseTail(tail);
                if (diag != "") Log("中文原因：" + diag.Replace("\r\n", " ").Replace("· ", ""));
                if (diag != "")
                {
                    try
                    {
                        File.AppendAllText(runLogFile, "\r\n========== 中文对照（启动器自动加的，不是引擎输出）==========\r\n" + diag + "\r\n", new UTF8Encoding(false));
                    }
                    catch { }
                }

                if (code == 0) return;
                try
                {
                    BeginInvoke(new MethodInvoker(delegate
                    {
                        SetFlow(3, "启动失败（退出码 " + code + "）");
                        MessageBox.Show(this,
                            "游戏没起来（退出码 " + code + "）。\r\n\r\n【中文原因】\r\n" + (diag == "" ? "没认出具体原因，看下面原始输出。" : diag) + "\r\n\r\n【引擎原始输出（这段可以整段发我）】\r\n\r\n" + tail +
                            "\r\n\r\n完整输出在：\r\n" + runLogFile,
                            "打不开：看这几行", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }));
                }
                catch { }
            }
            catch { }
        });
    }

    // ---------- 引擎英文报错 → 中文 ----------
    private static readonly string[] RpfNames = new string[] {
        "anim.rpf","appdata0.rpf","audio.rpf","common.rpf","data.rpf","levels.rpf",
        "movies.rpf","navmeshes.rpf","packs.rpf","script.rpf","shaders.rpf","textures.rpf"
    };
    private bool hagsTipShown, rpfTipShown;
    private readonly HashSet<string> zhSeen = new HashSet<string>();

    // 认得出的就回一句中文，认不出回空串
    private static string ExplainEngineLine(string line)
    {
        if (string.IsNullOrEmpty(line)) return "";
        string s = line;

        if (s.Contains("archives are not beside") || (s.Contains(".rpf") && s.Contains("not beside")))
            return "游戏目录里缺资源包：anim.rpf、audio.rpf、common.rpf… 一共 12 个 .rpf 不全。" +
                   "选目录要选 game_scarlett_master.exe 所在的那一层，资源包也必须和它在同一层。";

        if (s.Contains("GPU hardware scheduling") || s.Contains("hardware scheduling disabled") || s.Contains("HAGS"))
            return "Windows 的“硬件加速 GPU 计划”没打开，DLSS 插帧用不了（现在会自动改用 AMD FSR 3，最多 2X）。" +
                   "打开方法：设置 → 系统 → 显示 → 显卡 → 默认图形设置 → 打开“硬件加速 GPU 计划”，然后重启电脑。";

        if ((s.Contains("XMemVirtualAlloc refused") || s.Contains("mapping physical pages failed"))
            || (s.Contains("error=8") && (s.Contains("VirtualAlloc") || s.Contains("XMem") || s.Contains("mapping")))
            || s.Contains("not enough memory") || s.Contains("Out of memory") || s.Contains("out of memory"))
            return "内存（提交内存）不够：引擎要一整块连续地址没要到。把虚拟内存调到 65536 MB，" +
                   "关掉浏览器、录屏、其它游戏，重启再试。";

        if (s.Contains("another arena could not be had"))
            return "引擎给贴图要的预留空间没要到。3.14 已经修过这个；还出现就是内存被别的程序占着，" +
                   "关掉吃内存的程序或加大虚拟内存再试。";

        if (s.Contains("game_scarlett_master.exe") && (s.Contains("not found") || s.Contains("No such") || s.Contains("not beside") || s.Contains("cannot open")))
            return "这个目录里找不到 game_scarlett_master.exe：选错目录了，重新选它所在的那一层。";

        // 4.3.7：这两条以前会误报。引擎启动头部那句
        // “D3D12Core.dll is the D3D12 Agility SDK 1.714: asking Windows for that version.”
        // 是正常说明，旧逻辑见到 “Agility SDK” 就报「D3D12 组件不对」；
        // “game_scarlett_master.exe: … 0 missing” 是绑定统计，旧逻辑见到 “missing” 就报「找不到 exe」。
        if ((s.Contains("shader model 6.6") && (s.Contains("need") || s.Contains("requires")))
            || (s.Contains("D3D12Core.dll") && (s.Contains("missing") || s.Contains("not found") || s.Contains("not beside") || s.Contains("could not be loaded"))))
            return "D3D12 组件不对或缺了：确认启动器旁边有 D3D12\\D3D12Core.dll（压缩包里带的那份）。";

        if (s.Contains("driver") && (s.Contains("needs") || s.Contains("old") || s.Contains("outdated")))
            return "显卡驱动太旧：去 NVIDIA 官网更到最新 Game Ready 驱动再试。";

        if (s.Contains("Frame rate over") || s.Contains("will skip the present"))
            return "这一帧算了超过 100 毫秒，引擎会跳过这次呈现（看起来就是画面停一下）。居多是因为显存吃紧、贴图在反复重传：" +
                   "把【纹理预算】降到 70% 以下，或者切到省内存预设。";

        if (s.Contains("Could not read file magic") || s.Contains("malformed image"))
            return "资源包读不出来（像是空文件或没解压全）：.rpf 得是完整的那 12 个，别用占位文件。";

        if (s.Contains("framegeneration_dx12.dll") && (s.Contains("missing") || s.Contains("not found")))
            return "FSR 插帧的 dll 不在：把压缩包里的 amd-sdk 文件夹整个放到启动器旁边。";

        // 4.3.7：这行是引擎启动头部的能力说明（“4X/6X 要 RTX 50 系”），每次启动都会打，
        // 50 系卡上也会出现。以前当成报错翻成“这张卡最多 2X”，朋友那台 5060 就被误导了。
        if (s.Contains("MORE THAN 2X NEEDS AN RTX 50"))
            return "";

        if (s.Contains("malformed shader"))
            return "着色器缓存里存了一条坏的：点【清空着色器缓存】再重新翻译一次。";

        if (s.Contains("panicked") || s.Contains("PANIC"))
            return "引擎自己崩了（panic）：把这份日志发我，我照这行改。";

        return "";
    }

    // 从最后若干行里挑出所有认得出的原因，去重，最多 4 条
    private static string DiagnoseTail(string tail)
    {
        if (string.IsNullOrEmpty(tail)) return "";
        List<string> found = new List<string>();
        foreach (string raw in tail.Replace("\r", "").Split('\n'))
        {
            string zh = ExplainEngineLine(raw);
            if (zh != "" && !found.Contains(zh)) found.Add(zh);
            if (found.Count >= 4) break;
        }
        if (found.Count == 0) return "";
        StringBuilder sb = new StringBuilder();
        foreach (string z in found) sb.AppendLine("· " + z);
        return sb.ToString().Trim();
    }

    // 硬件加速 GPU 计划：注册表 HwSchMode 2 = 开，1 = 关
    private static bool HagsOn()
    {
        try
        {
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
            {
                object v = k == null ? null : k.GetValue("HwSchMode");
                // 读不到值（有的系统把 HwSchMode 放在显卡子键、有的系统干脆不写）不要当成关闭；
                // 只有明确写成 1 才是关闭，避免“我明明开了还一直弹”。
                if (v == null) return true;
                return Convert.ToInt32(v) != 1;
            }
        }
        catch { return true; }
    }

    // 启动前的自检：缺资源包 / 没开 HAGS，都用中文说清楚，玩家可以选择照旧启动
    private bool PreflightLaunch()
    {
        try
        {
            if (!rpfTipShown)
            {
                int miss = 0;
                StringBuilder names = new StringBuilder();
                foreach (string r in RpfNames)
                {
                    if (!File.Exists(Path.Combine(gameDir, r)))
                    {
                        miss++;
                        if (names.Length < 120) names.Append(r + "、");
                    }
                }
                if (miss > 0)
                {
                    rpfTipShown = true;
                    DialogResult dr = MessageBox.Show(this,
                        "游戏目录里缺 " + miss + " 个资源包（.rpf）：\r\n" +
                        names.ToString().TrimEnd('、') + "\r\n\r\n" +
                        "这样启动，引擎会直接停住并报 archives are not beside …。\r\n" +
                        "选目录要选 game_scarlett_master.exe 所在的那一层，12 个 .rpf 必须和它在同一层。\r\n\r\n" +
                        "仍要照这样启动吗？",
                        "先别急：资源包不全", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    Log("自检：缺 " + miss + " 个 .rpf 资源包（" + names.ToString().TrimEnd('、') + "）");
                    if (dr == DialogResult.No) { status = "已取消启动：资源包不全"; Invalidate(); return false; }
                }
            }
            if (!hagsTipShown && !HagsOn())
            {
                hagsTipShown = true;
                DialogResult dr = MessageBox.Show(this,
                    "Windows 的“硬件加速 GPU 计划”（HAGS）没打开，所以 DLSS 插帧用不了，" +
                    "只能退回 AMD FSR 3（最多 2X）。\r\n\r\n" +
                    "打开方法：\r\n设置 → 系统 → 显示 → 显卡 → 默认图形设置\r\n" +
                    "→ 打开“硬件加速 GPU 计划” → 重启电脑。\r\n\r\n" +
                    "现在先照常启动吗？（画面能跑，只是插帧少一半）",
                    "提示：插帧被 HAGS 关掉了", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                Log("自检：硬件加速 GPU 计划（HAGS）没开，插帧只能用 FSR 2X");
                if (dr == DialogResult.No) { status = "已取消启动：先把硬件加速 GPU 计划打开"; Invalidate(); return false; }
            }
        }
        catch (Exception ex) { Log("自检出错：" + ex.Message); }
        return true;
    }

    // 上一局只要出现过大量 “Exceeded VRAM budget”，这台 12G 卡就别再按 1440 原生跑。
    // 启动前先读上一份 game-run-latest.log，自动把危险组合降到 1080 渲染 + 纹理 62%。
    // 只动有问题的组合，用户已经在跑 1080/流畅档时不碰。
    private void AutoGuardFromLastRun()
    {
        if (!TightVram12()) return;
        try
        {
            string f = RunLogPath();
            if (!File.Exists(f)) return;
            int n = 0;
            using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long len = Math.Min(fs.Length, 768L * 1024);
                fs.Seek(-len, SeekOrigin.End);
                byte[] buf = new byte[(int)len];
                int got = fs.Read(buf, 0, buf.Length);
                string text = Encoding.UTF8.GetString(buf, 0, got);
                int at = 0;
                while ((at = text.IndexOf("Exceeded VRAM budget", at, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    n++;
                    at += 21;
                    if (n > 200) break;
                }
            }
            if (n < 30) return;
            Dictionary<string, string> cur = ReadPairs(SettingsPath());
            string con = cur.ContainsKey("VICTORY_MENU_CONSOLE") ? cur["VICTORY_MENU_CONSOLE"].Trim() : "";
            string res = cur.ContainsKey("VICTORY_MENU_RES") ? cur["VICTORY_MENU_RES"].Trim() : "";
            if (con != "series-x" || (res != "1440" && res != "4k")) return;
            Dictionary<string, string> safe = new Dictionary<string, string>();
            safe["VICTORY_MENU_CONSOLE"] = "series-x";
            safe["VICTORY_MENU_RES"] = "1080to1440";
            safe["VICTORY_MENU_DLSS"] = "balanced";
            safe["VICTORY_MENU_FRAMEGEN"] = "2";
            safe["VICTORY_TEXTURE_ROOM_PERCENT"] = "62";
            safe["VICTORY_LEVELS_ON_DEMAND"] = "1";
            ApplySettings(safe, new List<string>(), true);
            try { SyncTexFields("62", "1"); } catch { }
            Log("上一局抓到 " + n + " 次显存超预算：12G 卡自动切 1080 渲染 → 1440 输出 + 纹理 62%，不再按 Series X 1440 原生跑");
        }
        catch (Exception ex) { Log("启动前显存自检失败：" + ex.Message); }
    }

    private void RunGame()
    {
        try
        {
            SetFlow(0, "检查游戏目录与运行环境");
            // 用户可能刚在 F1 里改过设置：每次启动都从文件重新确认救命档，避免按钮状态和实际注入不一致
            try { rescueOn = RescueChecked(ReadPairs(SettingsPath())); } catch { }
            // 每次启动都把“操作方式”重新写一遍：键鼠模式下 VICTORY_MNK=1 + 原生鼠标 +
            // 鼠标锁定，手柄模式下把这三项清掉。少了这一步，文件里被别的写入删掉过
            // VICTORY_MNK，游戏起来就是鼠标完全不动。
            EnsureInput();            string victoryNote = "";
            EnsureVictory(out victoryNote);
            string exe = VictorySource();
            if (exe == "") { status = "找不到 victory.exe：把它放启动器旁边"; Invalidate(); return; }
            string exeDirWhere = Path.GetDirectoryName(exe);
            string gameExe = Path.Combine(gameDir, "game_scarlett_master.exe");
            // 启动前先自检两件最常见的事，省得用户看到“点了没反应”：
            if (!File.Exists(gameExe))
            {
                MessageBox.Show(this,
                    "游戏本体没找到：\r\n" + gameExe + "\r\n\r\n启动器记的游戏目录是：\r\n" + gameDir +
                    "\r\n\r\n点顶栏第二个图标重新选一次 game_scarlett_master.exe。",
                    "打不开：游戏路径不对", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                status = "游戏路径不对：" + gameExe;
                Invalidate();
                return;
            }
            if (!HasD3D12(exeDirWhere))
            {
                MessageBox.Show(this,
                    "启动器旁边没有 D3D12Core.dll（也不在 D3D12 子目录里）。\r\n\r\n缺了它会报“Direct3D 12 runs shader model 6.6 … need 6.6”然后直接退出。\r\n" +
                    "压缩包里这个 dll 就放在根目录：整个解压，别只把 exe 单独拿出来。",
                    "打不开：缺 D3D12", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                status = "缺 D3D12Core.dll";
                Invalidate();
                return;
            }
            if (!PreflightLaunch()) return;

            AutoGuardFromLastRun();
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            // 16GB 机器上那 6 GB 内存申请基本必被拒：先给一次建议，玩家不想改可以直接继续。
            // 每次启动前重新读一次实际页文件：用户刚加完虚拟内存但没重启启动器时，不能还按旧值弹。
            RefreshPagefile();
            bool pagefileLow = (ramGb > 0 && ramGb <= 16.5 && pagefileMb < 60 * 1024)
                || (ramGb > 16.5 && ramGb <= 40.0 && pagefileMb < 48 * 1024);
            if (pagefileLow && !memTipShown)
            {
                memTipShown = true;
                if (!ShowMemoryTip())
                {
                    status = "已取消启动（内存提示里点了「否」）";
                    Invalidate();
                    return;
                }
                // 内存紧的机器顺手把占用压一压：只补文件里还没有的项，挡位/F1 已经定过的一律不动。
                Dictionary<string, string> cur = ReadPairs(SettingsPath());
                Dictionary<string, string> lean = new Dictionary<string, string>();
                if (!cur.ContainsKey("VICTORY_TEXTURE_ROOM_PERCENT")) lean["VICTORY_TEXTURE_ROOM_PERCENT"] = TightVram12() ? "62" : "55";
                if (!cur.ContainsKey("VICTORY_LEVELS_ON_DEMAND")) lean["VICTORY_LEVELS_ON_DEMAND"] = "1";
                if (!cur.ContainsKey("VICTORY_PICKED_MB")) lean["VICTORY_PICKED_MB"] = "16";
                if (!cur.ContainsKey("VICTORY_KEEP_SNAPSHOTS_MB")) lean["VICTORY_KEEP_SNAPSHOTS_MB"] = "64";
                if (lean.Count > 0) ApplySettings(lean, new List<string>());
                Log("内存紧的机器：只补没设过的项（纹理/快照），挡位算好的贴图值不动");
            }
            // 引擎改成从它自己所在的文件夹跑，工作目录就是那里：游戏本体路径当参数传，
            // 目录信息走同目录的 victory.toml + VICTORY_GAME_DIR，所以不用把文件塞进游戏目录。
            // 引擎的命令行契约不一样：Victory/Darner 是 play，fox 是 run <exe> --execute。
            // 传错子命令引擎会直接 exit 1，表现就是“点了没反应”——这次日志里就是
            // unrecognized subcommand 'play'。
            Dictionary<string, string> launchSet = ReadPairs(SettingsPath());
            // 软件光追 = 光追和 BVH 全在 CPU 上算，实测这台机器直接 1fps、GPU 利用率 0，
            // 还会把内存压到 1.2GB 触发引擎内存守护丢 draw。不管是 F1 菜单还是旧配置写进来的，
            // 启动前一律改成 off。
            string rtMode = launchSet.ContainsKey("VICTORY_MENU_RT") ? launchSet["VICTORY_MENU_RT"].Trim().ToLowerInvariant() : "";
            if (rtMode == "software")
            {
                Dictionary<string, string> rtFix = new Dictionary<string, string>();
                rtFix["VICTORY_MENU_RT"] = "off";
                try { ApplySettings(rtFix, new List<string>()); } catch { }
                launchSet["VICTORY_MENU_RT"] = "off";
                Log("设置里是软件光追（software）：启动前已改成 off（软件光追在这台机上等于 1fps、GPU 空转）");
            }
            string launchConsole = launchSet.ContainsKey("VICTORY_MENU_CONSOLE") ? launchSet["VICTORY_MENU_CONSOLE"].Trim() : "";
            // 低配档（流畅优先/救命档）启动时按低配跑，哪怕 F1 把 console 改成了 series-x。
            // 一键启动（selected=0）则按 F1 文件里的选择走。
            bool lowProfile = rescueOn || selected == 1 || (selected == 0 && launchConsole == "series-s");
            if (EngineBinds.Kind() == EngineBinds.Foxhound)
            {
                psi.Arguments = "run \"" + gameExe + "\" --execute --console " + (lowProfile ? "series-s" : "series-x");
            }
            else
            {
                psi.Arguments = "play \"" + gameExe + "\"";
                // 4.3.21：直接 `play` 的默认参数是 --res 1440 --dlss quality，会把设置文件里的
                // Series S / 720 / performance 盖回去（K 那局日志就是 performance）。低配档必须显式带参。
                if (lowProfile)
                {
                    string lr = launchSet.ContainsKey("VICTORY_MENU_RES") ? launchSet["VICTORY_MENU_RES"].Trim() : "1440";
                    string ld = launchSet.ContainsKey("VICTORY_MENU_DLSS") ? launchSet["VICTORY_MENU_DLSS"].Trim() : "quality";
                    if (lr == "") lr = "1440";
                    if (ld == "") ld = "quality";
                    psi.Arguments += " --res " + lr + " --dlss " + ld + " --fg-type auto --fps 1000";
                }
            }
            // 4.4：工作目录必须是游戏目录，不能是引擎 exe 所在目录。
            // 引擎在 CWD 下找 D3D12 / nvidia-sdk / shvi / streamline 这些运行时目录，
            // 从启动器目录起时找不到，D3D 设备建到一半就 ACCESS_LOST/device removed
            // （日志：host view heap … 0x887A002B 用只读权限写共享资源 / 0x887A0004 不受支持）。
            // 能跑通的那几局 CWD 都是 E:\666\Grand Theft Auto VI。
            psi.WorkingDirectory = gameDir;
            EnsureUsKeyboardLayout();
            ApplyTuning(psi);
            Put(psi, "VICTORY_GAME_DIR", gameDir);
            // 只预编译着色器，不等几千条管线：着色器编完就进游戏，管线由游戏运行时按需补。
            Put(psi, "VICTORY_PRELOAD_SHADERS_ONLY", "1");
            MirrorEnvForDarner(psi, exeDirWhere);
            // 把引擎的控制台输出抓回来：别人机器上“点了没反应”的时候，原因基本都在这几行里。
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            // 关键：引擎在没有 FSR 文件时会问 “Download them now? [Y/n]”，而启动器把控制台藏了，
            // 没人按键它就永远停在那句提示上——表现就是“点了不启动”。这里先替它回答 n，
            // 让流程继续；想要 2X 插帧就放 FSR 文件（见下面 FsrDir）。
            psi.RedirectStandardInput = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            runTail = new StringBuilder();
            runLogFile = RunLogPath();
            // 新一轮启动：先把上一轮预编译/预热的进度清掉，别把旧百分比挂在新进程上。
            preRunning = false; preFinished = false; preStage = "";
            preDone = 0; preTotal = 0; preRate = ""; preEta = ""; preTail = "";
            preStarted = DateTime.MinValue; preLast = DateTime.MinValue; prePanelUntil = DateTime.MinValue;
            preFromGame = true;
            Process p = new Process();
            p.StartInfo = psi;
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { RunLine(e.Data); };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { RunLine(e.Data); };
            if (!p.Start()) { status = "模型层启动失败"; Invalidate(); return; }
            lastGamePid = p.Id;
            // 4.4：自动注入修改器会和引擎抢 CPU/内存，实测单帧被拖过 100ms、插帧被跳过（掉帧）。
            // 默认不再自动注入；要的话在设置文件里加一行 VICTORY_TRAINER_AUTO=1，或到修改器页手动点。
            try
            {
                if (ReadPairs(SettingsPath()).ContainsKey("VICTORY_TRAINER_AUTO")) AutoAttachTrainer(p.Id);
            }
            catch { }
            AnswerPrompts(p);
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            Win.Watch(p.Id); StartWatchdog(p); StartHollowCheck(p);
            // 4.3.21：进程已经起来就是“运行中”，不要等预编译计时器去猜进程名，
            // 否则游戏都进菜单了流程条还停在“预编译”。
            preRunning = false; preFinished = true; preStage = "游戏运行中";
            SetFlow(2, "游戏运行中");
            status = "游戏运行中：" + modes[selected].Name + " · 直接玩，F1 可调设置";
            Invalidate();
            RaisePriority(p);
            WatchEarlyExit(p);
            // 游戏进程退出时收掉进度条；正常游玩期间一直留 100%/收尾状态，玩家随时能看到。
            try
            {
                p.EnableRaisingEvents = true;
                p.Exited += delegate
                {
                    try
                    {
                        BeginInvoke(new MethodInvoker(delegate
                        {
                            preRunning = false;
                            if (preTotal > 0 && preDone < preTotal) preDone = preTotal;
                            preFinished = true;
                            preEta = "";
                            prePanelUntil = DateTime.Now.AddMinutes(1);
                            int code = -1;
                            try { code = p.ExitCode; } catch { }
                            SetFlow(3, code == 0 ? "游戏已退出" : "游戏异常退出（" + code + "）");
                            Invalidate();
                        }));
                    }
                    catch { }
                    // 游戏退出后再扫一遍碎片；如果这轮编译被强制结束，留下的 .tmp 不会越积越多。
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        Thread.Sleep(3000);
                        long freed = SweepCacheTemp();
                        if (freed > 0)
                        {
                            try
                            {
                                BeginInvoke(new MethodInvoker(delegate
                                {
                                    status = "已自动清理编译残留 " + (freed / (1024.0 * 1024.0)).ToString("0.0") + " MB";
                                    Invalidate();
                                }));
                            }
                            catch { }
                        }
                    });
                };
            }
            catch { }
            // 4.3.21：进程起来后就是“运行中”，不再先挂“正在编译着色器”；
            // 引擎后面吐的 Pipelines 只当后台补缓存，流程条锁在“运行”。
            Log("已启动游戏：victory.exe（工作目录 " + gameDir + "），设置文件 " + SettingsPath() + "，带调优开关 " + TuningVars + "，Streamline 目录 " + (StreamlineDir() == "" ? "（没找到，DLSS/插帧不可用）" : StreamlineDir()));
        }
        catch (Exception ex)
        {
            status = "启动失败：" + ex.Message;
            Log("启动失败：" + ex.Message);
        }
        Invalidate();
    }

    // 预编译：跑和进游戏一模一样的那套参数（play --preload --preload-only），
    // 把它的输出抓回来，翻译到第几个着色器、管线做到第几条都直接显示在这里。
    // 进度是 victory 自己写进 warm-done.txt 的：中间关窗口、重启电脑，
    // 下次从没做完的那条接着编，已经做的一条不会再做。
    private void DoPreload()
    {
        if (preRunning) { status = "预编译正在跑，进度看下面那条进度条"; Invalidate(); return; }
        string exe = VictorySource();
        if (exe == "") { status = "找不到 victory.exe：把它放启动器旁边"; Invalidate(); return; }
        string exeDirWhere = Path.GetDirectoryName(exe);
        // 预编译和进游戏不同：目录不对时不能静默 exit code 0，必须当场把人拦住。
        if (!IsGameDir(gameDir))
        {
            status = "游戏目录不对：" + gameDir;
            Invalidate();
            MessageBox.Show(this,
                "游戏目录里找不到 game_scarlett_master.exe：\r\n" + gameDir +
                "\r\n\r\n先回主页选对目录，再点预编译。",
                "预编译没有开始", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        int missRpf = 0;
        StringBuilder missNames = new StringBuilder();
        foreach (string r in RpfNames)
        {
            if (!File.Exists(Path.Combine(gameDir, r)))
            {
                missRpf++;
                if (missNames.Length < 120) missNames.Append(r + "、");
            }
        }
        if (missRpf > 0)
        {
            status = "预编译没有开始：缺 " + missRpf + " 个资源包";
            Invalidate();
            MessageBox.Show(this,
                "游戏目录里缺 " + missRpf + " 个 .rpf 资源包：\r\n" +
                missNames.ToString().TrimEnd('、') +
                "\r\n\r\n12 个 .rpf 必须和 game_scarlett_master.exe 在同一层；先选对目录再预编译。",
                "预编译没有开始：资源包不全", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            // 必须走 engine 的 preload 子命令：`play --preload-only` 这个参数引擎根本不认，
            // 会直接 exit 2，表现就是“按钮点了没反应”。preload 用的就是 F1「PRELOAD SHADERS」
            // 同一套流程（shaders + warm），停止后还能接着编。
            // fox 没有 preload 子命令：它的预编译是 shaders（翻译着色器）+ warm（编管线）两条。
            bool foxPreload = EngineBinds.Kind() == EngineBinds.Foxhound;
            psi.Arguments = foxPreload
                ? "shaders \"" + gameDir + "\""
                : "preload \"" + gameDir + "\"";
            preWarmStage = foxPreload;
            psi.WorkingDirectory = exeDirWhere;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            // 预编译必须和进游戏带同一套开关，否则编出来的管线和进游戏时的参数对不上，缓存不命中。
            ApplyTuning(psi);
            Put(psi, "VICTORY_GAME_DIR", gameDir);
            // 和“启动游戏”走同一条着色器路径：只编 shaders，管线交给游戏按需补。
            // 不加这个开关，预编译编的是另一套，进游戏不认，表现就是每次都重编。
            Put(psi, "VICTORY_PRELOAD_SHADERS_ONLY", "1");
            MirrorEnvForDarner(psi, exeDirWhere);
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            // 关键：引擎在没有 FSR 文件时会问 “Download them now? [Y/n]”，而启动器把控制台藏了，
            // 没人按键它就永远停在那句提示上——表现就是“点了不启动”。这里先替它回答 n，
            // 让流程继续；想要 2X 插帧就放 FSR 文件（见下面 FsrDir）。
            psi.RedirectStandardInput = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            preDone = 0; preTotal = 0; preRate = ""; preEta = ""; preTail = "";
            preStage = "正在启动…"; preFinished = false; preFromGame = false;
            preStarted = DateTime.Now; preLast = DateTime.Now; prePanelUntil = DateTime.MaxValue;
            SetFlow(1, "正在预编译着色器");
            StartPreTick();

            Process p = new Process();
            p.StartInfo = psi;
            p.OutputDataReceived += PreLine;
            p.ErrorDataReceived += PreLine;
            if (!p.Start()) { status = "预编译启动失败"; Invalidate(); return; }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            preProc = p;
            preRunning = true;
            status = "预编译已开始（不用管控制台，编完会自动收尾）";
            Log("开始预编译：" + gameDir + "  preload");
            ThreadPool.QueueUserWorkItem(delegate { WaitPre(p); });
        }
        catch (Exception ex) { status = "预编译启动失败：" + ex.Message; Log("预编译启动失败：" + ex.Message); }
        Invalidate();
    }

    // 重新翻译着色器：不删东西，直接再跑一遍和进游戏一样的预编译。
    // 缓存是空的就从头发翻译，编了一半就从断点接着编，全编好了就几下跑完。
    private void ReloadShaders()
    {
        if (GameRunning()) { status = "游戏还开着，先关掉游戏再重新翻译"; Invalidate(); return; }
        status = "重新翻译着色器：进度看下面的进度条";
        Log("重新翻译着色器（play --preload --preload-only）");
        DoPreload();
    }

    // 清空缓存：调 victory 自己的 clear-shaders，着色器和管线一起删，
    // warm-done.txt 也一起没了，下次预编译从零开始编（十来分钟）。
    // 引擎 clear-shaders 之后剩下的那些缓存：cpu-mirrors、images，以及旧位置的整份 cache
    // （用户把缓存改到别的盘以后，老位置那几 GB 会一直躺着，看着就是“改了缓存位置也没用”）。
    private static long DirBytes(string dir)
    {
        long sum = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { sum += new FileInfo(f).Length; } catch { }
            }
        }
        catch { }
        return sum;
    }

    private List<string> CacheRoots()
    {
        string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        List<string> roots = new List<string>();
        string eff = EffectiveCacheDir();
        if (eff != "") roots.Add(eff);
        roots.Add(DefCache());
        roots.Add(Path.Combine(la, "VIctory", "cache"));
        roots.Add(Path.Combine(la, "victory", "cache"));
        roots.Add(Path.Combine(la, "VIctory", "cache-pareto"));
        roots.Add(Path.Combine(la, "victory", "cache-pareto"));
        roots.Add(Path.Combine(exeDir, "cache"));
        roots.Add(Path.Combine(exeDir, "cache-pareto"));
        return roots;
    }

    // 删一个文件/目录，先去掉只读，再重试；返回是否真的删干净了。
    private static bool DeleteTree(string path, out long bytes, out string error)
    {
        bytes = 0;
        error = "";
        try { bytes = Directory.Exists(path) ? DirBytes(path) : (File.Exists(path) ? new FileInfo(path).Length : 0); }
        catch { }
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    foreach (string f in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                    {
                        try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                    }
                    Directory.Delete(path, true);
                }
                else if (File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
                if (!Directory.Exists(path) && !File.Exists(path)) return true;
            }
            catch (Exception ex) { error = ex.Message; }
            Thread.Sleep(150);
        }
        return !Directory.Exists(path) && !File.Exists(path);
    }

    // 清掉缓存根目录下的所有东西（不只是已知的五个子目录），并把删不掉的登记到下次开机。
    private long PurgeExtraCache(out long leftBytes, out List<string> leftPaths)
    {
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long freed = 0;
        leftBytes = 0;
        leftPaths = new List<string>();
        foreach (string r in CacheRoots())
        {
            string root = r.Trim().TrimEnd('\\');
            if (root == "" || !seen.Add(root) || !Directory.Exists(root)) continue;
            long before = DirBytes(root);
            string[] entries;
            try { entries = Directory.GetFileSystemEntries(root); }
            catch (Exception ex) { Log("读缓存目录失败 " + root + "：" + ex.Message); entries = new string[0]; }
            foreach (string entry in entries)
            {
                long b = 0; string err = "";
                if (!DeleteTree(entry, out b, out err))
                {
                    long remain = Directory.Exists(entry) ? DirBytes(entry) : (File.Exists(entry) ? new FileInfo(entry).Length : 0);
                    leftBytes += remain;
                    leftPaths.Add(entry);
                    Log("删不掉 " + entry + "：" + err);
                }
            }
            long after = DirBytes(root);
            freed += Math.Max(0, before - after);
            // 空的根目录也收掉；下面不再被启动器用，下次引擎会自己建。
            try { if (Directory.Exists(root) && Directory.GetFileSystemEntries(root).Length == 0) Directory.Delete(root); }
            catch { }
        }
        foreach (string w in new string[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "warmed"), Path.Combine(exeDir, "warmed") })
        {
            if (!Directory.Exists(w)) continue;
            long b = 0; string err = "";
            if (DeleteTree(w, out b, out err)) freed += b;
            else { long remain = DirBytes(w); leftBytes += remain; leftPaths.Add(w); }
        }
        return freed;
    }

    // 把被占用的残留登记到 HKCU RunOnce，下次登录时用 cmd 删；不用管理员权限。
    private void ScheduleCachePurge(List<string> paths)
    {
        if (paths == null || paths.Count == 0) return;
        try
        {
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dir = Path.Combine(la, "VIctory");
            Directory.CreateDirectory(dir);
            string cmd = Path.Combine(dir, "purge-cache-once.cmd");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("@echo off");
            foreach (string p in paths)
            {
                if (Directory.Exists(p)) sb.AppendLine("rd /s /q \"" + p + "\" >nul 2>&1");
                else sb.AppendLine("del /f /q \"" + p + "\" >nul 2>&1");
            }
            sb.AppendLine("del /f /q \"%~f0\" >nul 2>&1");
            File.WriteAllText(cmd, sb.ToString(), new UTF8Encoding(false));
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce"))
            {
                if (k != null) k.SetValue("VictoryCachePurge", "cmd /c \"" + cmd + "\"");
            }
            Log("有 " + paths.Count + " 项缓存被进程占用，已登记下次登录自动删除");
        }
        catch (Exception ex) { Log("登记开机删除失败：" + ex.Message); }
    }

    // 启动器打开时顺手扫一遍崩溃/强制结束留下的 .tmp。cpu-mirrors 里那些 64KB 的
    // .tmp 文件就是最典型的“越编越大、删也删不干净”的来源：它们不是有效缓存，
    // 只是引擎写到一半被杀掉留下的碎片；这里按修改时间清掉，不碰正常缓存。
    private long SweepCacheTemp()
    {
        if (GameRunning()) return 0;
        long freed = 0;
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string r in CacheRoots())
        {
            string root = r.Trim().TrimEnd('\\');
            if (root == "" || !seen.Add(root) || !Directory.Exists(root)) continue;
            try
            {
                foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileName(f);
                    if (name.IndexOf(".tmp", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try
                    {
                        if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalMinutes < 5) continue;
                        long n = new FileInfo(f).Length;
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                        freed += n;
                    }
                    catch { }
                }
            }
            catch { }
            // 碎片清完后 cpu-mirrors 还超过 3GB，说明有效镜像也堆太多了；
            // 这层缓存可以重建，直接收掉，避免它无上限涨到几十 GB。
            string cpu = Path.Combine(root, "cpu-mirrors");
            if (Directory.Exists(cpu) && DirBytes(cpu) > 3L * 1024 * 1024 * 1024)
            {
                long b = 0; string err = "";
                if (DeleteTree(cpu, out b, out err)) freed += b;
                else Log("cpu-mirrors 超过 3GB 但删不掉：" + err);
            }
            // 旧位置 cache-pareto 不是当前缓存目录时，超过 2GB 就整份收掉。
            string pareto = root.EndsWith("cache-pareto", StringComparison.OrdinalIgnoreCase) ? root : "";
            if (pareto != "" && !pareto.Equals(EffectiveCacheDir().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && DirBytes(pareto) > 2L * 1024 * 1024 * 1024)
            {
                long b = 0; string err = "";
                if (DeleteTree(pareto, out b, out err)) freed += b;
                else Log("cache-pareto 超过 2GB 但删不掉：" + err);
            }
        }
        if (freed > 0) Log("自动清理编译残留/超限缓存：" + (freed / (1024.0 * 1024.0)).ToString("0.0") + " MB");
        return freed;
    }

    // 让引擎自己报一次实际生效的缓存目录，改完能立刻看到有没有真的生效。
    private string ProbeEngineCacheDir()
    {
        try
        {
            string exe = VictorySource();
            if (exe == "") return "";
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = "config";
            psi.WorkingDirectory = Path.GetDirectoryName(exe);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            string pc = EffectiveCacheDir();
            if (pc != "") psi.EnvironmentVariables["VICTORY_CACHE_DIR"] = pc;
            try { if (File.Exists(TomlPath())) psi.EnvironmentVariables["VICTORY_CONFIG"] = TomlPath(); } catch { }
            MirrorEnvForDarner(psi, Path.GetDirectoryName(exe));
            Process p = Process.Start(psi);
            string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit();
            foreach (string line in o.Split('\n'))
            {
                string s = line.Trim();
                if (s.StartsWith("cache_dir", StringComparison.OrdinalIgnoreCase))
                {
                    int c = s.IndexOf(':');
                    if (c > 0) return s.Substring(c + 1).Trim().Trim('"');
                }
            }
        }
        catch { }
        return "";
    }

    private void ClearShaderCache()
    {
        if (preRunning) { status = "预编译正在跑，等它跑完或者点「强制结束游戏进程」再清理"; Invalidate(); return; }
        if (GameRunning()) { status = "游戏还开着，先关掉游戏再清理缓存"; Invalidate(); return; }
        string exe = VictorySource();
        if (exe == "") { status = "找不到 victory.exe：把它放启动器旁边"; Invalidate(); return; }

        DialogResult r = MessageBox.Show(this,
            "会删掉已经翻译好的全部缓存：\r\n" +
            "· shaders / pipelines（着色器、管线）\r\n" +
            "· cpu-mirrors（CPU 顶点镜像，通常会涨到几十 GB）\r\n" +
            "· images（标题镜像）\r\n" +
            "· 编译残留 .tmp（强制结束留下的碎片，启动器也会自动扫）\r\n" +
            "· 旧位置残留的 cache / cache-pareto\r\n\r\n" +
            "删完下次进游戏 / 预编译要重新翻译，十来分钟。\r\n" +
            "个别文件被进程占用时会登记到下次登录自动删除。\r\n\r\n确定清理？",
            "清理全部缓存", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (r != DialogResult.Yes) { status = "已取消清理"; Invalidate(); return; }

        status = "正在清理全部缓存…";
        Log("清理全部缓存：victory.exe clear-shaders + cpu-mirrors/images");
        Invalidate();
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                // fox 没有 clear-shaders 子命令，调用会 exit 1；缓存由下面的
                // PurgeExtraCache 直接把根目录收掉，效果一样。这里用一个必然成功的
                // 参数占位，保证后面的流程和退出码判断照常走。
                psi.Arguments = (EngineBinds.Kind() == EngineBinds.Foxhound) ? "--version" : "clear-shaders";
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                string pcDir = EffectiveCacheDir();
                if (pcDir != "") psi.EnvironmentVariables["VICTORY_CACHE_DIR"] = pcDir;
                try { if (File.Exists(TomlPath())) psi.EnvironmentVariables["VICTORY_CONFIG"] = TomlPath(); } catch { }
                MirrorEnvForDarner(psi, Path.GetDirectoryName(exe));
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                Process p = Process.Start(psi);
                string o = p.StandardOutput.ReadToEnd();
                string e2 = p.StandardError.ReadToEnd();
                p.WaitForExit();
                int code = p.ExitCode;
                // 引擎的 clear-shaders 只删 shaders/ 和 pipelines/，剩下的 cpu-mirrors（CPU 顶点
                // 镜像）和 images（翻译好的标题镜像）还在，所以以前“清了还是好几个 GB”。
                // 这里把缓存根目录下的所有东西和旧位置缓存一起收掉，才算真清干净。
                long leftBytes; List<string> leftPaths;
                long extra = PurgeExtraCache(out leftBytes, out leftPaths);
                if (leftPaths.Count > 0) ScheduleCachePurge(leftPaths);
                string tailText = (o + " " + e2).Trim();
                if (tailText.Length > 300) tailText = tailText.Substring(0, 300);
                Post(delegate
                {
                    string freed = (extra / (1024.0 * 1024.0)).ToString("0.0") + " MB";
                    string left = (leftBytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
                    if (leftPaths.Count == 0)
                        status = "缓存已清空（释放 " + freed + "）：下次预编译 / 进游戏会重新翻译";
                    else
                        status = "已清 " + freed + "，还有 " + left + " 被进程占用；已登记下次登录自动删除";
                    Log("清空缓存结束，退出码 " + code + "，额外清掉 " + freed +
                        (leftPaths.Count > 0 ? "，残留 " + left + "（已登记重启删除）" : "") +
                        (tailText == "" ? "" : "：" + tailText.Replace("\r", " ").Replace("\n", " ")));
                    string body = leftPaths.Count == 0
                        ? "缓存清干净了：\r\n\r\n· shaders / pipelines：引擎报告已删\r\n· cpu-mirrors / images / 旧缓存目录：" + freed + "\r\n\r\n下次进游戏要重新翻译（十来分钟），预编译过就快。"
                        : "缓存已清掉 " + freed + "，但还有 " + left + " 正被进程占用（通常是没退干净的 victory.exe）。\r\n\r\n已经登记到下次登录自动删除；现在重启电脑也会清掉。\r\n\r\n如果不想等，先在任务管理器结束所有 victory.exe，再点一次「清理全部缓存」。";
                    MessageBox.Show(this, body, leftPaths.Count == 0 ? "清理完成" : "部分缓存被占用", MessageBoxButtons.OK,
                        leftPaths.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    Invalidate();
                });
            }
            catch (Exception ex)
            {
                Post(delegate { status = "清理失败：" + ex.Message; Log("清理缓存失败：" + ex.Message); Invalidate(); });
            }
        });
    }

    // 预编译期间每秒重画一次：进度行不来的时候（写缓存收尾那几分钟），
    // 已用时间、跑马灯、“最后一条进度 N 秒前”也得在动，不然看着就是卡死。
    private void StartPreTick()
    {
        if (preTick == null)
        {
            preTick = new System.Windows.Forms.Timer();
            preTick.Interval = 1000;
            preTick.Tick += delegate
            {
                // 单独点「预渲染着色器」时，WaitPre 偶尔会卡在重定向管道上不回来；
                // 计时器直接看进程句柄：进程没了就立刻收尾，别让界面一直挂“预编译中”。
                if (preRunning && !preFromGame && preProc != null)
                {
                    int pcode = 0; bool pexit = false;
                    try { pexit = preProc.HasExited; if (pexit) pcode = preProc.ExitCode; } catch { pexit = true; }
                    if (pexit)
                    {
                        preRunning = false; preFinished = (pcode == 0); preEta = "";
                        if (pcode == 0 && preTotal > 0) preDone = preTotal;
                        status = preFinished
                            ? "预编译完成：以后进游戏直接用这份缓存"
                            : "预编译中断了（退出码 " + pcode + "）：已经做完的都留着，再点一次接着编";
                        SetFlow(1, preFinished ? "预编译完成" : "预编译中断");
                        Log("预编译结束（计时器收尾），退出码 " + pcode + "，" + preDone + "/" + preTotal);
                        preTick.Stop();
                        Invalidate();
                        return;
                    }
                }
                // 着色器没报进度、但游戏本体已经起来了：说明预热已放行，进度条收掉。
                // 不能让“准备第一条进度”一直挂在正在玩的游戏旁边。
                if (preRunning && preFromGame && (Process.GetProcessesByName("game_scarlett_master").Length > 0 || GameWindowUp()))
                {
                    preRunning = false; preFinished = true; preStage = "着色器已完成";
                    if (preTotal > 0) preDone = preTotal;
                    prePanelUntil = DateTime.Now.AddSeconds(10);
                    SetFlow(2, "游戏运行中");
                    Invalidate();
                    preTick.Stop();
                    return;
                }
                if (preRunning) Invalidate();
                else if (preTick != null) preTick.Stop();
            };
        }
        preTick.Start();
    }

    // fox 第二段：warm --used 把这一档跑过的管线全部编进驱动缓存。
    // 只编“用过的”，全量 8 万多条编不完；用过的这三千来条编完，进游戏基本不再卡。
    private void StartWarm()
    {
        string exe = VictorySource();
        if (exe == "") { preRunning = false; status = "找不到 victory.exe"; Invalidate(); return; }
        string exeDirWhere = Path.GetDirectoryName(exe);
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = "warm --used --jobs " + Math.Max(2, Environment.ProcessorCount / 2);
            psi.WorkingDirectory = exeDirWhere;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            ApplyTuning(psi);
            Put(psi, "VICTORY_GAME_DIR", gameDir);
            Put(psi, "VICTORY_PRELOAD_SHADERS_ONLY", "1");
            Put(psi, "VICTORY_LOG", "warn");
            MirrorEnvForDarner(psi, exeDirWhere);
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            preDone = 0; preTotal = 0; preRate = ""; preEta = ""; preTail = "";
            preStage = "正在编管线"; preFinished = false; preFromGame = false;
            preStarted = DateTime.Now; preLast = DateTime.Now; prePanelUntil = DateTime.MaxValue;
            SetFlow(1, "正在编管线");
            StartPreTick();

            Process p = new Process();
            p.StartInfo = psi;
            p.OutputDataReceived += PreLine;
            p.ErrorDataReceived += PreLine;
            if (!p.Start()) { preRunning = false; status = "管线预热启动失败"; Invalidate(); return; }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            preProc = p;
            preRunning = true;
            status = "正在把用过的管线编进驱动缓存（这一次编完，之后就不卡了）";
            Log("管线预热：warm --used --jobs " + Math.Max(2, Environment.ProcessorCount / 2));
            ThreadPool.QueueUserWorkItem(delegate { WaitPre(p); });
        }
        catch (Exception ex)
        {
            preRunning = false;
            status = "管线预热启动失败：" + ex.Message;
            Log("管线预热启动失败：" + ex.Message);
        }
        Invalidate();
    }

    private void WaitPre(Process p)
    {
        // 不用 WaitForExit()：它要等输出流读到 EOF，而 victory 的子进程会继承那个管道，
        // 子进程不走完就一直卡着（界面会永远显示“还在跑”）。
        try
        {
            while (!p.HasExited) Thread.Sleep(600);
        }
        catch { }
        int code = 0;
        try { code = p.ExitCode; } catch { }
        // 着色器翻完了接着编管线：warm 只编这一档真正用过的，几分钟，
        // 编完进游戏就不用在场景里现编译了（那就是卡顿的来源）。
        if (code == 0 && preWarmStage)
        {
            preWarmStage = false;
            try { BeginInvoke(new MethodInvoker(delegate { StartWarm(); })); } catch { }
            return;
        }
        try
        {
            BeginInvoke(new MethodInvoker(delegate
            {
                preRunning = false;
                prePanelUntil = DateTime.Now.AddMinutes(1);
                // 退出码 0 就是整轮跑完了（不再等“Preload done”那一行，有些版本它落在
                // 子进程的管道里读不到，界面就会永远停在“还在跑”）
                preFinished = (code == 0);
                preEta = "";
                if (code == 0 && preTotal > 0) preDone = preTotal;
                if (code == 4) status = "预编译没跑：游戏还开着（或者另一个预编译在跑），先把它关掉再点一次";
                else status = preFinished
                    ? "预编译完成：以后进游戏直接用这份缓存，下次不会再编一遍（换驱动 / 换版本才会重来）"
                    : (code == 0 ? "预编译结束" : "预编译中断了（退出码 " + code + "）：已经做完的都留着，再点一次接着编");
                // 单独点“预编译”时没有进游戏，停在“预编译”这一段，别把“准备”又点亮
                if (preFromGame == false) SetFlow(1, preFinished ? "预编译完成" : "预编译中断");
                if (code != 0)
                {
                    // 不再弹“预编译中断”的模态框：预编译被强制结束、缓存被占用都会走到这里，
                    // 弹一次挡一次操作。状态栏已经写清楚，日志也留了退出码。
                    Log("预编译未完成，退出码 " + code + "，" + preDone + "/" + preTotal + "（状态栏已提示）");
                }
                Log("预编译结束，退出码 " + code + "，" + preDone + "/" + preTotal);
                Invalidate();
            }));
        }
        catch { }
    }

    // victory 的进度行，例如：
    //   Shaders    1,234 / 25,992     4.7%    558/s  elapsed 0:02  ETA 0:43
    //   Pipelines    12 / 3,479        0.3%      3/s  elapsed 0:03  ETA 17:06
    private void PreLine(object sender, DataReceivedEventArgs e)
    {
        if (e.Data == null) return;
        // 进度行是用回车原地刷新的：一块数据里可能挤了好几个进度
        foreach (string piece in e.Data.Split('\r'))
            if (piece.Trim() != "") HandlePreLine(piece);
    }

    private void HandlePreLine(string raw)
    {
        string s = Regex.Replace(raw, "\x1B\\[[0-9;]*m", "").Trim();
        if (s == "") return;
        preLast = DateTime.Now;

        Match m = Regex.Match(s, @"^(Shaders|Pipelines)\s+([\d,]+)\s*/\s*([\d,]+)\s+[\d.]+%\s+([\d,]*)/s.*?ETA\s+(\S+)");
        if (m.Success)
        {
            long done = long.Parse(m.Groups[2].Value.Replace(",", ""));
            long total = long.Parse(m.Groups[3].Value.Replace(",", ""));
            string stage = m.Groups[1].Value == "Shaders" ? "翻译着色器" : "编译管线";
            string rate = m.Groups[4].Value.Replace(",", "");
            string eta = m.Groups[5].Value;
            Post(delegate
            {
                preStage = stage; preDone = done; preTotal = total; preRate = rate; preEta = eta;
                status = stage + " " + done.ToString("N0") + " / " + total.ToString("N0")
                    + (rate != "" ? " · " + rate + "/s" : "") + (eta != "" ? " · 剩余 " + eta : "");
            });
            return;
        }
        m = Regex.Match(s, @"(\d[\d,]*)\s+shaders\s+(\d[\d,]*)\s+already cached");
        if (m.Success)
        {
            long total = long.Parse(m.Groups[1].Value.Replace(",", ""));
            long cached = long.Parse(m.Groups[2].Value.Replace(",", ""));
            Post(delegate
            {
                preStage = "扫描着色器"; preDone = cached; preTotal = total; preRate = ""; preEta = "";
                preTail = cached == 0 ? "这一版第一次跑，全都要编" : "已认回 " + cached.ToString("N0") + " 个（上次做过的）";
            });
            return;
        }
        // warm 的进度：`1000 of 2597, 82 s`
        m = Regex.Match(s, @"^([\d,]+) of ([\d,]+), ([\d,]+) s");
        if (m.Success)
        {
            long done = long.Parse(m.Groups[1].Value.Replace(",", ""));
            long total = long.Parse(m.Groups[2].Value.Replace(",", ""));
            Post(delegate
            {
                preStage = "编译管线"; preDone = done; preTotal = total; preRate = ""; preEta = "";
                status = "编译管线 " + done.ToString("N0") + " / " + total.ToString("N0");
            });
            return;
        }
        m = Regex.Match(s, @"(\d[\d,]*) pipelines known, (\d[\d,]*) made before.*?(\d[\d,]*) to make");
        if (m.Success)
        {
            string known = m.Groups[1].Value, before = m.Groups[2].Value, todo = m.Groups[3].Value;
            Post(delegate
            {
                preStage = "编译管线"; preDone = 0; preTotal = long.Parse(todo.Replace(",", "")); preRate = ""; preEta = "";
                preTail = "共 " + known + " 条，之前做过 " + before + " 条";
            });
            return;
        }
        if (s.IndexOf("Pipeline warm-up", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            Post(delegate { preStage = "管线预热"; preDone = 0; preTotal = 0; preRate = ""; preEta = ""; });
            return;
        }
        if (s.IndexOf("using the shader cache", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            Post(delegate
            {
                preStage = "缓存被游戏占着";
                preTail = "把游戏退出来再点预编译（游戏开着的时候不能编）";
                preEta = "";
            });
            return;
        }
        if (s.IndexOf("Preload done", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            Post(delegate { preFinished = true; preDone = preTotal; preStage = "预编译完成"; preEta = ""; });
            return;
        }
    }

    private void Post(MethodInvoker what)
    {
        try
        {
            BeginInvoke(new MethodInvoker(delegate
            {
                what();
                Invalidate();
            }));
        }
        catch { }
    }

    private void DoRepair()
    {
        string f = SettingsPath();
        int dumps = 0;
        try
        {
            if (File.Exists(f))
            {
                string bak = f + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(f, bak, true);
                File.Delete(f);
            }
            string data = dataDir == "" ? DefData() : dataDir;
            if (Directory.Exists(data))
            {
                foreach (string d in Directory.GetDirectories(data))
                {
                    string temp = Path.Combine(d, "temp");
                    if (!Directory.Exists(temp)) continue;
                    foreach (string df in Directory.GetFiles(temp, "*.dmp")) { File.Delete(df); dumps++; }
                    foreach (string cf in Directory.GetFiles(temp, "victory-*.crash.log")) { File.Delete(cf); }
                }
            }
            // 设置被重置了，但操作方式（键盘鼠标 / 手柄）要留住，不然修完变回手柄
            WriteInputSettings();
            status = "已备份并重置设置，清掉 " + dumps + " 个崩溃转储。再点【一键启动】就行"; Log("修复打不开：重置设置，清掉 " + dumps + " 个转储");
        }
        catch (Exception ex) { status = "修复出错：" + ex.Message; }
        Invalidate();
        // 4.3：工具页没有自己的状态栏，只写 status 用户看不到；这里直接弹结果，
        // 首页工具卡和工具页按钮都会给出同一个明确反馈。
        MessageBox.Show(this, status, "修复打不开", MessageBoxButtons.OK,
            status.StartsWith("修复出错") ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}













// ================= 启动动画窗口（主题视频 + 跳过） =================
public class SplashForm : Form
{
    private System.Windows.Forms.Integration.ElementHost host;
    private System.Windows.Controls.MediaElement media;
    private RoundButton skip;
    private System.Windows.Forms.Timer guard;
    private bool closing;

    public SplashForm(string video)
    {
        Text = "启动动画";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;

        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        int w = Math.Min(wa.Width - 60, 1600);
        int h = (int)(w * 9.0 / 16.0);
        if (h > wa.Height - 60) { h = wa.Height - 60; w = (int)(h * 16.0 / 9.0); }
        ClientSize = new Size(w, h);
        Location = new Point(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2);

        host = new System.Windows.Forms.Integration.ElementHost();
        host.Location = new Point(0, 0);
        host.Size = ClientSize;
        host.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        Controls.Add(host);

        media = new System.Windows.Controls.MediaElement();
        media.LoadedBehavior = System.Windows.Controls.MediaState.Manual;
        media.UnloadedBehavior = System.Windows.Controls.MediaState.Manual;
        media.Stretch = System.Windows.Media.Stretch.Uniform;
        try { media.Volume = 0.06; } catch { }
        media.MediaEnded += delegate { CloseSafe(); };
        media.MediaFailed += delegate { CloseSafe(); };
        host.Child = media;
        try { media.Source = new Uri(video); media.Play(); } catch { CloseSafe(); }

        skip = new RoundButton();
        skip.Text = "跳过 ▶";
        skip.Font = UIFont.Make(10f, FontStyle.Bold);
        skip.Size = new Size(116, 40);
        skip.Location = new Point(ClientSize.Width - 116 - 30, ClientSize.Height - 40 - 30);
        skip.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        skip.BackColor = Color.FromArgb(24, 16, 40);
        skip.ForeColor = Color.White;
        skip.BorderColor = Color.FromArgb(130, 190, 175, 255);
        skip.Click += delegate { CloseSafe(); };
        Controls.Add(skip);
        skip.BringToFront();

        KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) CloseSafe(); };

        guard = new System.Windows.Forms.Timer();
        guard.Interval = 1500;
        guard.Tick += delegate(object s, EventArgs e)
        {
            try
            {
                if (media == null) { guard.Stop(); CloseSafe(); return; }
                if (media.NaturalDuration.HasTimeSpan && media.Position >= media.NaturalDuration.TimeSpan) CloseSafe();
            }
            catch { }
        };
        guard.Start();
    }

    private void CloseSafe()
    {
        if (closing) return;
        closing = true;
        try { guard.Stop(); } catch { }
        // 放掉视频句柄，不然用户想换视频文件会“被占用”
        try { media.Stop(); media.Close(); } catch { }
        Close();
    }
}

// ================= 圆角按钮（启动动画的“跳过”） =================
public class RoundButton : Control
{
    public Color BorderColor = Color.Transparent;
    private bool hot;

    public RoundButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Font = UIFont.Make(10f, FontStyle.Bold);
    }

    protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Color bg = hot ? Color.FromArgb(62, 48, 94) : BackColor;
        RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        float d = 22f;
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillPath(b, p);
        if (BorderColor != Color.Transparent)
            using (Pen pen = new Pen(BorderColor, 1.2f)) e.Graphics.DrawPath(pen, p);
        if (hot) Invalidate();
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

// ================= 自己的文件夹选择窗 =================
// 不用系统 FolderBrowserDialog：那玩意在某些机器/被遮挡时点了像没反应，
// 这里自己画一个（列表 + 双击进入 + 路径框 + 选这个文件夹），点了一定有反应。
public class FolderPickForm : Form
{
    public string Selected = "";
    private TextBox tb;
    private ListView lv;
    private Label tip;

    public FolderPickForm(string title, string initial)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(632, 474);
        BackColor = Color.FromArgb(250, 248, 254);
        Font = UIFont.Make(9.5f);
        TopMost = true;

        tb = new TextBox();
        tb.Location = new Point(16, 14);
        tb.Size = new Size(500, 26);
        string start = (initial != "" && Directory.Exists(initial)) ? initial : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        tb.Text = start;

        Button up = new Button();
        up.Text = "上一级";
        up.Location = new Point(524, 12);
        up.Size = new Size(84, 28);
        up.FlatStyle = FlatStyle.Flat;
        up.BackColor = Color.White;
        up.ForeColor = Color.FromArgb(44, 32, 72);
        up.Click += delegate { GoUp(); };

        lv = new ListView();
        lv.Location = new Point(16, 50);
        lv.Size = new Size(592, 336);
        lv.View = View.Details;
        lv.FullRowSelect = true;
        lv.MultiSelect = false;
        lv.HideSelection = false;
        lv.Columns.Add("名称", 470);
        lv.Columns.Add("类型", 100);
        lv.DoubleClick += delegate { EnterSelected(); };

        tip = new Label();
        tip.Location = new Point(16, 394);
        tip.Size = new Size(340, 44);
        tip.Text = "双击文件夹进下一层；看到 game_*.exe 直接双击 = 选中它所在的游戏目录。";
        tip.ForeColor = Color.FromArgb(102, 96, 118);

        Button ok = new Button();
        ok.Text = "选这个文件夹";
        ok.Location = new Point(372, 400);
        ok.Size = new Size(126, 36);
        ok.DialogResult = DialogResult.OK;
        ok.FlatStyle = FlatStyle.Flat;
        ok.BackColor = Color.FromArgb(139, 92, 246);
        ok.ForeColor = Color.White;

        Button cancel = new Button();
        cancel.Text = "取消";
        cancel.Location = new Point(510, 400);
        cancel.Size = new Size(98, 36);
        cancel.DialogResult = DialogResult.Cancel;
        cancel.FlatStyle = FlatStyle.Flat;
        cancel.BackColor = Color.White;

        Controls.Add(tb);
        Controls.Add(up);
        Controls.Add(lv);
        Controls.Add(tip);
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        tb.TextChanged += delegate { if (Directory.Exists(tb.Text.Trim())) Fill(tb.Text.Trim()); };
        Load += delegate { Fill(tb.Text.Trim()); };
        FormClosing += delegate(object s, FormClosingEventArgs e)
        {
            if (DialogResult == DialogResult.OK)
            {
                string p = tb.Text.Trim();
                if (!Directory.Exists(p))
                {
                    e.Cancel = true;
                    MessageBox.Show(this, "这个路径不存在，选个已有的文件夹。", "路径不对");
                    return;
                }
                Selected = p;
            }
        };
    }

    private void GoUp()
    {
        string p = tb.Text.Trim().TrimEnd('\\');
        if (p == "") return;
        string parent = Path.GetDirectoryName(p);
        if (parent != null && parent != "" && Directory.Exists(parent)) tb.Text = parent;
    }

    private void EnterSelected()
    {
        if (lv.SelectedItems.Count == 0) return;
        string name = lv.SelectedItems[0].Text;
        string full = Path.Combine(tb.Text.Trim(), name);
        if (Directory.Exists(full)) { tb.Text = full; return; }
        if (File.Exists(full))
        {
            // 双击 exe = 直接选它所在的目录；把路径框也同步过去，
            // 否则确定时用的还是上一层，容易存成“没有 exe 的目录”。
            tb.Text = Path.GetDirectoryName(full) ?? "";
            Selected = tb.Text;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    private void Fill(string dir)
    {
        lv.Items.Clear();
        try
        {
            string[] subs = Directory.GetDirectories(dir);
            Array.Sort(subs, StringComparer.OrdinalIgnoreCase);
            foreach (string d in subs)
            {
                ListViewItem it = new ListViewItem(Path.GetFileName(d));
                it.SubItems.Add("文件夹");
                lv.Items.Add(it);
            }
            foreach (string f in Directory.GetFiles(dir, "*.exe"))
            {
                string fn = Path.GetFileName(f);
                ListViewItem it = new ListViewItem(fn);
                it.SubItems.Add(fn.Equals("game_scarlett_master.exe", StringComparison.OrdinalIgnoreCase) ? "游戏本体" : "exe");
                lv.Items.Add(it);
            }
        }
        catch (Exception ex)
        {
            ListViewItem it = new ListViewItem("（这个目录读不了：" + ex.Message + "）");
            it.SubItems.Add("提示");
            lv.Items.Add(it);
        }
    }
}
