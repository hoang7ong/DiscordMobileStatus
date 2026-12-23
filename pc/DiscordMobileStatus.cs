// Discord Mobile Status (tên cũ: YT Status) — hiện bạn đang nghe / xem / chơi gì lên trạng thái Discord:
// YouTube, YouTube Music (điện thoại + trình duyệt PC) và game trên điện thoại.
// Một file .exe, không cần cài: bấm X thì xuống khay hệ thống, chuột phải biểu tượng › Thoát để tắt hẳn.
// Biên dịch bằng trình biên dịch có sẵn trong Windows (C# 5): xem BUILD_EXE.bat.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Reflection;
using System.Windows.Automation;
using System.Threading.Tasks;

[assembly: System.Reflection.AssemblyTitle("Discord Mobile Status")]
[assembly: System.Reflection.AssemblyProduct("Discord Mobile Status")]
[assembly: System.Reflection.AssemblyDescription("Shows what you listen to, watch and play (YouTube, YouTube Music, mobile games) as your Discord status")]
[assembly: System.Reflection.AssemblyVersion("1.3.1.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.3.1.0")]

namespace DiscordMobileStatus
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int pid);

        [DllImport("psapi.dll")]
        static extern bool EmptyWorkingSet(IntPtr hProcess);

        /// <summary>Trả RAM không dùng tới cho Windows (gọi khi app chạy ẩn).</summary>
        public static void TrimMemory()
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                using (Process p = Process.GetCurrentProcess()) EmptyWorkingSet(p.Handle);
            }
            catch (Exception) { }
        }

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--helper") { Helper.Run(args[1]); return; }
            if (args.Length >= 2 && args[0] == "--chup")        // BUILD_EXE.bat: mở thử giao diện với số mẫu và chụp ảnh vào thư mục này
            {
                try
                {
                    SetProcessDPIAware();
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    MainForm.Shoot(args[1]);
                }
                catch (Exception e)
                {
                    File.AppendAllText("build-log.txt", e + Environment.NewLine);
                    Environment.ExitCode = 1;
                }
                return;
            }
            bool created;
            using (Mutex mutex = new Mutex(true, "DiscordMobileStatus_Mutex_v1", out created))
            {
                EventWaitHandle showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "DiscordMobileStatus_Show_v1");
                if (!created)
                {
                    try { AllowSetForegroundWindow(-1); } catch (Exception) { }
                    showEvt.Set();          // đã chạy sẵn -> bảo bản kia hiện cửa sổ lên
                    return;
                }
                try { SetProcessDPIAware(); } catch (Exception) { }
                // bản cũ (YTStatus.exe) còn chạy thì tắt đi, kẻo 2 app giành nhau trạng thái Discord
                try { foreach (Process old in Process.GetProcessesByName("YTStatus")) { old.Kill(); old.WaitForExit(2000); old.Dispose(); } } catch (Exception) { }
                try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; }   // TLS 1.2
                catch (NotSupportedException) { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool startHidden = Array.IndexOf(args, "--an") >= 0;
                Application.Run(new MainForm(startHidden, showEvt));
                GC.KeepAlive(mutex);
            }
        }
    }

    // ================================================================ tiện ích
    static class U
    {
        public static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        // JavaScriptSerializer không an toàn khi dùng chung giữa các luồng -> mỗi lần một cái mới
        public static JavaScriptSerializer Json { get { return new JavaScriptSerializer(); } }

        public static long NowMs() { return (long)(DateTime.UtcNow - Epoch).TotalMilliseconds; }

        public static object Get(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v : null;
        }

        public static string Str(Dictionary<string, object> d, string k)
        {
            object v = Get(d, k);
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static bool Bool(Dictionary<string, object> d, string k)
        {
            object v = Get(d, k);
            if (v is bool) return (bool)v;
            return ToLong(v, 0, 1) == 1;
        }

        public static string Clean(object v, int n)
        {
            string s = v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
            s = Regex.Replace(s.Replace("\0", ""), @"\s+", " ").Trim();
            return s.Length > n ? s.Substring(0, n) : s;
        }

        public static long ToLong(object v, long lo, long hi)
        {
            if (v == null || v is bool) return lo;
            try
            {
                double d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(d)) return lo;
                d = Math.Max(lo, Math.Min(hi, d));
                return (long)d;
            }
            catch (Exception) { return lo; }
        }

        public static string Fit(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length > 128) s = s.Substring(0, 127) + "…";
            while (s.Length < 2) s += "⠀";      // Discord bắt tối thiểu 2 ký tự
            return s;
        }

        public static string HttpGet(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "DiscordMobileStatus/1.1";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            using (WebResponse resp = req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }
    }

    /// <summary>Ngôn ngữ giao diện: L.T("tiếng Việt", "English").</summary>
    static class L
    {
        public static volatile bool En;
        public static string T(string vi, string en) { return En ? en : vi; }
        public static string HiddenText()
        {
            return T("Đang tắt chia sẻ", "Sharing is off");
        }
        public static string Nothing() { return T("Không có gì", "Nothing"); }
        public static string NoDiscord() { return T("Discord chưa mở", "Discord is not open"); }
        public const string App = "Discord Mobile Status";
        public static string OnMobile() { return T("Trên điện thoại", "On mobile");
        }
    }

    static class Log
    {
        static readonly object L = new object();
        public static string PathFile;

        public static void W(string msg)
        {
            string line = DateTime.Now.ToString("dd/MM HH:mm:ss") + " " + msg;
            Debug.WriteLine(line);
            if (PathFile == null) return;
            lock (L)
            {
                try
                {
                    FileInfo fi = new FileInfo(PathFile);
                    if (fi.Exists && fi.Length > 300000)
                    {
                        string old = PathFile + ".1";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(PathFile, old);
                    }
                    File.AppendAllText(PathFile, line + Environment.NewLine, Encoding.UTF8);
                }
                catch (Exception) { }
            }
        }
    }

    // ================================================================ cấu hình (file JSON cạnh .exe)
    class Config
    {
        public string Channel = "";
        public string Server = "https://ntfy.sh";
        // ứng dụng Discord dựng sẵn (của tác giả) — người dùng không phải tự tạo
        public const string FixedMusic = "1572104060683812985";   // "YouTube Music"
        public const string FixedVideo = "1572104134251782176";   // "YouTube"
        public const string FixedGame = "1572103833360924814";    // "Game trên điện thoại"
        public string IdMusic = FixedMusic;
        public string IdVideo = FixedVideo;
        public bool ShowPaused = false;
        public bool Hidden = false;          // "Tạm ẩn trạng thái"
        public bool Balloon = true;          // lần đầu bấm X thì nhắc "app vẫn chạy dưới khay"
        public bool UsePc = true;            // đọc YouTube đang phát trên trình duyệt của chính máy này
        public bool ShareMusic = true;       // chia sẻ bài YouTube Music lên Discord
        public bool ShareVideo = true;       // chia sẻ video YouTube lên Discord
        public bool ShareSoundCloud = true;  // chia sẻ bài SoundCloud
        public string ArtTopic = "";         // kênh ntfy riêng để tải ảnh bìa từ PC lên (Discord cần link ảnh công khai)
        public string Lang = "";             // "vi" hoặc "en"; trống = theo ngôn ngữ Windows
        public string IdGame = FixedGame;    // ứng dụng Discord chung cho game điện thoại
        public const string FixedTikTok = "1572510619364491294";  // "TikTok"
        public const string FixedInsta = "1572510673001386096";   // "Instagram"
        public string IdTikTok = FixedTikTok;
        public string IdInsta = FixedInsta;
        public const string FixedSoundCloud = "1572512420155498536";   // "SoundCloud"
        public string IdSoundCloud = FixedSoundCloud;
        public bool ShareTikTok = false;     // mặc định TẮT (tránh lộ việc lướt mà không biết)
        public bool ShareInsta = false;
        public bool UsePhone = true;         // nhận từ điện thoại (qua mã kênh)
        public Dictionary<string, string> GameIds = new Dictionary<string, string>();   // tên game / tên gói -> Client ID riêng
        public bool ShareGame = true;        // chia sẻ game đang chơi trên điện thoại

        public static string FilePath;

        public static void ChooseLocation()
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DiscordMobileStatus");
            string local = Path.Combine(exeDir, "DiscordMobileStatus.json");
            string roam = Path.Combine(appData, "DiscordMobileStatus.json");
            // đổi tên từ YT Status: mang cấu hình cũ sang
            try
            {
                string oldLocal = Path.Combine(exeDir, "YTStatus.json");
                string oldRoam = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YTStatus"), "YTStatus.json");
                if (!File.Exists(local) && !File.Exists(roam))
                {
                    if (File.Exists(oldLocal)) File.Move(oldLocal, local);
                    else if (File.Exists(oldRoam)) { Directory.CreateDirectory(appData); File.Copy(oldRoam, roam); }
                }
                string oldLog = Path.Combine(exeDir, "YTStatus.log");
                if (File.Exists(oldLog)) File.Delete(oldLog);
                if (File.Exists(oldLog + ".1")) File.Delete(oldLog + ".1");
            }
            catch (Exception) { }
            if (File.Exists(local)) { FilePath = local; }
            else if (File.Exists(roam)) { FilePath = roam; }
            else
            {
                // ưu tiên để cạnh .exe (mang đi máy khác được); thư mục không ghi được thì dùng AppData
                try
                {
                    string probe = Path.Combine(exeDir, ".dms_probe");
                    File.WriteAllText(probe, "x");
                    File.Delete(probe);
                    FilePath = local;
                }
                catch (Exception)
                {
                    Directory.CreateDirectory(appData);
                    FilePath = roam;
                }
            }
            Log.PathFile = Path.Combine(Path.GetDirectoryName(FilePath), "DiscordMobileStatus.log");
        }

        public static Config Load()
        {
            Config c = new Config();
            try
            {
                if (!File.Exists(FilePath)) return c;
                Dictionary<string, object> d = U.Json.DeserializeObject(File.ReadAllText(FilePath, Encoding.UTF8)) as Dictionary<string, object>;
                if (d == null) return c;
                c.Channel = U.Str(d, "kenh") ?? "";
                c.Server = U.Str(d, "server") ?? c.Server;
                // Client ID cố định: bỏ qua ID cũ người dùng tự tạo trong file cấu hình
                c.ShowPaused = U.Bool(d, "hien_khi_tam_dung");
                c.Hidden = U.Bool(d, "tam_an");
                c.Balloon = U.Get(d, "nhac_khay") == null || U.Bool(d, "nhac_khay");
                c.UsePc = U.Get(d, "trinh_duyet_pc") == null || U.Bool(d, "trinh_duyet_pc");
                c.ShareMusic = U.Get(d, "chia_se_ytmusic") == null || U.Bool(d, "chia_se_ytmusic");
                c.ShareVideo = U.Get(d, "chia_se_youtube") == null || U.Bool(d, "chia_se_youtube");
                c.ShareSoundCloud = U.Get(d, "chia_se_soundcloud") == null || U.Bool(d, "chia_se_soundcloud");
                c.ArtTopic = U.Str(d, "kenh_anh") ?? "";
                c.Lang = U.Str(d, "ngon_ngu") ?? "";
                c.UsePhone = U.Get(d, "dien_thoai") == null ? c.Channel.Length > 0 : U.Bool(d, "dien_thoai");
                c.ShareGame = U.Get(d, "chia_se_game") == null || U.Bool(d, "chia_se_game");
                c.ShareTikTok = U.Bool(d, "chia_se_tiktok");
                c.ShareInsta = U.Bool(d, "chia_se_instagram");
                Dictionary<string, object> gi = U.Get(d, "client_id_game_rieng") as Dictionary<string, object>;
                if (gi != null)
                    foreach (KeyValuePair<string, object> kv in gi)
                    {
                        string v = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                        if (Regex.IsMatch(v ?? "", @"^\d{17,20}$")) c.GameIds[kv.Key] = v;
                    }
            }
            catch (Exception e) { Log.W("Đọc cấu hình lỗi: " + e.Message); }
            return c;
        }

        public void Save()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["kenh"] = Channel;
            d["server"] = Server;
            d["dien_thoai"] = UsePhone;
            d["hien_khi_tam_dung"] = ShowPaused;
            d["tam_an"] = Hidden;
            d["nhac_khay"] = Balloon;
            d["trinh_duyet_pc"] = UsePc;
            d["chia_se_ytmusic"] = ShareMusic;
            d["chia_se_youtube"] = ShareVideo;
            d["chia_se_soundcloud"] = ShareSoundCloud;
            d["kenh_anh"] = ArtTopic;
            d["ngon_ngu"] = Lang;

            d["chia_se_game"] = ShareGame;
            d["chia_se_tiktok"] = ShareTikTok;
            d["chia_se_instagram"] = ShareInsta;
            d["client_id_game_rieng"] = GameIds;
            File.WriteAllText(FilePath, U.Json.Serialize(d), new UTF8Encoding(false));
        }

        public Config Copy() { return (Config)MemberwiseClone(); }

        public string BaseUrl()
        {
            string s = (Server ?? "").Trim().TrimEnd('/');
            if (s.Length == 0) s = "https://ntfy.sh";
            if (!s.StartsWith("http://") && !s.StartsWith("https://")) s = "https://" + s;
            return s;
        }

        /// <summary>Loại này (YouTube / YouTube Music) có đang bật chia sẻ không.</summary>
        public bool Shares(Track t)
        {
            if (t == null) return false;
            if (t.App == "tiktok") return ShareTikTok;
            if (t.App == "instagram") return ShareInsta;
            if (t.App == "soundcloud") return ShareSoundCloud;
            return t.App == "youtube" ? ShareVideo : ShareMusic;
        }

        /// <summary>TikTok / Instagram mỗi cái một ứng dụng Discord riêng -> hồ sơ ghi thẳng "Đang xem TikTok / Instagram".</summary>
        public string SocialId(string app) { return app == "instagram" ? IdInsta : IdTikTok; }

        public string ClientIdFor(Track t)
        {
            if (t != null && t.IsSocial) return SocialId(t.App);
            if (t != null && t.App == "soundcloud") return IdSoundCloud;
            if (t != null && t.App == "youtube" && IdVideo.Length > 0) return IdVideo;
            return IdMusic.Length > 0 ? IdMusic : IdVideo;
        }

        public bool Ready() { return true; }

        /// <summary>Client ID cho game: ID riêng của game đó (theo tên hoặc tên gói), không có thì ID chung "Game di động".</summary>
        public string GameClientIdFor(GameTrack g, out bool own)
        {
            own = false;
            if (g == null) return "";
            foreach (KeyValuePair<string, string> kv in GameIds)
            {
                if (string.Equals(kv.Key.Trim(), g.Name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(kv.Key.Trim(), g.Pkg, StringComparison.OrdinalIgnoreCase)) { own = true; return kv.Value; }
            }
            return IdGame;
        }

        public bool PhoneReady() { return UsePhone && Regex.IsMatch(Channel ?? "", "^[A-Za-z0-9_-]{6,64}$"); }

        public static string RandomTopic(string prefix)
        {
            const string a = "abcdefghjkmnpqrstuvwxyz23456789";
            byte[] b = new byte[16];
            using (System.Security.Cryptography.RandomNumberGenerator r = System.Security.Cryptography.RandomNumberGenerator.Create()) r.GetBytes(b);
            StringBuilder sb = new StringBuilder(prefix);
            foreach (byte x in b) sb.Append(a[x % a.Length]);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Tiến trình phụ (chính file exe này chạy với --helper, chỉ ngủ) để dòng "Đang chơi" có PID riêng:
    /// một số bản Discord gộp trạng thái theo PID, nếu dùng chung PID thì game sẽ đè mất dòng nhạc.
    /// Tự thoát khi app chính thoát.
    /// </summary>
    static class Helper
    {
        static Process proc;

        public static int Pid()
        {
            try
            {
                if (proc != null && !proc.HasExited) return proc.Id;
                ProcessStartInfo si = new ProcessStartInfo(Application.ExecutablePath, "--helper " + Process.GetCurrentProcess().Id);
                si.UseShellExecute = false;
                si.CreateNoWindow = true;
                proc = Process.Start(si);
                return proc.Id;
            }
            catch (Exception) { return 0; }
        }

        public static void Kill()
        {
            try { if (proc != null && !proc.HasExited) proc.Kill(); } catch (Exception) { }
        }

        /// <summary>Chạy ở tiến trình phụ: chờ app chính thoát rồi thoát theo. Gần như không tốn tài nguyên.</summary>
        public static void Run(string parentPid)
        {
            try
            {
                using (Process parent = Process.GetProcessById(int.Parse(parentPid)))
                    parent.WaitForExit();
            }
            catch (Exception) { }
        }
    }

    static class AutoStart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "Discord Mobile Status";
        const string OldName = "YT Status";

        static string Cmd() { return "\"" + Application.ExecutablePath + "\" --an"; }

        public static bool IsOn()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
                return k != null && k.GetValue(Name) != null;
        }

        public static void Set(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (on) k.SetValue(Name, Cmd());
                else if (k.GetValue(Name) != null) k.DeleteValue(Name);
            }
        }

        /// <summary>Đã bật mà .exe bị chuyển chỗ / đổi tên -> cập nhật đường dẫn mới; chuyển mục cũ của YT Status.</summary>
        public static void Refresh()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key, true))
                {
                    if (k == null) return;
                    if (k.GetValue(OldName) != null)
                    {
                        k.DeleteValue(OldName);
                        k.SetValue(Name, Cmd());
                    }
                    object v = k.GetValue(Name);
                    if (v != null && (string)v != Cmd()) k.SetValue(Name, Cmd());
                }
            }
            catch (Exception) { }
        }
    }

    // ================================================================ bài đang phát
    class Track
    {
        public string Title = "", Artist = "", Album = "", App = "ytmusic", MediaId = "", ArtUrl = "", Cover = "";
        public long DurationMs, StartMs, ReceivedMs, SetMs;
        public bool Playing;
        public string Source = "phone";      // "phone" hoặc "pc"
        public bool IsSocial { get { return App == "tiktok" || App == "instagram"; } }
        public static string AppName(string app)
        {
            switch (app)
            {
                case "tiktok": return "TikTok";
                case "instagram": return "Instagram";
                case "youtube": return "YouTube";
                case "soundcloud": return "SoundCloud";
                default: return "YouTube Music";
            }
        }

        public const long EndGraceMs = 45000;          // hết bài mà không có bài mới -> ẩn
        public const long PauseKeepMs = 5 * 60000;     // (khi bật "vẫn hiện khi tạm dừng") quá 5 phút -> ẩn
        public const long PcSilentMs = 30000;          // bài trên PC không được làm mới -> ẩn
        public const long LiveSilentMs = 25 * 60000;   // livestream: điện thoại nhắc mỗi 10 phút

        /// <summary>Tin từ điện thoại -> bài. Trả null kèm stop=true khi điện thoại báo dừng. Tin lạ -> FormatException.</summary>
        public static Track Parse(string text, long serverTimeS, string attachmentUrl, out bool stop)
        {
            stop = false;
            Dictionary<string, object> d;
            try { d = U.Json.DeserializeObject(text) as Dictionary<string, object>; }
            catch (Exception) { throw new FormatException("không phải JSON"); }
            if (d == null || U.ToLong(U.Get(d, "v"), 0, 99) != 1) throw new FormatException("không phải tin nhạc");
            if (U.Bool(d, "stop")) { stop = true; return null; }
            Track t = new Track();
            t.Title = U.Clean(U.Get(d, "t"), 128);
            if (t.Title.Length == 0) throw new FormatException("thiếu tên bài");
            t.Artist = U.Clean(U.Get(d, "a"), 128);
            t.Album = U.Clean(U.Get(d, "al"), 128);
            string ap = U.Str(d, "app");
            t.App = ap == "youtube" ? "youtube" : ap == "soundcloud" ? "soundcloud" : "ytmusic";
            string id = U.Clean(U.Get(d, "id"), 11);
            t.MediaId = Regex.IsMatch(id, "^[A-Za-z0-9_-]{11}$") ? id : "";
            long maxMs = 48L * 3600 * 1000;
            t.DurationMs = U.ToLong(U.Get(d, "d"), 0, maxMs);
            long pos = U.ToLong(U.Get(d, "p"), 0, maxMs);
            if (t.DurationMs > 0 && pos > t.DurationMs) pos = t.DurationMs;
            t.Playing = U.Bool(d, "pl");
            long now = U.NowMs();
            long sent = U.ToLong(U.Get(d, "ts"), 0, 100000000000000L);
            if (sent == 0) sent = now;
            // đồng hồ điện thoại lệch quá 10 giây -> dùng giờ của ntfy
            if (serverTimeS > 0 && Math.Abs(serverTimeS * 1000 - sent) > 10000) sent = serverTimeS * 1000;
            t.StartMs = sent - pos;
            t.ReceivedMs = now;
            string art = attachmentUrl ?? U.Clean(U.Get(d, "art"), 300);
            t.ArtUrl = art.StartsWith("https://") ? art : "";
            return t;
        }

        public bool Expired(bool showPaused, long now)
        {
            if (Source == "phone-social") return now - ReceivedMs > GameTrack.SilentMs;
            // PC đọc lại mỗi 2–8 giây: quá 30 giây không thấy nữa (tắt tab, trình duyệt treo) -> ẩn, không chờ hết bài
            if (Source == "pc" && Playing && now - ReceivedMs > PcSilentMs) return true;
            if (!Playing) return !showPaused || now - ReceivedMs > PauseKeepMs;
            if (DurationMs > 0) return now > StartMs + DurationMs + EndGraceMs;
            return now - ReceivedMs > LiveSilentMs;
        }

        public string Label()
        {
            return Title + (Artist.Length > 0 ? " — " + Artist : "");
        }

        static readonly Dictionary<string, string> ItunesCache = new Dictionary<string, string>();

        /// <summary>Ảnh bìa: ảnh từ điện thoại > ảnh thu nhỏ video YouTube > bìa album trên iTunes.</summary>
        public void FindCover()
        {
            if (ArtUrl.Length > 0) { Cover = ArtUrl; return; }
            if (MediaId.Length > 0) { Cover = "https://i.ytimg.com/vi/" + MediaId + "/hqdefault.jpg"; return; }
            string key = Title + "\n" + Artist;
            lock (ItunesCache)
            {
                string c;
                if (ItunesCache.TryGetValue(key, out c)) { Cover = c; return; }
            }
            string url = "";
            try
            {
                string q = Uri.EscapeDataString(Title + " " + Artist);
                string body = U.HttpGet("https://itunes.apple.com/search?entity=song&limit=1&term=" + q, 6000);
                Dictionary<string, object> r = U.Json.DeserializeObject(body) as Dictionary<string, object>;
                object[] res = U.Get(r, "results") as object[];
                if (res == null)
                {
                    System.Collections.ArrayList al = U.Get(r, "results") as System.Collections.ArrayList;
                    if (al != null) res = al.ToArray();
                }
                if (res != null && res.Length > 0)
                {
                    string a = U.Str(res[0] as Dictionary<string, object>, "artworkUrl100");
                    if (!string.IsNullOrEmpty(a)) url = a.Replace("100x100bb", "512x512bb");
                }
            }
            catch (Exception) { }
            lock (ItunesCache)
            {
                if (ItunesCache.Count > 300) ItunesCache.Clear();
                ItunesCache[key] = url;
            }
            Cover = url;
        }

        /// <summary>mode: "full" (đầy đủ), "plain" (bỏ trường mới), "playing" (đổi sang Đang chơi cho Discord rất cũ).</summary>
        public Dictionary<string, object> Activity(string mode)
        {
            bool music = App == "ytmusic" || App == "soundcloud";
            string appName = AppName(App);
            string who = Artist.Length > 0 ? Artist : appName;
            bool phoneSocial = Source == "phone-social";
            Dictionary<string, object> act = new Dictionary<string, object>();
            act["type"] = mode == "playing" ? 0 : (music ? 2 : 3);     // 2 = Đang nghe, 3 = Đang xem
            if (phoneSocial)
            {
                // ứng dụng Discord đã mang tên "TikTok" / "Instagram" -> chỉ cần ghi nơi xem
                act["details"] = U.Fit(L.T("Lướt ", "Scrolling ") + appName);
                act["state"] = U.Fit(L.OnMobile());
            }
            else
            {
                act["details"] = U.Fit(Title);
                act["state"] = Playing ? U.Fit(who) : U.Fit(L.T("Tạm dừng · ", "Paused · ") + who);
            }
            Dictionary<string, object> assets = new Dictionary<string, object>();
            assets["small_image"] = App;                              // tên ảnh ở Developer Portal › Rich Presence › Art Assets
            assets["small_text"] = appName;
            string cover = Cover.Length > 0 ? Cover : ArtUrl;
            if (cover.Length > 0)
            {
                assets["large_image"] = cover;
                assets["large_text"] = U.Fit(Album.Length > 0 ? Album : Title);
            }
            else if (IsSocial)
            {
                assets["large_image"] = App;                          // ảnh "tiktok" / "instagram" ở Art Assets
                assets["large_text"] = appName;
                assets.Remove("small_image");
            }
            act["assets"] = assets;
            act["instance"] = false;
            if (mode == "full") act["status_display_type"] = 2;       // danh sách thành viên hiện "Đang nghe <tên bài>"
            if (Playing)
            {
                Dictionary<string, object> ts = new Dictionary<string, object>();
                ts["start"] = StartMs;
                // TikTok / Instagram: video ngắn lặp lại -> chỉ đếm thời gian đã xem, không vẽ thanh tiến độ
                if (DurationMs > 0 && !IsSocial) ts["end"] = StartMs + DurationMs;
                act["timestamps"] = ts;
            }
            return act;
        }

        /// <summary>Tin "đang lướt TikTok / Instagram" từ điện thoại -> một "bài" đặc biệt chỉ có tên app + thời gian.</summary>
        public static Track Social(string app, long startMs, long receivedMs)
        {
            Track t = new Track();
            t.App = app;
            t.Title = AppName(app);
            t.Artist = "";
            t.Playing = true;
            t.StartMs = startMs;
            t.ReceivedMs = receivedMs;
            t.Source = "phone-social";
            return t;
        }

        public string Signature()
        {
            return string.Join("|", new string[] { Title, Artist, App, Playing.ToString(), Cover, StartMs.ToString(), DurationMs.ToString() });
        }

        public static Track Demo()
        {
            Track t = new Track();
            t.Title = L.T("Bài thử của Discord Mobile Status", "Discord Mobile Status test track");
            t.Artist = L.App;
            t.Album = L.T("Thử", "Test");
            t.Playing = true;
            t.DurationMs = 200000;
            t.StartMs = U.NowMs() - 30000;
            t.ReceivedMs = U.NowMs();
            t.Cover = "https://i.ytimg.com/vi/dQw4w9WgXcQ/hqdefault.jpg";
            return t;
        }
    }


    // ================================================================ game trên điện thoại
    class GameTrack
    {
        public string Pkg = "", Name = "", Icon = "";
        public long StartMs, ReceivedMs;
        public const long SilentMs = 12 * 60000;     // điện thoại nhắc mỗi 5 phút; im 12 phút -> coi như đã thoát (lỡ mất tin "thoát")

        /// <summary>Tin game {"v":2,"k":"game",...}. Trả null + stop=true khi điện thoại báo thoát game.</summary>
        public static GameTrack Parse(Dictionary<string, object> d, string attachmentUrl, long serverTimeS, out bool stop)
        {
            stop = false;
            if (U.Bool(d, "stop")) { stop = true; return null; }
            GameTrack g = new GameTrack();
            g.Name = U.Clean(U.Get(d, "n"), 100);
            if (g.Name.Length == 0) throw new FormatException("thiếu tên game");
            g.Pkg = U.Clean(U.Get(d, "pkg"), 200);
            long now = U.NowMs();
            long sent = U.ToLong(U.Get(d, "ts"), 0, 100000000000000L);
            long skew = (serverTimeS > 0 && sent > 0 && Math.Abs(serverTimeS * 1000 - sent) > 10000) ? serverTimeS * 1000 - sent : 0;
            g.StartMs = U.ToLong(U.Get(d, "st"), 0, 100000000000000L) + skew;
            if (g.StartMs <= 0 || g.StartMs > now + 60000 || now - g.StartMs > 24L * 3600 * 1000) g.StartMs = now;
            string icon = attachmentUrl ?? U.Clean(U.Get(d, "icon"), 300);
            g.Icon = icon.StartsWith("https://") ? icon : "";
            g.ReceivedMs = serverTimeS > 0 ? Math.Min(now, serverTimeS * 1000) : now;
            return g;
        }

        public bool Expired(long now) { return now - ReceivedMs > SilentMs; }

        public string Signature() { return Pkg + "|" + Name + "|" + StartMs + "|" + Icon; }

        /// <param name="own">true = ứng dụng Discord mang đúng tên game (khỏi ghi tên game lần nữa).</param>
        /// <param name="rich">false = bỏ trường mới cho Discord bản cũ.</param>
        public Dictionary<string, object> Activity(bool own, bool rich)
        {
            Dictionary<string, object> act = new Dictionary<string, object>();
            act["type"] = 0;                                  // 0 = Đang chơi
            if (own) act["details"] = U.Fit(L.OnMobile());
            else
            {
                act["details"] = U.Fit(Name);
                act["state"] = U.Fit(L.OnMobile());
                if (rich) act["status_display_type"] = 2;      // danh sách thành viên hiện "Đang chơi <tên game>"
            }
            if (Icon.Length > 0)
            {
                Dictionary<string, object> assets = new Dictionary<string, object>();
                assets["large_image"] = Icon;
                assets["large_text"] = U.Fit(Name);
                act["assets"] = assets;
            }
            Dictionary<string, object> ts = new Dictionary<string, object>();
            ts["start"] = StartMs;
            act["timestamps"] = ts;
            act["instance"] = false;
            return act;
        }
    }

    // ================================================================ YouTube trên trình duyệt của PC
    // Windows cho app đọc "đang phát gì" của mọi trình duyệt (bảng điều khiển media của Windows).
    // Nhận ra YouTube / YouTube Music nhờ tiêu đề cửa sổ trình duyệt.
    static class PcMedia
    {
        // không dùng Environment.OSVersion: exe không khai báo Windows 10 sẽ bị báo là Windows 8 (6.2)
        static int supported = -1;
        public static bool Supported
        {
            get
            {
                if (supported < 0)
                {
                    try { supported = Type.GetType(MgrType, false) != null ? 1 : 0; }
                    catch (Exception) { supported = 0; }
                }
                return supported == 1;
            }
        }

        const string MgrType = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType=WindowsRuntime";

        public class Info
        {
            public string Title = "", Artist = "", Album = "", App = "youtube";      // App: youtube / ytmusic / tiktok / instagram
            public long DurationMs, PositionMs;
            public bool Playing;
            public byte[] Thumb;
            public string ThumbType = "image/png";
        }

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lp);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        delegate bool EnumProc(IntPtr h, IntPtr lp);

        const string TabMark = "\u0001tab";     // đánh dấu tên lấy từ thanh tab (không phải tiêu đề cửa sổ)

        /// <summary>Tên MỌI tab của các cửa sổ trình duyệt (kể cả tab đang bị che), đọc qua UI Automation của Windows.
        /// Chỉ gọi khi không nhận ra trang bằng tiêu đề cửa sổ, vì tốn hơn.</summary>
        static List<string> TabTitles() { return Uia(BrowserWindows(null), ReadTabs); }

        /// <summary>Cửa sổ trình duyệt đang hiện (Chrome, Edge, Cốc Cốc, Brave, Opera, Firefox). probe != null: chỉ cửa sổ có tên bài.</summary>
        static List<IntPtr> BrowserWindows(string probe)
        {
            List<IntPtr> hs = new List<IntPtr>();
            EnumWindows(delegate (IntPtr h, IntPtr lp)
            {
                if (!IsWindowVisible(h)) return true;
                StringBuilder cn = new StringBuilder(64);
                GetClassName(h, cn, cn.Capacity);
                string c = cn.ToString();
                if (c != "Chrome_WidgetWin_1" && c != "MozillaWindowClass") return true;
                int n = GetWindowTextLength(h);
                if (n <= 0 || n > 1000) return true;
                StringBuilder sb = new StringBuilder(n + 1);
                GetWindowText(h, sb, sb.Capacity);
                string w = Norm(sb.ToString());
                if (IsBrowserWindow(w) && (probe == null || Match(w, probe))) hs.Add(h);   // bỏ Discord, VS Code… (cũng là Chrome_WidgetWin_1)
                return true;
            }, IntPtr.Zero);
            return hs;
        }

        /// <summary>Địa chỉ trang trên thanh địa chỉ của các cửa sổ (tab đang xem của mỗi cửa sổ).</summary>
        static List<string> Urls(List<IntPtr> hs) { return Uia(hs, ReadUrl); }

        static void ReadUrl(IntPtr h, List<string> found)
        {
            AutomationElement root = AutomationElement.FromHandle(h);
            // ô nhập đầu tiên của cửa sổ = thanh địa chỉ (nằm trước nội dung trang)
            AutomationElement edit = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            if (edit == null) return;
            object v = edit.GetCurrentPropertyValue(ValuePattern.ValueProperty, true);
            string u = v as string;
            if (u != null && Regex.IsMatch(u.Trim(), @"^(https?://)?([a-z0-9-]+\.)+[a-z]{2,}(:\d+)?(/|$)", RegexOptions.IgnoreCase)) found.Add(u.Trim().ToLowerInvariant());
        }

        /// <summary>Trang nào theo địa chỉ; null = không phải trang hỗ trợ.</summary>
        static string SiteOfUrl(string u)
        {
            if (Regex.IsMatch(u, @"(^|[/.])music\.youtube\.com")) return "ytmusic";
            if (Regex.IsMatch(u, @"(^|[/.])(youtube\.com|youtu\.be)")) return "youtube";
            if (Regex.IsMatch(u, @"(^|[/.])soundcloud\.com")) return "soundcloud";
            if (Regex.IsMatch(u, @"(^|[/.])tiktok\.com")) return "tiktok";
            if (Regex.IsMatch(u, @"(^|[/.])instagram\.com")) return "instagram";
            return null;
        }

        /// <summary>Chạy việc đọc UI Automation trên luồng riêng, quá 2,5 giây thì bỏ (trình duyệt bận không làm treo app).</summary>
        static List<string> Uia(List<IntPtr> hs, Action<IntPtr, List<string>> work)
        {
            List<string> list = new List<string>();
            if (hs.Count == 0) return list;
            lock (TabLock)
            {
                if (tabBusy) return list;          // lần đọc trước còn treo (trình duyệt bận) -> bỏ qua
                tabBusy = true;
            }
            List<string> found = new List<string>();
            Thread th = new Thread(delegate ()
            {
                try
                {
                    foreach (IntPtr h in hs)
                    {
                        try { work(h, found); } catch (Exception) { }
                    }
                }
                finally { lock (TabLock) tabBusy = false; }
            });
            th.IsBackground = true;
            th.Priority = ThreadPriority.Lowest;
            th.SetApartmentState(ApartmentState.MTA);
            th.Start();
            if (th.Join(2500)) list.AddRange(found);     // quá 2,5 giây thì thôi, không để luồng chính chờ
            return list;
        }

        static readonly object TabLock = new object();
        static bool tabBusy;

        static void ReadTabs(IntPtr h, List<string> found)
        {
            CacheRequest cr = new CacheRequest();
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.ControlTypeProperty);
            using (cr.Activate())
            {
                AutomationElement root = AutomationElement.FromHandle(h);
                // thanh tab đứng trước nội dung trang -> tìm nhanh; không quét cả trang (trang web cũng có "tab")
                AutomationElement strip = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Tab));
                if (strip != null)
                {
                    foreach (AutomationElement t in strip.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem)))
                    {
                        string n = t.Cached.Name;
                        if (!string.IsNullOrEmpty(n) && found.Count < 300) found.Add(n + TabMark);
                    }
                    return;
                }
            }
            int budget = 800;
            WalkTabs(AutomationElement.FromHandle(h), 0, found, ref budget);     // tab dọc (Edge) / Firefox: đi tay
        }

        static void WalkTabs(AutomationElement e, int depth, List<string> list, ref int budget)
        {
            TreeWalker tw = TreeWalker.ControlViewWalker;
            AutomationElement c = tw.GetFirstChild(e);
            while (c != null && budget > 0)
            {
                budget--;
                ControlType ct = c.Current.ControlType;
                if (ct == ControlType.TabItem)
                {
                    string n = c.Current.Name;
                    if (!string.IsNullOrEmpty(n) && list.Count < 300) list.Add(n + TabMark);
                }
                else if (ct != ControlType.Document && depth < 14) WalkTabs(c, depth + 1, list, ref budget);   // không đi vào nội dung trang web
                c = tw.GetNextSibling(c);
            }
        }

        static readonly Dictionary<string, DateTime> TabScanAt = new Dictionary<string, DateTime>();   // tên bài -> lần đọc thanh tab gần nhất

        static List<string> WindowTitles()
        {
            List<string> list = new List<string>();
            EnumWindows(delegate (IntPtr h, IntPtr lp)
            {
                if (!IsWindowVisible(h)) return true;
                int n = GetWindowTextLength(h);
                if (n <= 0 || n > 1000) return true;
                StringBuilder sb = new StringBuilder(n + 1);
                GetWindowText(h, sb, sb.Capacity);
                list.Add(sb.ToString());       // lấy hết, lọc theo tên bài ở ClassifyNow (tab SoundCloud đang phát có tên "▶ Bài" không chữ SoundCloud)
                return true;
            }, IntPtr.Zero);
            return list;
        }

        static readonly Dictionary<string, string> AppCache = new Dictionary<string, string>();   // tên bài -> youtube/ytmusic

        /// <summary>Tên bài đang phát thuộc YouTube hay YouTube Music? null = không nhận ra.</summary>
        // trình phát nhạc riêng (không phải trình duyệt) -> không bao giờ coi là YouTube
        static readonly string[] NotBrowser = { "spotify", "zunemusic", "zunevideo", "microsoft.media", "vlc", "foobar", "aimp",
                                                "itunes", "musicbee", "winamp", "potplayer", "mpc-hc", "groove", "tidal", "deezer" };

        static readonly string[] Browsers = { "chrome", "msedge", "edge", "firefox", "opera", "brave", "vivaldi", "coccoc", "browser", "arc" };

        static bool IsBrowser(string src)
        {
            foreach (string b in Browsers) if (src.Contains(b)) return true;
            return false;
        }

        // cùng bài thì khỏi quét lại các cửa sổ liên tục: quét lại sau 10 s (đã nhận ra) / 4 s (chưa nhận ra)
        static string lastKey;
        static string lastApp;
        static DateTime lastScan = DateTime.MinValue;

        static string Classify(string title, string artist, string album, string sourceId, bool playing)
        {
            string key = title + "\n" + artist + "\n" + sourceId + "\n" + playing;
            if (key == lastKey && (DateTime.UtcNow - lastScan).TotalSeconds < (lastApp != null ? 10 : 4)) return lastApp;
            lastKey = key;
            lastScan = DateTime.UtcNow;
            lastApp = ClassifyNow(title, artist, album, sourceId, playing);
            return lastApp;
        }

        /// <summary>Chữ thường, bỏ dấu ▶/▷ và khoảng trắng thừa — để so tên bài với tiêu đề cửa sổ.</summary>
        static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\uFE0F", "").Replace("\u200B", "").Replace("▶", " ").Replace("▷", " ").Replace("⏸", " ");
            return Regex.Replace(s, @"\s+", " ").Trim().ToLowerInvariant();
        }

        static bool Has(string normText, string word) { return normText.IndexOf(word, StringComparison.Ordinal) >= 0; }

        /// <summary>Cửa sổ có chứa tên bài? Tên ngắn (dưới 8 chữ) phải đứng đầu tiêu đề, tránh khớp nhầm kiểu "Intro".</summary>
        static bool Match(string normWin, string probe)
        {
            if (probe.Length < 3) return false;
            return probe.Length < 8 ? normWin.StartsWith(probe, StringComparison.Ordinal) : Has(normWin, probe);
        }

        // đuôi tiêu đề cửa sổ của trình duyệt
        static readonly string[] BrowserTails = { "google chrome", "microsoft edge", "mozilla firefox", "opera", "brave", "cốc cốc", "coc coc", "vivaldi", "arc" };

        static bool IsBrowserWindow(string normWin)
        {
            if (normWin.EndsWith(TabMark, StringComparison.Ordinal)) return true;
            foreach (string b in BrowserTails) if (normWin.EndsWith(b, StringComparison.Ordinal)) return true;
            return false;
        }

        static bool IsDomain(string s) { return Regex.IsMatch(s ?? "", @"^(www\.|m\.)?[a-z0-9-]+\.(com|net|org|vn)$", RegexOptions.IgnoreCase); }

        // trang khác cũng thêm "▶" vào tên tab -> không coi là SoundCloud
        static readonly string[] OtherPlayers = { "youtube", "spotify", "deezer", "bandcamp", "mixcloud", "netflix", "twitch", "tiktok", "instagram", "facebook", "zing", "nhaccuatui" };

        static readonly HashSet<string> LoggedUnknown = new HashSet<string>();
        static readonly Dictionary<string, KeyValuePair<string, DateTime>> SiteMem = new Dictionary<string, KeyValuePair<string, DateTime>>();   // trình duyệt -> trang vừa phát

        /// <summary>SoundCloud / TikTok / Instagram nhận được chắc chắn từ thông tin bài hoặc tab đang mở; null = chưa biết.</summary>
        static string SiteOf(string nt, string probe, string artist, string album, List<string> raw, List<string> wins)
        {
            // 1) chính thông tin bài đã mang tên trang (Chrome để tên trang / tên miền khi trang không tự khai báo)
            string meta = Norm(artist) + " | " + Norm(album);
            if (Has(meta, "soundcloud")) return "soundcloud";
            if (Has(meta, "tiktok.com")) return "tiktok";
            if (Has(meta, "instagram.com")) return "instagram";
            // tên phát mang đuôi tên trang: chỉ tin khi không có kênh / nghệ sĩ (YouTube luôn có tên kênh)
            string na = Norm(artist);
            if (na.Length == 0 || IsDomain(na))
            {
                if (nt == "tiktok" || nt.StartsWith("tiktok - ") || nt.StartsWith("tiktok – ") || Regex.IsMatch(nt, @"[|•\-–]\s*tiktok$")) return "tiktok";
                if (nt == "instagram" || Has(nt, " on instagram:") || Regex.IsMatch(nt, @"[|•\-–]\s*instagram( reels?)?$")) return "instagram";
            }
            // 2) cửa sổ trình duyệt đang mở đúng tab đó
            for (int k = 0; k < wins.Count; k++)
                {
                    string w = wins[k];
                    if (!Match(w, probe) || Has(w, "youtube")) continue;
                    if (Has(w, "soundcloud")) return "soundcloud";
                    if (Has(w, "tiktok")) return "tiktok";
                    if (Has(w, "instagram")) return "instagram";
                    // SoundCloud đổi tên tab thành "▶ Tên bài by Người đăng" khi đang phát
                    if (raw[k].TrimStart().StartsWith("▶") && IsBrowserWindow(w))
                    {
                        bool other = false;
                        foreach (string o in OtherPlayers) if (Has(w, o)) { other = true; break; }
                        if (!other) return "soundcloud";
                    }
                }
            // 3) tên phát đúng bằng tên trang ("TikTok - Make Your Day") -> cửa sổ trình duyệt đang mở trang đó là đủ
            if (nt == "tiktok" || nt.StartsWith("tiktok - ") || nt == "instagram")
            {
                string site = nt.StartsWith("tiktok") ? "tiktok" : "instagram";
                foreach (string w in wins) if (w.StartsWith(site, StringComparison.Ordinal) && IsBrowserWindow(w)) return site;
            }
            return null;
        }

        static string ClassifyNow(string title, string artist, string album, string sourceId, bool playing)
        {
            string src = (sourceId ?? "").ToLowerInvariant();
            foreach (string n in NotBrowser) if (src.Contains(n)) return null;
            if (src.Contains("cinhimbnkkaeohfgghhklpknlkffjgod")) return "ytmusic";     // app YouTube Music cài từ Chrome
            // Firefox báo mã dạng "308046B0AF4A39CB" thay vì tên
            bool br = IsBrowser(src) || Regex.IsMatch(src, "^[0-9a-f]{16}$");
            string nt = Norm(title);
            if (nt.Length == 0) return null;
            string probe = nt.Length > 40 ? nt.Substring(0, 40) : nt;     // tên tab dài có thể bị cắt
            List<string> raw = WindowTitles();
            List<string> wins = new List<string>(raw.Count);
            foreach (string r in raw) wins.Add(Norm(r));
            string app = null;
            bool sure = false;       // nhận ra từ bằng chứng trực tiếp (tab đang mở / thông tin bài)
            // tên bài đang nằm trong một cửa sổ YouTube -> chắc chắn là YouTube (kể cả khi tên video có chữ "TikTok")
            foreach (string w in wins)
                if (Has(w, "youtube") && Match(w, probe)) { app = Has(w, "youtube music") ? "ytmusic" : "youtube"; sure = true; break; }
            if (app == null && br)
            {
                app = SiteOf(nt, probe, artist, album, raw, wins);
                if (app != null) sure = true;
            }
            bool known;
            lock (AppCache) known = AppCache.ContainsKey(title);
            if (app == null && br && playing && !known)
            {
                // tiêu đề không đủ -> đọc thanh địa chỉ / tên mọi tab (tối đa 1 lần / 20 giây cho mỗi bài)
                bool due;
                lock (TabScanAt)
                {
                    DateTime last;
                    due = !TabScanAt.TryGetValue(title, out last) || (DateTime.UtcNow - last).TotalSeconds > 20;
                    if (due)
                    {
                        if (TabScanAt.Count > 200) TabScanAt.Clear();
                        TabScanAt[title] = DateTime.UtcNow;
                    }
                }
                if (due)
                {
                    // a) cửa sổ đang mở đúng tab đó (tên trang không ghi tên web, vd. SoundCloud "Bài in Playlist") -> đọc thanh địa chỉ
                    foreach (string u in Urls(BrowserWindows(probe)))
                    {
                        app = SiteOfUrl(u);
                        if (app != null) { sure = true; break; }
                    }
                    // b) tab đang phát bị tab khác che -> đọc tên mọi tab
                    if (app == null)
                    {
                        List<string> tr = new List<string>(), tw = new List<string>();
                        foreach (string t in TabTitles())
                        {
                            string nw = Norm(t);
                            if (Match(nw, probe)) { tr.Add(t); tw.Add(nw); }      // chỉ giữ tab có đúng tên bài
                        }
                        foreach (string w in tw)
                            if (Has(w, "youtube")) { app = Has(w, "youtube music") ? "ytmusic" : "youtube"; sure = true; break; }
                        if (app == null && tw.Count > 0)
                        {
                            app = SiteOf(nt, probe, artist, album, tr, tw);
                            if (app != null) sure = true;
                        }
                        raw.AddRange(tr);
                        wins.AddRange(tw);
                    }
                }
            }
            List<string> hit = null;
            bool fromMem = false;
            lock (AppCache)
            {
                if (app == null) AppCache.TryGetValue(title, out app);     // tab bị che bởi tab khác -> nhớ lần nhận ra trước
                if (app == null && br && playing)
                {
                    hit = new List<string>();
                    foreach (string w in wins) if (Match(w, probe)) hit.Add(U.Clean(w.Replace(TabMark, " [tab]"), 120));
                    // trình duyệt này vừa phát SoundCloud / YouTube… chưa tới 90 giây -> bài kế tiếp tự chạy của cùng trang
                    // (tab bị che, tên tab không ghi tên web). Tên tab mang tên web khác thì không đoán.
                    bool otherSite = false;
                    foreach (string w in hit)
                        foreach (string o in OtherPlayers) if (Has(w, o)) { otherSite = true; break; }
                    KeyValuePair<string, DateTime> m;
                    if (!otherSite && SiteMem.TryGetValue(src, out m) && (DateTime.UtcNow - m.Value).TotalSeconds < 90) { app = m.Key; fromMem = true; }
                }
                if (app == null)
                    foreach (string w in wins)
                        if (Has(w, "youtube music")) { app = "ytmusic"; break; }
                if (app == null && br)
                    foreach (string w in wins)
                        if (Has(w, "- youtube")) { app = "youtube"; break; }
                if (app != null)
                {
                    if (AppCache.Count > 300) AppCache.Clear();
                    AppCache[title] = app;
                    if ((sure || fromMem) && playing) SiteMem[src] = new KeyValuePair<string, DateTime>(app, DateTime.UtcNow);
                }
                else if (br && LoggedUnknown.Count < 50 && LoggedUnknown.Add(title))
                {
                    // ghi lại để biết trang ghi tên tab ra sao (chỉ tên cửa sổ có chứa tên bài)
                    Log.W("Không nhận ra trang của \"" + U.Clean(title, 80) + "\" (nghệ sĩ: " + U.Clean(artist, 60) + "; nguồn: " + U.Clean(src, 60)
                          + "; cửa sổ khớp: " + (hit == null || hit.Count == 0 ? "không có — tab đang bị che" : string.Join(" ‖ ", hit.ToArray())) + ")");
                }
            }
            return app;
        }

        // Thư viện media của Windows (WinRT) được nạp lúc chạy bằng reflection, nên build không cần tham chiếu thêm gì.
        static Type tMgr, tSession, tProps;
        static MethodInfo asTaskGeneric, asStreamForRead;
        static object mgr;
        static MethodInfo getEnum;

        static void Init()
        {
            if (mgr != null) return;
            tMgr = Type.GetType(MgrType, true);
            Assembly rt;
            try { rt = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089"); }
            catch (Exception)
            {
                rt = Assembly.LoadFrom(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "System.Runtime.WindowsRuntime.dll"));
            }
            foreach (MethodInfo m in rt.GetType("System.WindowsRuntimeSystemExtensions", true).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                ParameterInfo[] ps = m.GetParameters();
                if (m.Name == "AsTask" && m.IsGenericMethodDefinition && ps.Length == 1 && ps[0].ParameterType.Name == "IAsyncOperation`1")
                {
                    asTaskGeneric = m;
                    break;
                }
            }
            if (asTaskGeneric == null) throw new NotSupportedException("thiếu AsTask");
            foreach (MethodInfo m in rt.GetType("System.IO.WindowsRuntimeStreamExtensions", true).GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (m.Name == "AsStreamForRead" && m.GetParameters().Length == 1) { asStreamForRead = m; break; }
            MethodInfo gs = tMgr.GetMethod("GetSessions", Type.EmptyTypes);
            tSession = gs.ReturnType.GetGenericArguments()[0];
            tProps = tSession.GetMethod("TryGetMediaPropertiesAsync", Type.EmptyTypes).ReturnType.GetGenericArguments()[0];
            MethodInfo req = tMgr.GetMethod("RequestAsync", BindingFlags.Public | BindingFlags.Static);
            mgr = Await(req.Invoke(null, null), req.ReturnType);
            Log.W("Đã nối bảng điều khiển media của Windows");
        }

        /// <summary>Chờ một IAsyncOperation&lt;T&gt; của WinRT (tối đa 5 giây).</summary>
        static object Await(object op, Type opType)
        {
            Type res = opType.GetGenericArguments()[0];
            MethodInfo at;
            lock (awaitCache)
            {
                if (!awaitCache.TryGetValue(res, out at)) { at = asTaskGeneric.MakeGenericMethod(res); awaitCache[res] = at; }
            }
            Task t = (Task)at.Invoke(null, new object[] { op });
            if (!t.Wait(5000)) throw new TimeoutException("Windows không trả lời");
            Type tt = t.GetType();
            PropertyInfo rp;
            lock (resultCache)
            {
                if (!resultCache.TryGetValue(tt, out rp)) { rp = tt.GetProperty("Result"); resultCache[tt] = rp; }
            }
            return rp.GetValue(t, null);
        }

        // tra cứu reflection chỉ làm 1 lần cho mỗi (kiểu, tên) rồi nhớ lại -> mỗi lần đọc rất nhẹ
        static readonly Dictionary<string, PropertyInfo> propCache = new Dictionary<string, PropertyInfo>();
        static readonly Dictionary<string, MethodInfo> methCache = new Dictionary<string, MethodInfo>();
        static readonly Dictionary<Type, MethodInfo> awaitCache = new Dictionary<Type, MethodInfo>();
        static readonly Dictionary<Type, PropertyInfo> resultCache = new Dictionary<Type, PropertyInfo>();

        /// <summary>Tìm thuộc tính trên kiểu hoặc các interface cha của nó.</summary>
        static PropertyInfo FindProp(Type t, string name)
        {
            string key = t.FullName + "|" + name;
            PropertyInfo p;
            lock (propCache) { if (propCache.TryGetValue(key, out p)) return p; }
            p = t.GetProperty(name);
            if (p == null)
            {
                foreach (Type i in t.GetInterfaces())
                {
                    p = i.GetProperty(name);
                    if (p != null) break;
                }
            }
            lock (propCache) propCache[key] = p;
            return p;
        }

        static object Get(object o, Type t, string name)
        {
            PropertyInfo p = FindProp(t, name);
            return p == null ? null : p.GetValue(o, null);
        }

        static object Call(object o, Type t, string name, out Type ret)
        {
            string key = t.FullName + "|" + name;
            MethodInfo m;
            lock (methCache)
            {
                if (!methCache.TryGetValue(key, out m))
                {
                    m = t.GetMethod(name, Type.EmptyTypes);
                    methCache[key] = m;
                }
            }
            ret = m.ReturnType;
            return m.Invoke(o, null);
        }

        static string S(object o, Type t, string name)
        {
            object v = Get(o, t, name);
            return v == null ? "" : v.ToString();
        }

        /// <summary>Bài YouTube đang phát (hoặc tạm dừng) trên PC; null nếu không có.</summary>
        public static Info Read(bool wantThumb, out string note)
        {
            note = null;
            Init();
            Type listType;
            object list = Call(mgr, tMgr, "GetSessions", out listType);
            if (getEnum == null) getEnum = typeof(IEnumerable<>).MakeGenericType(tSession).GetMethod("GetEnumerator");
            System.Collections.IEnumerator en = (System.Collections.IEnumerator)getEnum.Invoke(list, null);
            Info best = null;
            while (en.MoveNext())
            {
                object s = en.Current;
                object p;
                bool playing;
                try
                {
                    Type opT;
                    object op = Call(s, tSession, "TryGetMediaPropertiesAsync", out opT);
                    p = Await(op, opT);
                    Type piT;
                    object pi = Call(s, tSession, "GetPlaybackInfo", out piT);
                    playing = S(pi, piT, "PlaybackStatus") == "Playing";
                }
                catch (Exception) { continue; }
                string title = S(p, tProps, "Title").Trim();
                if (title.Length == 0) continue;
                if (best != null && (best.Playing || !playing)) continue;
                string app = Classify(title, S(p, tProps, "Artist"), S(p, tProps, "AlbumTitle"), S(s, tSession, "SourceAppUserModelId"), playing);
                if (app == null)
                {
                    if (playing) note = L.T("Đang phát \"" + U.Clean(title, 40) + "\" — chưa nhận ra trang", "Playing \"" + U.Clean(title, 40) + "\" — site not recognized");
                    continue;
                }
                Info i = new Info();
                i.Title = U.Clean(title.TrimStart('▶', '▷', '\uFE0F', ' '), 128);
                i.Artist = U.Clean(S(p, tProps, "Artist"), 128);
                i.Album = U.Clean(S(p, tProps, "AlbumTitle"), 128);
                i.App = app;
                // trang không khai báo bài -> Chrome để tên miền làm nghệ sĩ ("www.tiktok.com"): bỏ đi cho gọn
                if (IsDomain(i.Artist)) i.Artist = "";
                if (IsDomain(i.Album)) i.Album = "";
                if (app == "soundcloud") i.Artist = Regex.Replace(i.Artist, @"\s*\|\s*SoundCloud$", "", RegexOptions.IgnoreCase);
                i.Playing = playing;
                try
                {
                    Type tlT;
                    object tl = Call(s, tSession, "GetTimelineProperties", out tlT);
                    TimeSpan st = (TimeSpan)Get(tl, tlT, "StartTime");
                    TimeSpan et = (TimeSpan)Get(tl, tlT, "EndTime");
                    TimeSpan ps = (TimeSpan)Get(tl, tlT, "Position");
                    DateTimeOffset lu = (DateTimeOffset)Get(tl, tlT, "LastUpdatedTime");
                    long dur = (long)(et - st).TotalMilliseconds;
                    long pos = (long)(ps - st).TotalMilliseconds;
                    if (playing && lu.Year > 2000)
                    {
                        double gap = (DateTimeOffset.Now - lu).TotalMilliseconds;
                        if (gap > 0 && gap < 6 * 3600 * 1000) pos += (long)gap;
                    }
                    if (dur > 0 && dur < 48L * 3600 * 1000)
                    {
                        i.DurationMs = dur;
                        i.PositionMs = Math.Max(0, Math.Min(pos, dur));
                    }
                }
                catch (Exception) { }
                if (wantThumb && asStreamForRead != null)
                {
                    try
                    {
                        PropertyInfo thP = FindProp(tProps, "Thumbnail");
                        object thumb = thP == null ? null : thP.GetValue(p, null);
                        if (thumb != null)
                        {
                            MethodInfo open = thP.PropertyType.GetMethod("OpenReadAsync", Type.EmptyTypes);
                            object stream = Await(open.Invoke(thumb, null), open.ReturnType);
                            Type stT = open.ReturnType.GetGenericArguments()[0];
                            string ctype = S(stream, stT, "ContentType");
                            using (Stream net = (Stream)asStreamForRead.Invoke(null, new object[] { stream }))
                            using (MemoryStream ms = new MemoryStream())
                            {
                                byte[] buf = new byte[16384];
                                int n;
                                while ((n = net.Read(buf, 0, buf.Length)) > 0)
                                {
                                    ms.Write(buf, 0, n);
                                    if (ms.Length > 1800000) break;
                                }
                                if (ms.Length > 100 && ms.Length <= 1800000)
                                {
                                    i.Thumb = ms.ToArray();
                                    i.ThumbType = ctype.Length > 0 ? ctype : "image/png";
                                }
                            }
                            IDisposable d = stream as IDisposable;
                            if (d != null) d.Dispose();
                        }
                    }
                    catch (Exception) { }
                }
                best = i;
            }
            return best;
        }
    }

    // ================================================================ Discord (IPC cục bộ, cách hợp lệ)
    class RpcException : Exception { public RpcException(string m) : base(m) { } }
    class ActivityRejected : Exception { public ActivityRejected(string m) : base(m) { } }

    class DiscordIpc
    {
        NamedPipeClientStream pipe;
        public readonly string ClientId;
        public string User = "";
        readonly int pid;

        public DiscordIpc(string clientId) : this(clientId, 0) { }

        /// <param name="pidOverride">PID báo cho Discord (0 = PID của app). Kết nối game dùng PID tiến trình phụ.</param>
        public DiscordIpc(string clientId, int pidOverride)
        {
            ClientId = clientId;
            pid = pidOverride > 0 ? pidOverride : Process.GetCurrentProcess().Id;
        }

        public bool Ok { get { return pipe != null && pipe.IsConnected; } }

        public void Connect()
        {
            for (int i = 0; i < 10 && pipe == null; i++)
            {
                NamedPipeClientStream p = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut);
                try { p.Connect(150); pipe = p; }
                catch (Exception) { p.Dispose(); }
            }
            if (pipe == null) throw new RpcException(L.NoDiscord());
            Dictionary<string, object> hs = new Dictionary<string, object>();
            hs["v"] = 1;
            hs["client_id"] = ClientId;
            int op;
            Dictionary<string, object> d;
            try
            {
                Send(0, hs);
                d = Recv(out op);
            }
            catch (IOException e) { Close(); throw new RpcException(e.Message); }
            if (op == 2 || U.Str(d, "evt") != "READY")
            {
                Close();
                throw new RpcException(L.T("Discord từ chối Client ID ", "Discord rejected Client ID ") + ClientId + ": " + (U.Str(d, "message") ?? "?"));
            }
            Dictionary<string, object> user = U.Get(U.Get(d, "data") as Dictionary<string, object>, "user") as Dictionary<string, object>;
            User = U.Str(user, "global_name") ?? U.Str(user, "username") ?? "?";
        }

        public void Close()
        {
            try { if (pipe != null) pipe.Dispose(); } catch (Exception) { }
            pipe = null;
        }

        void Send(int op, object obj)
        {
            byte[] body = Encoding.UTF8.GetBytes(U.Json.Serialize(obj));
            byte[] buf = new byte[8 + body.Length];
            BitConverter.GetBytes(op).CopyTo(buf, 0);
            BitConverter.GetBytes(body.Length).CopyTo(buf, 4);
            body.CopyTo(buf, 8);
            pipe.Write(buf, 0, buf.Length);
            pipe.Flush();
        }

        byte[] ReadN(int n)
        {
            byte[] b = new byte[n];
            int got = 0;
            while (got < n)
            {
                int r = pipe.Read(b, got, n - got);
                if (r <= 0) throw new IOException(L.T("Discord đóng kết nối", "Discord closed the connection"));
                got += r;
            }
            return b;
        }

        Dictionary<string, object> Recv(out int op)
        {
            byte[] h = ReadN(8);
            op = BitConverter.ToInt32(h, 0);
            int len = BitConverter.ToInt32(h, 4);
            if (len < 0 || len > 10000000) throw new IOException(L.T("khung tin hỏng", "bad frame"));
            if (len == 0) return new Dictionary<string, object>();
            string s = Encoding.UTF8.GetString(ReadN(len));
            return (U.Json.DeserializeObject(s) as Dictionary<string, object>) ?? new Dictionary<string, object>();
        }

        public void SetActivity(Dictionary<string, object> activity)
        {
            if (!Ok) throw new RpcException(L.T("chưa nối Discord", "not connected to Discord"));
            Dictionary<string, object> args = new Dictionary<string, object>();
            args["pid"] = pid;
            args["activity"] = activity;
            string nonce = Guid.NewGuid().ToString();
            Dictionary<string, object> frame = new Dictionary<string, object>();
            frame["cmd"] = "SET_ACTIVITY";
            frame["args"] = args;
            frame["nonce"] = nonce;
            Dictionary<string, object> d;
            try
            {
                Send(1, frame);
                while (true)
                {
                    int op;
                    d = Recv(out op);
                    if (op == 3) { Send(4, d); continue; }                 // ping -> pong
                    if (op == 2) throw new IOException(L.T("Discord đóng kết nối: ", "Discord closed the connection: ") + U.Str(d, "message"));
                    if (U.Str(d, "nonce") == nonce) break;
                }
            }
            catch (IOException e) { Close(); throw new RpcException(e.Message); }
            catch (InvalidOperationException e) { Close(); throw new RpcException(e.Message); }
            if (U.Str(d, "evt") == "ERROR")
                throw new ActivityRejected(U.Str(U.Get(d, "data") as Dictionary<string, object>, "message") ?? "error");
        }
    }

    // ================================================================ lõi: nghe ntfy + đặt trạng thái Discord
    class Engine
    {
        public volatile Config Cfg;
        public event Action<string, string, string, string> StatusChanged;   // điện thoại, máy tính, Discord, đang hiện
        public event Action<string> GameStatusChanged;                       // dòng "Game"

        public volatile Track Shown;                                         // thứ đang nằm trên hồ sơ Discord (cửa sổ vẽ theo); null = không có gì
        public volatile GameTrack ShownGame;

        readonly object trackLock = new object();
        readonly object rpcLock = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        Track track;          // từ điện thoại
        Track pcTrack;        // từ trình duyệt trên PC
        string pcSocialApp;   // phiên lướt TikTok / Instagram trên PC: đếm giờ cả phiên, không theo từng video
        long pcSocialStart, pcSocialSeen;
        long pcSeenStart;     // mốc bắt đầu tính được ở lần đọc trước: nhảy hẳn = tua, lệch dần = xem nhanh / chậm
        GameTrack game;       // game đang chơi trên điện thoại
        Track social;         // đang lướt TikTok / Instagram trên điện thoại
        bool replaying;       // đang đọc lại tin cũ lúc khởi động (bỏ qua tìm ảnh bìa)
        DiscordIpc rpc;
        // game hiện bằng một kết nối Discord RIÊNG (ứng dụng khác) -> hiện song song với bài nhạc
        DiscordIpc grpc;
        string gShownSig;
        DateTime gLastSet = DateTime.MinValue;
        bool gRich = true;
        Func<string> stGame = () => "—";
        string lastGameEmit;
        string shownSig;
        DateTime lastSet = DateTime.MinValue;
        string fallback;
        long demoUntil;
        volatile bool stopping;
        int gen;
        HttpWebRequest currentReq;
        // mỗi dòng trạng thái lưu dạng hàm -> đổi ngôn ngữ là vẽ lại đúng ngôn ngữ mới
        Func<string> stPhone = () => L.T("Đang kết nối…", "Connecting…"), stPc = () => "—", stDiscord = () => "—",
                     stNow = () => L.Nothing();
        volatile bool forceReapply;

        public Engine(Config cfg) { Cfg = cfg; }

        public void Start()
        {
            // các luồng nền chạy ưu tiên thấp, không giành CPU với game / trình duyệt
            Thread t1 = new Thread(ListenLoop); t1.IsBackground = true; t1.Name = "ntfy"; t1.Priority = ThreadPriority.BelowNormal; t1.Start();
            Thread t2 = new Thread(WorkLoop); t2.IsBackground = true; t2.Name = "discord"; t2.Priority = ThreadPriority.BelowNormal; t2.Start();
            Thread t3 = new Thread(PcLoop); t3.IsBackground = true; t3.Name = "pc"; t3.Priority = ThreadPriority.Lowest; t3.Start();
        }

        public void Reconfigure(Config c)
        {
            Cfg = c;
            Interlocked.Increment(ref gen);
            HttpWebRequest r = currentReq;
            if (r != null) { try { r.Abort(); } catch (Exception) { } }
            wake.Set();
        }

        public void Poke() { wake.Set(); }

        public void Demo()
        {
            demoUntil = U.NowMs() + 20000;
            wake.Set();
        }

        public void Stop()
        {
            stopping = true;
            HttpWebRequest r = currentReq;
            if (r != null) { try { r.Abort(); } catch (Exception) { } }
            // luồng Discord có thể đang kẹt chờ Discord trả lời -> không chờ quá 1,5 giây, tránh treo khi Thoát
            if (Monitor.TryEnter(rpcLock, 1500))
            {
                try
                {
                    // không xóa trạng thái bằng lệnh (Discord treo thì sẽ kẹt): đóng ống là Discord tự xóa
                    if (rpc != null) { rpc.Close(); rpc = null; }
                    if (grpc != null) { grpc.Close(); grpc = null; }
                }
                finally { Monitor.Exit(rpcLock); }
            }
            Helper.Kill();
        }

        void Status(Func<string> phone, Func<string> discord, Func<string> now) { Status4(phone, null, discord, now); }

        void Status4(Func<string> phone, Func<string> pc, Func<string> discord, Func<string> now)
        {
            if (phone != null) stPhone = phone;
            if (pc != null) stPc = pc;
            if (discord != null) stDiscord = discord;
            if (now != null) stNow = now;
            Emit();
        }

        /// <summary>Gửi lại 4 dòng trạng thái cho cửa sổ (theo ngôn ngữ hiện tại).</summary>
        string lastEmit;

        public void Emit() { Emit(false); }

        void Emit(bool force)
        {
            Action<string, string, string, string> h = StatusChanged;
            if (h == null) return;
            string a = stPhone(), b = stPc(), c = stDiscord(), d = stNow();
            string sig = a + "\u0001" + b + "\u0001" + c + "\u0001" + d;
            if (!force && sig == lastEmit) return;      // không đổi -> khỏi vẽ lại
            lastEmit = sig;
            h(a, b, c, d);
        }

        /// <summary>Đổi ngôn ngữ: vẽ lại trạng thái + đặt lại dòng Discord (chữ "Tạm dừng").</summary>
        public void Relabel()
        {
            forceReapply = true;
            Emit(true);
            EmitGame(true);
            wake.Set();
        }

        /// <summary>Đang phát trên PC &gt; đang phát trên điện thoại &gt; tạm dừng trên PC &gt; tạm dừng trên điện thoại.</summary>
        Track Pick() { return Pick(true); }

        GameTrack PickGame()
        {
            Config c = Cfg;
            lock (trackLock)
            {
                if (game == null || game.Expired(U.NowMs()) || !c.ShareGame || c.Hidden) return null;
                return game;
            }
        }

        /// <param name="onlyShared">true = bỏ qua loại đang tắt chia sẻ (YouTube / YouTube Music).</param>
        Track Pick(bool onlyShared)
        {
            Config c = Cfg;
            long now = U.NowMs();
            lock (trackLock)
            {
                Track pc = pcTrack != null && !pcTrack.Expired(c.ShowPaused, now) && (!onlyShared || c.Shares(pcTrack)) ? pcTrack : null;
                Track ph = track != null && !track.Expired(c.ShowPaused, now) && (!onlyShared || c.Shares(track)) ? track : null;
                Track so = social != null && !social.Expired(c.ShowPaused, now) && (!onlyShared || c.Shares(social)) ? social : null;
                if (pc != null && pc.Playing) return pc;
                if (ph != null && ph.Playing) return ph;
                if (so != null) return so;
                return pc ?? ph;
            }
        }

        // ------------------------------------------------ trình duyệt trên PC
        readonly Dictionary<string, KeyValuePair<string, DateTime>> artUrls = new Dictionary<string, KeyValuePair<string, DateTime>>();   // bài -> (link ảnh, lúc tải)

        void PcLoop()
        {
            bool failedOnce = false;
            int idle = 0;                       // số lần liền không thấy YouTube -> đọc thưa dần (2 s ... 8 s)
            while (!stopping)
            {
                Thread.Sleep(idle < 5 ? 2000 : idle < 15 ? 4000 : 8000);
                Config c = Cfg;
                if (!c.UsePc || !PcMedia.Supported)
                {
                    idle = 0;
                    bool had;
                    lock (trackLock) { had = pcTrack != null; pcTrack = null; }
                    if (had) wake.Set();
                    bool sup = PcMedia.Supported;
                    Status4(null, () => sup ? L.T("Đang tắt", "Off") : L.T("Cần Windows 10 bản 1809 trở lên", "Needs Windows 10 1809 or newer"), null, null);
                    Thread.Sleep(3000);
                    continue;
                }
                try
                {
                    Track old;
                    lock (trackLock) old = pcTrack;
                    string note;
                    PcMedia.Info i = PcMedia.Read(false, out note);
                    failedOnce = false;
                    if (i == null || !i.Playing) idle++; else idle = 0;
                    if (i == null)
                    {
                        if (old != null)
                        {
                            lock (trackLock) pcTrack = null;
                            Log.W("Máy tính: (dừng)");
                            wake.Set();
                        }
                        string n2 = note;
                        Status4(null, () => n2 ?? L.T("Không phát gì", "Nothing playing"), null, null);
                        continue;
                    }
                    long now = U.NowMs();
                    long start = now - i.PositionMs;
                    bool shortVid = i.App == "tiktok" || i.App == "instagram";
                    if (shortVid)
                    {
                        // tên phát là tên trang -> ghi "Lướt TikTok" / "Lướt Instagram"; đếm thời gian cả phiên lướt, không theo từng video
                        // "Chú thích video | TikTok" / "Reels • Instagram" -> bỏ đuôi tên trang
                        string cap = Regex.Replace(i.Title, @"\s*[|•\-–]\s*(TikTok|Instagram)( Reels?)?\s*$", "", RegexOptions.IgnoreCase).Trim();
                        string nt = cap.ToLowerInvariant();
                        if (nt.Length == 0 || nt == "tiktok" || nt.StartsWith("tiktok - ") || nt.StartsWith("tiktok – ") || nt.StartsWith("instagram") || nt == "reels" || nt == "for you" || nt == "dành cho bạn")
                            i.Title = L.T("Lướt ", "Scrolling ") + Track.AppName(i.App);
                        else i.Title = U.Clean(cap, 128);
                        i.DurationMs = 0;
                        // nghỉ dưới 60 giây giữa hai video (chuyển video, tạm dừng) vẫn tính là cùng một phiên
                        if (i.Playing)
                        {
                            if (pcSocialApp == i.App && now - pcSocialSeen < 60000) start = pcSocialStart;
                            else { pcSocialApp = i.App; pcSocialStart = start; }
                            pcSocialSeen = now;
                        }
                    }
                    bool jumped = Math.Abs(pcSeenStart - start) >= 5000;
                    pcSeenStart = start;
                    bool same = old != null && old.Title == i.Title && old.Artist == i.Artist && old.App == i.App
                                && old.Playing == i.Playing && old.DurationMs == i.DurationMs
                                && (!i.Playing || (shortVid ? old.StartMs == start          // TikTok lặp video -> không đếm lại
                                    : Math.Abs(old.StartMs - start) < 5000 || !jumped && now - old.SetMs < 30000));       // lệch dần -> chỉnh lại tối đa 30 giây một lần
                    if (same)
                    {
                        if (old.Playing)
                        {
                            bool stale = now - old.ReceivedMs > Track.PcSilentMs;   // vừa bị ẩn vì lâu không đọc được -> hiện lại
                            old.ReceivedMs = now;      // vẫn đang phát bài cũ
                            if (stale) wake.Set();
                        }
                        continue;
                    }
                    Track t = new Track();
                    t.Source = "pc";
                    t.Title = i.Title;
                    t.Artist = i.Artist;
                    t.Album = i.Album;
                    t.App = i.App;
                    t.Playing = i.Playing;
                    t.DurationMs = i.DurationMs;
                    t.StartMs = start;
                    t.ReceivedMs = now;
                    t.SetMs = now;
                    bool newSong = old == null || old.Title != i.Title || old.Artist != i.Artist;
                    t.Cover = newSong ? "" : old.Cover;
                    lock (trackLock) pcTrack = t;
                    Log.W("Máy tính: " + t.Label() + (t.Playing ? "" : " [tạm dừng]"));
                    Status4(null, () => (t.Playing ? L.T("Đang phát: ", "Playing: ") : L.T("Tạm dừng: ", "Paused: ")) + t.Label(), null, null);
                    wake.Set();
                    if (newSong && !t.IsSocial)
                    {
                        string url = CoverForPc(c, t);
                        lock (trackLock) { if (pcTrack == t) t.ReceivedMs = U.NowMs(); }     // tìm ảnh lâu -> đừng để bài bị coi là đã tắt
                        if (url.Length > 0)
                        {
                            lock (trackLock) { if (pcTrack == t) t.Cover = url; }
                            wake.Set();
                        }
                    }
                }
                catch (Exception e)
                {
                    // đọc lỗi -> không giữ bài cũ (tránh tắt tab rồi mà Discord vẫn hiện)
                    bool had2;
                    lock (trackLock) { had2 = pcTrack != null; pcTrack = null; }
                    if (had2) wake.Set();
                    if (!failedOnce) Log.W("Đọc trình duyệt lỗi: " + e.GetBaseException().GetType().Name + ": " + e.GetBaseException().Message);
                    failedOnce = true;
                    Status4(null, () => L.T("Lỗi đọc trình duyệt — xem DiscordMobileStatus.log", "Cannot read the browser — see DiscordMobileStatus.log"), null, null);
                    Thread.Sleep(10000);
                }
            }
        }

        /// <summary>Ảnh bìa cho bài trên PC: ảnh của trình duyệt (tải lên ntfy để có link công khai), không có thì tìm iTunes.</summary>
        string CoverForPc(Config c, Track t)
        {
            string key = t.App + "\n" + t.Title + "\n" + t.Artist;
            lock (artUrls)
            {
                KeyValuePair<string, DateTime> u;
                if (artUrls.TryGetValue(key, out u) && (DateTime.UtcNow - u.Value).TotalMinutes < 150) return u.Key;
            }
            string url = "";
            try
            {
                Thread.Sleep(800);       // trình duyệt hay gửi ảnh chậm hơn tên bài một chút
                string note;
                PcMedia.Info i = PcMedia.Read(true, out note);
                if (i != null && i.Thumb != null && i.Title == t.Title && c.ArtTopic.Length > 0)
                    url = UploadArt(c, i.Thumb, i.ThumbType);
            }
            catch (Exception e) { Log.W("Tải ảnh bìa lỗi: " + e.GetBaseException().Message); }
            if (url.Length == 0 && (t.App == "ytmusic" || t.App == "soundcloud")) { t.FindCover(); url = t.Cover; }
            lock (artUrls)
            {
                if (artUrls.Count > 300) artUrls.Clear();
                artUrls[key] = new KeyValuePair<string, DateTime>(url, DateTime.UtcNow);
            }
            return url;
        }

        static string UploadArt(Config c, byte[] img, string type)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(c.BaseUrl() + "/" + Uri.EscapeDataString(c.ArtTopic));
            req.Method = "PUT";
            req.UserAgent = "DiscordMobileStatus/1.1";
            req.Timeout = 20000;
            req.ContentType = type;
            req.Headers["Filename"] = type.Contains("png") ? "cover.png" : "cover.jpg";
            req.Headers["Priority"] = "1";
            req.ContentLength = img.Length;
            using (Stream s = req.GetRequestStream()) s.Write(img, 0, img.Length);
            using (WebResponse resp = req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                Dictionary<string, object> d = U.Json.DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                string u = U.Str(U.Get(d, "attachment") as Dictionary<string, object>, "url");
                return u != null && u.StartsWith("https://") ? u : "";
            }
        }

        // ------------------------------------------------ ntfy
        void ListenLoop()
        {
            int backoff = 2;
            int myGen = -1;
            string lastId = null;
            while (!stopping)
            {
                Config c = Cfg;
                if (myGen != gen) { myGen = gen; lastId = null; lock (trackLock) { track = null; game = null; social = null; } wake.Set(); }
                if (!c.PhoneReady())
                {
                    bool had;
                    lock (trackLock) { had = track != null || game != null || social != null; track = null; game = null; social = null; }
                    if (had) wake.Set();
                    bool phoneOff = !c.UsePhone;
                    Status(() => phoneOff ? L.T("Đang tắt", "Off") : L.T("Chưa nhập mã điện thoại", "No phone code yet"), null, null);
                    Thread.Sleep(1000);
                    continue;
                }
                string url = c.BaseUrl() + "/" + Uri.EscapeDataString(c.Channel) + "/json";
                try
                {
                    if (lastId == null)
                    {
                        // bật app lúc điện thoại đang phát / đang chơi -> đọc lại tin 30 phút gần nhất (tin sau đè tin trước)
                        string body = U.HttpGet(url + "?poll=1&since=30m", 20000);
                        string[] lines = body.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        lastId = "";
                        replaying = true;
                        try
                        {
                            foreach (string ln in lines)
                            {
                                string id0 = Handle(ln, myGen);
                                if (id0 != null) lastId = id0;
                            }
                        }
                        finally { replaying = false; }
                        Track last;
                        lock (trackLock) last = track;
                        if (last != null && last.Cover.Length == 0) { last.FindCover(); wake.Set(); }
                    }
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url + (lastId.Length > 0 ? "?since=" + lastId : ""));
                    req.UserAgent = "DiscordMobileStatus/1.1";
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 100000;   // ntfy gửi keepalive mỗi ~45 giây
                    currentReq = req;
                    if (myGen != gen) continue;
                    using (WebResponse resp = req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        Status(() => L.T("Đã kết nối, chờ điện thoại phát nhạc", "Connected, waiting for the phone"), null, null);
                        Log.W("Đang nghe kênh " + c.Channel);
                        backoff = 2;
                        string line;
                        while (!stopping && myGen == gen && (line = sr.ReadLine()) != null)
                        {
                            if (line.Trim().Length == 0) continue;
                            string id = Handle(line, myGen);
                            if (id != null) lastId = id;
                        }
                    }
                }
                catch (Exception e)
                {
                    if (stopping) return;
                    if (myGen != gen) continue;
                    int bo = backoff;
                    Status(() => L.T("Mất kết nối, thử lại sau " + bo + " giây", "Disconnected, retrying in " + bo + " s"), null, null);
                    Log.W("ntfy: " + e.Message);
                    Thread.Sleep(backoff * 1000);
                    backoff = Math.Min(backoff * 2, 60);
                }
                finally { currentReq = null; }
            }
        }

        /// <summary>Xử lý một dòng JSON của ntfy. Trả id tin (nếu là tin), để nối lại không mất tin.</summary>
        string Handle(string line, int myGen)
        {
            Dictionary<string, object> ev;
            try { ev = U.Json.DeserializeObject(line) as Dictionary<string, object>; }
            catch (Exception) { return null; }
            if (ev == null || U.Str(ev, "event") != "message") return null;
            string id = U.Str(ev, "id");
            string att = U.Str(U.Get(ev, "attachment") as Dictionary<string, object>, "url");
            long evTime = U.ToLong(U.Get(ev, "time"), 0, long.MaxValue / 1000);
            bool stop;
            // ---- tin game (v2)
            Dictionary<string, object> body2 = null;
            try { body2 = U.Json.DeserializeObject(U.Str(ev, "message") ?? "") as Dictionary<string, object>; } catch (Exception) { }
            if (body2 != null && U.ToLong(U.Get(body2, "v"), 0, 99) == 2 && U.Str(body2, "k") == "social")
            {
                Track so = null;
                if (!U.Bool(body2, "stop"))
                {
                    string sapp = U.Str(body2, "app") == "instagram" ? "instagram" : "tiktok";
                    long now0 = U.NowMs();
                    long st0 = U.ToLong(U.Get(body2, "st"), 0, 100000000000000L);
                    long ts0 = U.ToLong(U.Get(body2, "ts"), 0, 100000000000000L);
                    long skew0 = (evTime > 0 && ts0 > 0 && Math.Abs(evTime * 1000 - ts0) > 10000) ? evTime * 1000 - ts0 : 0;
                    st0 += skew0;
                    if (st0 <= 0 || st0 > now0 + 60000 || now0 - st0 > 24L * 3600 * 1000) st0 = now0;
                    so = Track.Social(sapp, st0, evTime > 0 ? Math.Min(now0, evTime * 1000) : now0);
                }
                if (myGen != gen) return id;
                lock (trackLock) social = so;
                Log.W("Điện thoại (mxh): " + (so == null ? "(thoát)" : so.App + (Cfg.Shares(so) ? "" : " — đang TẮT chia sẻ " + Track.AppName(so.App) + " trên máy tính")));
                wake.Set();
                return id;
            }
            if (body2 != null && U.ToLong(U.Get(body2, "v"), 0, 99) == 2 && U.Str(body2, "k") == "game")
            {
                GameTrack g;
                try { g = GameTrack.Parse(body2, att, evTime, out stop); }
                catch (FormatException) { return id; }
                if (myGen != gen) return id;
                lock (trackLock)
                {
                    // nhắc lại cùng game: giữ icon cũ nếu tin nhắc không kèm
                    if (g != null && game != null && g.Pkg == game.Pkg && g.Icon.Length == 0) g.Icon = game.Icon;
                    game = g;
                }
                Log.W("Điện thoại (game): " + (g == null ? "(thoát)" : g.Name));
                wake.Set();
                return id;
            }
            Track t;
            try { t = Track.Parse(U.Str(ev, "message") ?? "", U.ToLong(U.Get(ev, "time"), 0, long.MaxValue / 1000), att, out stop); }
            catch (FormatException) { return id; }   // tin lạ trên kênh -> bỏ qua
            if (t != null && !replaying) t.FindCover();
            if (myGen != gen) return id;
            lock (trackLock) track = t;
            Log.W("Điện thoại: " + (t == null ? "(dừng)" : t.Label() + (t.Playing ? "" : " [tạm dừng]")));
            string at = DateTime.Now.ToString("HH:mm:ss");
            bool none = t == null;
            Status(() => none ? L.T("Đã kết nối · điện thoại không phát", "Connected · phone not playing")
                              : L.T("Đã kết nối · nhận lúc ", "Connected · received at ") + at, null, null);
            wake.Set();
            return id;
        }

        // ------------------------------------------------ Discord
        void WorkLoop()
        {
            while (!stopping)
            {
                wake.WaitOne(15000);
                if (stopping) return;
                lock (rpcLock)
                {
                    try { ApplyGame(); }
                    catch (RpcException e)
                    {
                        if (grpc != null) grpc.Close();
                        gShownSig = null;
                        ShownGame = null;
                        string gm = e.Message;
                        GameStatus(() => gm + L.T(" — thử lại sau 15 giây", " — retrying in 15 s"));
                    }
                    catch (Exception e)
                    {
                        Log.W("Lỗi (game): " + e);
                        if (grpc != null) grpc.Close();
                        gShownSig = null;
                        ShownGame = null;
                    }
                    try { Apply(); }
                    catch (RpcException e)
                    {
                        if (rpc != null) rpc.Close();
                        shownSig = null;
                        Shown = null;
                        bool want;
                        want = Pick() != null;
                        string msg = e.Message;
                        bool w = want || U.NowMs() < demoUntil;
                        Status(null, () => w ? msg + L.T(" — thử lại sau 15 giây", " — retrying in 15 s") : L.T("Chưa cần (không phát gì)", "Idle (nothing playing)"), null);
                    }
                    catch (Exception e)
                    {
                        Log.W("Lỗi: " + e);
                        if (rpc != null) rpc.Close();
                        shownSig = null;
                        Shown = null;
                    }
                }
            }
        }

        void Apply()
        {
            Config c = Cfg;
            if (forceReapply) { forceReapply = false; shownSig = null; }
            Track tr = Pick();
            Track raw = tr == null ? Pick(false) : null;      // có bài nhưng loại đó đang tắt chia sẻ?
            string offApp = raw == null ? null : Track.AppName(raw.App);
            long now = U.NowMs();
            if (now < demoUntil) tr = Track.Demo();
            else if (c.Hidden) tr = null;
            bool show = tr != null && (now < demoUntil || !tr.Expired(c.ShowPaused, now));
            string cid = show ? c.ClientIdFor(tr) : (rpc != null ? rpc.ClientId : null);
            string sig = show ? tr.Signature() : null;

            if (sig == shownSig && rpc != null && rpc.Ok)
            {
                // đặt lại mỗi 60 giây để phát hiện Discord vừa khởi động lại
                if (!show || (DateTime.UtcNow - lastSet).TotalSeconds < 60) return;
            }

            if (rpc == null || !rpc.Ok || rpc.ClientId != cid)
            {
                if (rpc != null)
                {
                    try { if (rpc.Ok) rpc.SetActivity(null); } catch (Exception) { }
                    rpc.Close();
                    rpc = null;
                }
                if (!show)
                {
                    shownSig = null;
                    Shown = null;
                    bool hid = c.Hidden;
                    Status(null, () => L.T("Chờ", "Waiting"), () => IdleText(hid, offApp));
                    return;
                }
                if (string.IsNullOrEmpty(cid)) throw new RpcException(L.T("Chưa nhập Client ID", "No Client ID entered"));
                rpc = new DiscordIpc(cid);
                rpc.Connect();
                Log.W("Đã nối Discord của " + rpc.User);
            }

            if (show)
            {
                SetWithFallback(tr);
                if (sig != shownSig) Log.W("Trạng thái Discord: " + tr.Label());
                lastSet = DateTime.UtcNow;
                string user = rpc.User;
                Track shown = tr;
                Shown = tr;
                Status(null, () => L.T("Đã nối (", "Connected (") + user + ")",
                       () => (shown.App == "ytmusic" || shown.App == "soundcloud" ? L.T("Đang nghe: ", "Listening: ") : L.T("Đang xem: ", "Watching: ")) + shown.Label());
            }
            else
            {
                rpc.SetActivity(null);
                Shown = null;
                Log.W("Trạng thái Discord: đã ẩn");
                string user2 = rpc.User;
                bool hid2 = c.Hidden;
                Status(null, () => L.T("Đã nối (", "Connected (") + user2 + ")", () => IdleText(hid2, offApp));
            }
            shownSig = sig;
        }

        void GameStatus(Func<string> f)
        {
            stGame = f;
            EmitGame(false);
        }

        void EmitGame(bool force)
        {
            Action<string> h = GameStatusChanged;
            if (h == null) return;
            string v = stGame();
            if (!force && v == lastGameEmit) return;
            lastGameEmit = v;
            h(v);
        }

        /// <summary>Game trên điện thoại -> dòng "Đang chơi" (kết nối Discord riêng, chạy song song với bài nhạc).</summary>
        void ApplyGame()
        {
            Config c = Cfg;
            if (forceReapply) gShownSig = null;
            GameTrack g = PickGame();
            bool own = false;
            string cid = g == null ? null : c.GameClientIdFor(g, out own);
            bool show = g != null && !string.IsNullOrEmpty(cid);
            // chưa có ID game riêng / chung mà trùng ID nhạc thì một kết nối không hiện được 2 thứ -> báo
            string sig = show ? cid + "|" + g.Signature() : null;

            if (sig == gShownSig && grpc != null && grpc.Ok)
            {
                if (!show || (DateTime.UtcNow - gLastSet).TotalSeconds < 60) return;
            }
            if (grpc == null || !grpc.Ok || grpc.ClientId != cid)
            {
                if (grpc != null)
                {
                    try { if (grpc.Ok) grpc.SetActivity(null); } catch (Exception) { }
                    grpc.Close();
                    grpc = null;
                }
                if (!show)
                {
                    gShownSig = null;
                    ShownGame = null;
                    bool noId = g != null;
                    bool off = !c.ShareGame;
                    bool hidAll = c.Hidden;
                    GameStatus(() => hidAll ? L.HiddenText()
                                   : noId ? L.T("Đang chơi game nhưng chưa nhập Client ID \"Game di động\"", "Playing a game but no \"Mobile game\" Client ID")
                                   : off ? L.T("Đang tắt chia sẻ game", "Game sharing is off") : L.T("Không chơi", "Not playing"));
                    return;
                }
                grpc = new DiscordIpc(cid, Helper.Pid());
                grpc.Connect();
                Log.W("Đã nối Discord (game) ứng dụng " + cid);
            }
            if (show)
            {
                try { grpc.SetActivity(g.Activity(own, gRich)); }
                catch (ActivityRejected)
                {
                    if (!gRich) throw;
                    gRich = false;
                    grpc.SetActivity(g.Activity(own, false));
                }
                if (sig != gShownSig) Log.W("Trạng thái Discord (game): " + g.Name);
                gLastSet = DateTime.UtcNow;
                GameTrack sh = g;
                ShownGame = g;
                GameStatus(() => L.T("Đang chơi: ", "Playing: ") + sh.Name);
            }
            else
            {
                grpc.SetActivity(null);
                ShownGame = null;
                Log.W("Trạng thái Discord (game): đã ẩn");
                bool hidAll2 = c.Hidden;
                GameStatus(() => hidAll2 ? L.HiddenText() : L.T("Không chơi", "Not playing"));
            }
            gShownSig = sig;
        }

        static string IdleText(bool hidden, string offApp)
        {
            if (hidden) return L.HiddenText();
            if (offApp != null) return L.T("Đang tắt chia sẻ " + offApp, offApp + " sharing is off");
            return L.Nothing();
        }

        /// <summary>Discord bản cũ từ chối trường mới -> lùi dần: bỏ trường mới, rồi đổi sang "Đang chơi".</summary>
        void SetWithFallback(Track tr)
        {
            string[] all = { "full", "plain", "playing" };
            int from = fallback == null ? 0 : Array.IndexOf(all, fallback);
            if (from < 0) from = 0;
            string last = null;
            for (int i = from; i < all.Length; i++)
            {
                try
                {
                    rpc.SetActivity(tr.Activity(all[i]));
                    if (all[i] != (fallback ?? "full")) Log.W("Discord chỉ nhận dạng '" + all[i] + "' (" + last + ")");
                    fallback = all[i];
                    return;
                }
                catch (ActivityRejected e) { last = e.Message; }
            }
            throw new RpcException(L.T("Discord từ chối trạng thái: ", "Discord rejected the status: ") + last);
        }
    }

    // ================================================================ giao diện kiểu Windows 11 (tự vẽ, không thư viện)
    // Bảng màu tối của WinUI, icon Segoe Fluent có sẵn trong Windows, màu nhấn lấy từ cài đặt Windows.
    static class Ui
    {
        static Ui() { }          // khởi tạo đúng lúc dùng tới lần đầu (sau SetProcessDPIAware)

        /// <summary>Tỉ lệ màn hình (100 % = 1, 150 % = 1.5). Mọi kích thước giao diện nhân qua D().</summary>
        public static readonly float S = ReadScale();
        static float ReadScale()
        {
            try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f); }
            catch (Exception) { return 1f; }
        }
        public static int D(float v) { return (int)Math.Round(v * S); }

        public static readonly Color Base = Color.FromArgb(32, 32, 32);        // nền cửa sổ, thanh bên
        public static readonly Color Layer = Color.FromArgb(41, 41, 41);       // vùng nội dung
        public static readonly Color Card = Color.FromArgb(52, 52, 52);
        public static readonly Color Ctl = Color.FromArgb(64, 64, 64);         // nút, ô chọn
        public static readonly Color CtlHover = Color.FromArgb(71, 71, 71);
        public static readonly Color CtlDown = Color.FromArgb(58, 58, 58);
        public static readonly Color Edge = Color.FromArgb(76, 76, 76);
        public static readonly Color Fly = Color.FromArgb(44, 44, 44);         // menu, thông báo
        public static readonly Color T1 = Color.White;
        public static readonly Color T2 = Color.FromArgb(207, 207, 207);
        public static readonly Color T3 = Color.FromArgb(158, 158, 158);
        public static readonly Color T4 = Color.FromArgb(118, 118, 118);
        public static readonly Color Green = Color.FromArgb(108, 203, 95);
        public static readonly Color Red = Color.FromArgb(255, 153, 164);
        public static readonly Color Accent = ReadAccent();

        static Color ReadAccent()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent"))
                {
                    byte[] b = k == null ? null : k.GetValue("AccentPalette") as byte[];
                    if (b != null && b.Length >= 8) return Color.FromArgb(b[4], b[5], b[6]);
                }
            }
            catch (Exception) { }
            return Color.FromArgb(96, 205, 255);
        }

        static Font Pick(float px, params string[] names)
        {
            foreach (string n in names)
            {
                Font f = null;
                try { f = new Font(n, D(px), FontStyle.Regular, GraphicsUnit.Pixel); } catch (Exception) { }
                if (f == null) continue;
                if (string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase)) return f;      // máy không có font này thì Windows trả font khác
                f.Dispose();
            }
            return new Font(FontFamily.GenericSansSerif, D(px), FontStyle.Regular, GraphicsUnit.Pixel);
        }

        public static readonly Font Title = Pick(24, "Segoe UI Variable Display Semib", "Segoe UI Semibold", "Segoe UI");
        public static readonly Font Strong = Pick(16, "Segoe UI Variable Text Semibold", "Segoe UI Semibold", "Segoe UI");
        public static readonly Font Body = Pick(14, "Segoe UI Variable Text", "Segoe UI");
        public static readonly Font Small = Pick(12, "Segoe UI Variable Small", "Segoe UI");
        public static readonly Font Icon16 = Pick(16, "Segoe Fluent Icons", "Segoe MDL2 Assets");
        public static readonly Font Icon20 = Pick(20, "Segoe Fluent Icons", "Segoe MDL2 Assets");
        public static readonly Font Icon32 = Pick(32, "Segoe Fluent Icons", "Segoe MDL2 Assets");
        public static readonly Font Icon12 = Pick(12, "Segoe Fluent Icons", "Segoe MDL2 Assets");

        /// <summary>Một dòng chữ; dài quá thì cắt bằng dấu ba chấm.</summary>
        public static void Draw(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags more)
        {
            TextRenderer.DrawText(g, s, f, r, c, more | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
                                                 | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        public static void Icon(Graphics g, string glyph, Font f, Rectangle r, Color c)
        {
            TextRenderer.DrawText(g, glyph, f, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
                                                     | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.NoClipping);
        }

        public static int WidthOf(string s, Font f)
        {
            return TextRenderer.MeasureText(s, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
        }

        static readonly Dictionary<string, Image> logos = new Dictionary<string, Image>();

        /// <summary>Biểu tượng dịch vụ nhúng trong exe (pc\logo, xem pc\nhung.rsp). Thiếu thì trả null.</summary>
        public static Image Logo(string app)
        {
            Image im;
            if (logos.TryGetValue(app, out im)) return im;
            try
            {
                using (Stream s = typeof(Ui).Assembly.GetManifestResourceStream("logo." + app))
                    if (s != null)
                        using (Bitmap b = new Bitmap(s)) im = new Bitmap(b);
            }
            catch (Exception) { im = null; }
            logos[app] = im;
            return im;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            using (GraphicsPath p = Round(r, rad))
            using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            using (GraphicsPath p = Round(r, rad))
            using (Pen pen = new Pen(c, w)) g.DrawPath(pen, p);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static float Ease(float t) { t = Math.Max(0, Math.Min(1, t)); return 1 - (1 - t) * (1 - t) * (1 - t); }   // easeOutCubic

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        static bool Dwm(IntPtr h, int attr, int val)
        {
            try { return DwmSetWindowAttribute(h, attr, ref val, 4) == 0; } catch (Exception) { return false; }      // Windows cũ không có thì thôi
        }

        /// <summary>Thanh tiêu đề tối, cùng màu với cửa sổ (Windows 11; Windows 10 chỉ có phần tối).</summary>
        public static void DarkWindow(IntPtr h)
        {
            if (!Dwm(h, 20, 1)) Dwm(h, 19, 1);        // 19: Windows 10 trước bản 20H1
            Dwm(h, 35, Base.R | Base.G << 8 | Base.B << 16);
        }

        /// <summary>Bo góc nhỏ cho menu (Windows 11).</summary>
        public static void RoundMenu(IntPtr h) { Dwm(h, 33, 3); }

        /// <summary>Đồng hồ hoạt hình dùng chung: chỉ chạy khi có thứ đang chuyển động, xong tự dừng (0 % CPU khi đứng yên).</summary>
        static readonly List<Func<bool>> anims = new List<Func<bool>>();
        static System.Windows.Forms.Timer timer;

        public static void Animate(Func<bool> stepReturnsTrueWhenDone)
        {
            anims.Add(stepReturnsTrueWhenDone);
            if (timer == null)
            {
                timer = new System.Windows.Forms.Timer();
                timer.Interval = 15;
                timer.Tick += delegate
                {
                    for (int i = anims.Count - 1; i >= 0; i--)
                    {
                        bool done;
                        try { done = anims[i](); } catch (Exception) { done = true; }
                        if (done) anims.RemoveAt(i);
                    }
                    if (anims.Count == 0) timer.Stop();
                };
            }
            if (!timer.Enabled) timer.Start();
        }
    }

    /// <summary>Control vẽ tay, nền đôi (không nháy).</summary>
    class Smooth : Control
    {
        public Smooth()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Layer;
            ForeColor = Ui.T1;
        }

        /// <summary>Chỉ để xem: không nhận phím Tab.</summary>
        protected void Passive()
        {
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }

        protected static void Hq(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }
    }

    /// <summary>Công tắc của Windows 11: 40 x 20, viền khi tắt, màu nhấn khi bật.</summary>
    class UiSwitch : Smooth
    {
        bool on;
        float pos;          // 0..1, vị trí núm (hoạt hình)
        bool hover;
        int gen;
        public event EventHandler Toggled;

        public UiSwitch()
        {
            Size = new Size(Ui.D(46), Ui.D(26));      // chừa 3 px mỗi bên cho khung khi dùng bàn phím
            BackColor = Ui.Card;
            AccessibleRole = AccessibleRole.CheckButton;
            SetStyle(ControlStyles.StandardDoubleClick, false);     // bấm nhanh 2 lần = bật/tắt 2 lần
        }

        public bool Checked
        {
            get { return on; }
            set { SetOn(value, false); }
        }

        public void Flip() { if (Enabled) SetOn(!on, true); }

        void SetOn(bool v, bool user)
        {
            if (on == v) return;
            on = v;
            int my = ++gen;
            if (!IsHandleCreated || !Visible) { pos = on ? 1 : 0; Invalidate(); }
            else
            {
                float from = pos;                    // chạy tiếp từ vị trí hiện tại (bấm lại giữa chừng vẫn mượt)
                float target = on ? 1 : 0;
                DateTime t0 = DateTime.UtcNow;
                Ui.Animate(delegate
                {
                    if (my != gen) return true;
                    float k = (float)(DateTime.UtcNow - t0).TotalMilliseconds / 140f;
                    pos = from + (target - from) * Ui.Ease(k);
                    Invalidate();
                    return k >= 1;
                });
            }
            if (user && Toggled != null) Toggled(this, EventArgs.Empty);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { if (Enabled) { Focus(); Flip(); } base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Flip(); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Hq(g);
            float m = Ui.D(3);
            RectangleF r = new RectangleF(m + 0.5f, m + 0.5f, Width - 2 * m - 1, Height - 2 * m - 1);
            Color fill = Ui.Mix(Ui.Mix(BackColor, Color.Black, 0.12f), Ui.Accent, pos);
            Color edge = Ui.Mix(Ui.T3, Ui.Accent, pos);
            Color knob = Ui.Mix(Ui.T2, Color.Black, pos);
            if (!Enabled)
            {
                fill = Ui.Mix(fill, BackColor, 0.6f);
                edge = Ui.Mix(edge, BackColor, 0.6f);
                knob = Ui.Mix(knob, BackColor, 0.5f);
            }
            Ui.Fill(g, r, r.Height / 2, fill);
            Ui.Stroke(g, r, r.Height / 2, edge, 1f);
            float d = Ui.D(hover && Enabled ? 14 : 12);
            float gap = (r.Height - d) / 2;
            float x = r.X + gap + (r.Width - 2 * gap - d) * pos;
            using (SolidBrush kb = new SolidBrush(knob)) g.FillEllipse(kb, x, r.Y + gap, d, d);
            if (Focused && ShowFocusCues) Ui.Stroke(g, new RectangleF(1, 1, Width - 2, Height - 2), Ui.D(5), Ui.T1, 2f);
        }
    }

    /// <summary>Nút: Primary (màu nhấn) hoặc thường (xám).</summary>
    class UiButton : Smooth
    {
        public bool Primary;
        protected bool hover, down;
        public UiButton()
        {
            Height = Ui.D(32);
            BackColor = Ui.Card;
            AccessibleRole = AccessibleRole.PushButton;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Focus(); Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected void PaintBox(Graphics g)
        {
            Hq(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            Color bg = Primary ? (down ? Ui.Mix(Ui.Accent, Color.Black, 0.2f) : hover ? Ui.Mix(Ui.Accent, Color.Black, 0.1f) : Ui.Accent)
                               : (down ? Ui.CtlDown : hover ? Ui.CtlHover : Ui.Ctl);
            Ui.Fill(g, r, Ui.D(4), bg);
            if (!Primary) Ui.Stroke(g, r, Ui.D(4), Ui.Edge, 1f);
            if (Focused && ShowFocusCues) Ui.Stroke(g, new RectangleF(1, 1, Width - 2, Height - 2), Ui.D(4), Primary ? Color.Black : Ui.T1, 2f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintBox(e.Graphics);
            Ui.Draw(e.Graphics, Text, Ui.Body, ClientRectangle, Primary ? Color.Black : Ui.T1, TextFormatFlags.HorizontalCenter);
        }
    }

    /// <summary>Ô chọn: bấm thì mở menu.</summary>
    class UiCombo : UiButton
    {
        ContextMenuStrip menu;
        int index;
        public event EventHandler Changed;

        public UiCombo(string[] items)
        {
            AccessibleRole = AccessibleRole.ComboBox;
            menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenu();
            menu.Font = Ui.Body;
            menu.Opened += delegate { Ui.RoundMenu(menu.Handle); };
            for (int i = 0; i < items.Length; i++)
            {
                int k = i;
                ToolStripMenuItem it = new ToolStripMenuItem(items[i]);
                it.Padding = new Padding(0, Ui.D(4), 0, Ui.D(4));
                it.Click += delegate
                {
                    if (k == index) return;
                    Index = k;
                    if (Changed != null) Changed(this, EventArgs.Empty);
                };
                menu.Items.Add(it);
            }
            Index = 0;
        }

        public int Index
        {
            get { return index; }
            set
            {
                index = value;
                for (int i = 0; i < menu.Items.Count; i++) ((ToolStripMenuItem)menu.Items[i]).Checked = i == index;
                Text = menu.Items[index].Text;
            }
        }

        protected override void OnClick(EventArgs e)
        {
            menu.MinimumSize = new Size(Width, 0);
            menu.Show(this, new Point(0, Height + Ui.D(2)));
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintBox(e.Graphics);
            Ui.Draw(e.Graphics, Text, Ui.Body, new Rectangle(Ui.D(12), 0, Width - Ui.D(44), Height), Ui.T1, TextFormatFlags.Left);
            Ui.Icon(e.Graphics, "\uE70D", Ui.Icon12, new Rectangle(Width - Ui.D(30), 0, Ui.D(20), Height), Ui.T2);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && menu != null) { menu.Dispose(); menu = null; }
            base.Dispose(disposing);
        }
    }

    /// <summary>Ô nhập mã kèm nút Lưu.</summary>
    class CodeBox : Smooth
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        public readonly TextBox Box = new TextBox();
        public readonly UiButton Save = new UiButton();

        public CodeBox()
        {
            Passive();
            BackColor = Ui.Card;
            Box.BorderStyle = BorderStyle.None;
            Box.BackColor = Ui.Base;
            Box.ForeColor = Ui.T1;
            Box.Font = Ui.Body;
            Box.HandleCreated += delegate { SendMessage(Box.Handle, 0x1501, (IntPtr)1, "nc-xxxx-xxxx-xxxx"); };     // chữ mờ khi ô trống
            Box.GotFocus += delegate { Invalidate(); };
            Box.LostFocus += delegate { Invalidate(); };
            Save.Size = new Size(Ui.D(72), Ui.D(32));
            Controls.Add(Box);
            Controls.Add(Save);
            Size = new Size(Ui.D(272), Ui.D(32));
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            Save.Location = new Point(Width - Save.Width, 0);
            Box.SetBounds(Ui.D(10), (Height - Box.Height) / 2, Math.Max(10, Width - Save.Width - Ui.D(28)), Box.Height);
            base.OnLayout(e);
        }

        protected override void OnMouseDown(MouseEventArgs e) { Box.Focus(); base.OnMouseDown(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Hq(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - Save.Width - Ui.D(8) - 1, Height - 1);
            Ui.Fill(g, r, Ui.D(4), Ui.Base);
            Ui.Stroke(g, r, Ui.D(4), Ui.Edge, 1f);
            float h = Box.Focused ? 2f : 1f;
            using (SolidBrush b = new SolidBrush(Box.Focused ? Ui.Accent : Ui.T3)) g.FillRectangle(b, r.X + Ui.D(3), r.Bottom - h, r.Width - Ui.D(6), h);
        }
    }

    /// <summary>Một hàng cài đặt: icon hoặc logo, tên, một dòng mô tả, và công tắc / nút ở bên phải.</summary>
    class Item : Smooth
    {
        public readonly Control Tail;
        readonly string icon;
        readonly Image logo;
        string title = "", desc = "";

        public Item(string icon, Image logo, Control right)
        {
            Passive();
            this.icon = icon;
            this.logo = logo;
            Tail = right;
            Height = Ui.D(58);
            right.BackColor = Ui.Card;
            right.EnabledChanged += delegate { Invalidate(); };
            Controls.Add(right);
        }

        public UiSwitch Sw { get { return Tail as UiSwitch; } }

        public void SetText(string t, string d)
        {
            title = t;
            desc = d;
            if (!(Tail is UiButton)) Tail.AccessibleName = t;
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (Tail != null) Tail.Location = new Point(Width - Tail.Width - Ui.D(Tail is UiSwitch ? 13 : 16), (Height - Tail.Height) / 2);
            base.OnLayout(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            // bấm chỗ nào trên hàng cũng bật / tắt được
            if (e.Button == MouseButtons.Left && Sw != null && Sw.Enabled && ClientRectangle.Contains(e.Location)) { Sw.Focus(); Sw.Flip(); }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Hq(g);
            Ui.Fill(g, new RectangleF(0, 0, Width, Height), Ui.D(4), Ui.Card);
            bool on = Tail.Enabled;
            int s = Ui.D(24);
            Rectangle ir = new Rectangle(Ui.D(16), (Height - s) / 2, s, s);
            if (logo != null)
            {
                g.DrawImage(logo, ir);
                if (!on) using (SolidBrush b = new SolidBrush(Color.FromArgb(150, Ui.Card))) g.FillRectangle(b, ir);
            }
            else if (icon != null) Ui.Icon(g, icon, Ui.Icon20, ir, on ? Ui.T1 : Ui.T4);
            int x = Ui.D(56), w = Tail.Left - x - Ui.D(12);
            if (desc.Length == 0) Ui.Draw(g, title, Ui.Body, new Rectangle(x, 0, w, Height), on ? Ui.T1 : Ui.T4, TextFormatFlags.Left);
            else
            {
                int top = (Height - Ui.D(36)) / 2;
                Ui.Draw(g, title, Ui.Body, new Rectangle(x, top, w, Ui.D(20)), on ? Ui.T1 : Ui.T4, TextFormatFlags.Left);
                Ui.Draw(g, desc, Ui.Small, new Rectangle(x, top + Ui.D(20), w, Ui.D(16)), on ? Ui.T2 : Ui.T4, TextFormatFlags.Left);
            }
        }
    }

    /// <summary>Công tắc chính ở góc trên bên phải trang, có ghi tên bên cạnh.</summary>
    class HeadSwitch : Smooth
    {
        public readonly UiSwitch Sw = new UiSwitch();
        string label = "";

        public HeadSwitch()
        {
            Passive();
            Sw.BackColor = Ui.Layer;
            Controls.Add(Sw);
            Size = new Size(Ui.D(240), Ui.D(40));
        }

        public void SetText(string s) { label = s; Sw.AccessibleName = s; Invalidate(); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            Sw.Location = new Point(Width - Sw.Width + Ui.D(3), (Height - Sw.Height) / 2);
            base.OnLayout(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location)) { Sw.Focus(); Sw.Flip(); }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Ui.Draw(e.Graphics, label, Ui.Body, new Rectangle(0, 0, Sw.Left - Ui.D(9), Height), Ui.T1, TextFormatFlags.Right);
        }
    }

    /// <summary>Thẻ lớn: đúng thứ đang hiện trên hồ sơ Discord.</summary>
    class NowCard : Smooth
    {
        Image logo;
        string kind = "", title = "", sub = "";
        long start, length;       // start = 0: không đếm giờ

        public NowCard() { Passive(); Height = Ui.D(116); }

        public void Show(Image logo, string kind, string title, string sub, long start, long length)
        {
            // không đổi gì và không đếm giờ -> khỏi vẽ lại
            if (start == 0 && this.start == 0 && logo == this.logo && kind == this.kind && title == this.title && sub == this.sub) return;
            this.logo = logo;
            this.kind = kind;
            this.title = title;
            this.sub = sub;
            this.start = start;
            this.length = length;
            Invalidate();
        }

        static string Clock(long ms)
        {
            TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, ms / 1000));
            return t.TotalHours >= 1 ? (int)t.TotalHours + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00") : t.Minutes + ":" + t.Seconds.ToString("00");
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Hq(g);
            Ui.Fill(g, new RectangleF(0, 0, Width, Height), Ui.D(8), Ui.Card);
            int s = Ui.D(56);
            Rectangle ir = new Rectangle(Ui.D(20), (Height - s) / 2, s, s);
            if (logo != null) g.DrawImage(logo, ir);
            else Ui.Icon(g, "\uE8D6", Ui.Icon32, ir, Ui.T3);

            int x = Ui.D(96), w = Width - x - Ui.D(20);
            int block = (kind.Length > 0 ? Ui.D(18) : 0) + Ui.D(24) + (sub.Length > 0 ? Ui.D(18) : 0) + (start > 0 ? Ui.D(22) : 0);
            int y = (Height - block) / 2;
            if (kind.Length > 0) { Ui.Draw(g, kind, Ui.Small, new Rectangle(x, y, w, Ui.D(16)), Ui.T2, TextFormatFlags.Left); y += Ui.D(18); }
            Ui.Draw(g, title, Ui.Strong, new Rectangle(x, y, w, Ui.D(22)), Ui.T1, TextFormatFlags.Left);
            y += Ui.D(24);
            if (sub.Length > 0) { Ui.Draw(g, sub, Ui.Small, new Rectangle(x, y, w, Ui.D(16)), Ui.T2, TextFormatFlags.Left); y += Ui.D(18); }
            if (start <= 0) return;

            y += Ui.D(6);
            long at = Math.Max(0, U.NowMs() - start);
            if (length > 0) at = Math.Min(at, length);
            string a = Clock(at);
            int aw = Ui.WidthOf(a, Ui.Small);
            Ui.Draw(g, a, Ui.Small, new Rectangle(x, y, aw + Ui.D(4), Ui.D(16)), Ui.T2, TextFormatFlags.Left);
            if (length <= 0) return;
            string z = Clock(length);
            int zw = Ui.WidthOf(z, Ui.Small);
            Ui.Draw(g, z, Ui.Small, new Rectangle(x + w - zw - Ui.D(4), y, zw + Ui.D(4), Ui.D(16)), Ui.T2, TextFormatFlags.Right);
            float bh = Ui.D(4);
            RectangleF bar = new RectangleF(x + aw + Ui.D(12), y + (Ui.D(16) - bh) / 2f, w - aw - zw - Ui.D(24), bh);
            if (bar.Width < 10) return;
            Ui.Fill(g, bar, bh / 2, Ui.Edge);
            float done = bar.Width * at / length;
            if (done >= bh) Ui.Fill(g, new RectangleF(bar.X, bar.Y, done, bh), bh / 2, Ui.Accent);
        }
    }

    /// <summary>Các dòng kết nối trong một thẻ: icon, tên, trạng thái, chấm màu.</summary>
    class LinkList : Smooth
    {
        readonly string[] icons;
        readonly string[] keys, vals;
        readonly Color[] dots;
        static int Row { get { return Ui.D(44); } }

        public LinkList(string[] icons)
        {
            Passive();
            this.icons = icons;
            keys = new string[icons.Length];
            vals = new string[icons.Length];
            dots = new Color[icons.Length];
            for (int i = 0; i < icons.Length; i++) { keys[i] = ""; vals[i] = "—"; dots[i] = Ui.T4; }
            Height = Row * icons.Length;
        }

        public void SetKey(int i, string k) { keys[i] = k; Invalidate(); }

        public void SetValue(int i, string v, Color c)
        {
            if (v == vals[i] && c == dots[i]) return;
            vals[i] = v ?? "";
            dots[i] = c;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Hq(g);
            Ui.Fill(g, new RectangleF(0, 0, Width, Height), Ui.D(8), Ui.Card);
            for (int i = 0; i < icons.Length; i++)
            {
                int y = i * Row;
                if (i > 0) using (SolidBrush b = new SolidBrush(Ui.Layer)) g.FillRectangle(b, 0, y, Width, 1);
                Ui.Icon(g, icons[i], Ui.Icon16, new Rectangle(Ui.D(16), y, Ui.D(24), Row), Ui.T1);
                Ui.Draw(g, keys[i], Ui.Body, new Rectangle(Ui.D(56), y, Ui.D(104), Row), Ui.T1, TextFormatFlags.Left);
                float d = Ui.D(8);
                using (SolidBrush b = new SolidBrush(dots[i])) g.FillEllipse(b, Ui.D(168), y + (Row - d) / 2, d, d);
                Ui.Draw(g, vals[i], Ui.Body, new Rectangle(Ui.D(186), y, Width - Ui.D(202), Row), Ui.T2, TextFormatFlags.Left);
            }
        }
    }

    /// <summary>Nút ở thanh bên: icon trên, chữ dưới.</summary>
    class NavButton : Smooth
    {
        readonly string icon;
        bool hover, sel;

        public NavButton(string icon)
        {
            this.icon = icon;
            BackColor = Ui.Base;
            Size = new Size(Ui.D(72), Ui.D(58));
            AccessibleRole = AccessibleRole.PageTab;
        }

        public bool Selected { get { return sel; } set { sel = value; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Hq(g);
            if (sel || hover) Ui.Fill(g, new RectangleF(0, 0, Width, Height), Ui.D(5), Color.FromArgb(45, 45, 45));
            if (sel) Ui.Fill(g, new RectangleF(0, (Height - Ui.D(24)) / 2f, Ui.D(3), Ui.D(24)), Ui.D(1.5f), Ui.Accent);
            Ui.Icon(g, icon, Ui.Icon20, new Rectangle(0, Ui.D(9), Width, Ui.D(22)), sel ? Ui.T1 : Ui.T2);
            Ui.Draw(g, Text, Ui.Small, new Rectangle(Ui.D(2), Ui.D(35), Width - Ui.D(4), Ui.D(16)), sel ? Ui.T1 : Ui.T2, TextFormatFlags.HorizontalCenter);
            if (Focused && ShowFocusCues) Ui.Stroke(g, new RectangleF(1, 1, Width - 2, Height - 2), Ui.D(5), Ui.T1, 2f);
        }
    }

    /// <summary>Câu báo ngắn ở đáy cửa sổ, tự ẩn.</summary>
    class Toast : Smooth
    {
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

        public Toast()
        {
            Passive();
            Visible = false;
            timer.Interval = 4000;
            timer.Tick += delegate { timer.Stop(); Visible = false; };
        }

        public void Say(string s)
        {
            Text = s;
            Place();
            Visible = true;
            BringToFront();
            Invalidate();
            timer.Stop();
            timer.Start();
        }

        public void Place()
        {
            if (Parent == null) return;
            int w = Math.Min(Parent.Width - Ui.D(40), Ui.WidthOf(Text, Ui.Body) + Ui.D(36));
            SetBounds((Parent.Width - w) / 2, Parent.Height - Ui.D(40) - Ui.D(24), w, Ui.D(40));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Hq(e.Graphics);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            Ui.Fill(e.Graphics, r, Ui.D(6), Ui.Fly);
            Ui.Stroke(e.Graphics, r, Ui.D(6), Ui.Edge, 1f);
            Ui.Draw(e.Graphics, Text, Ui.Body, new Rectangle(Ui.D(12), 0, Width - Ui.D(24), Height), Ui.T1, TextFormatFlags.HorizontalCenter);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Menu theo tông tối của Windows.</summary>
    class DarkMenu : ToolStripProfessionalRenderer
    {
        public DarkMenu() : base(new DarkColors()) { RoundedEdges = false; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Ui.T1 : Ui.T4; base.OnRenderItemText(e); }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Ui.Icon(e.Graphics, "\uE73E", Ui.Icon12, e.ImageRectangle, Ui.T1);
        }
        class DarkColors : ProfessionalColorTable
        {
            static readonly Color Hot = Color.FromArgb(56, 56, 56);
            public override Color ToolStripDropDownBackground { get { return Ui.Fly; } }
            public override Color ImageMarginGradientBegin { get { return Ui.Fly; } }
            public override Color ImageMarginGradientMiddle { get { return Ui.Fly; } }
            public override Color ImageMarginGradientEnd { get { return Ui.Fly; } }
            public override Color MenuBorder { get { return Ui.Fly; } }
            public override Color MenuItemBorder { get { return Hot; } }
            public override Color MenuItemSelected { get { return Hot; } }
            public override Color MenuItemSelectedGradientBegin { get { return Hot; } }
            public override Color MenuItemSelectedGradientEnd { get { return Hot; } }
            public override Color SeparatorDark { get { return Ui.Edge; } }
            public override Color SeparatorLight { get { return Ui.Fly; } }
            public override Color CheckBackground { get { return Ui.Fly; } }
            public override Color CheckSelectedBackground { get { return Hot; } }
            public override Color CheckPressedBackground { get { return Hot; } }
        }
    }

    /// <summary>Thanh cuộn mảnh của Windows 11: to ra khi rê chuột, kéo được, bấm vào rãnh để nhảy trang. Nội dung vừa khung thì ẩn hẳn.</summary>
    class ThinBar : Smooth
    {
        public Scroller Owner;
        bool hover, drag;
        int dragOff;

        public ThinBar() { Passive(); }

        Rectangle Thumb()
        {
            int view = Owner.Height, content = Owner.ContentHeight;
            if (content <= view || view <= 0) return Rectangle.Empty;
            int pad = Ui.D(4);
            int track = Height - 2 * pad;
            int th = Math.Max(Ui.D(32), track * view / content);
            int range = content - view;
            int ty = pad + (int)((long)(track - th) * Owner.Value / Math.Max(1, range));
            return new Rectangle(0, ty, Width, th);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Rectangle t = Thumb();
            if (e.Button == MouseButtons.Left && !t.IsEmpty)
            {
                if (e.Y >= t.Top && e.Y < t.Bottom) { drag = true; dragOff = e.Y - t.Top; Capture = true; }
                else Owner.ScrollBy((e.Y < t.Top ? -1 : 1) * Owner.Height * 9 / 10, true);     // bấm rãnh = nhảy gần 1 trang
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (drag)
            {
                Rectangle t = Thumb();
                int pad = Ui.D(4);
                int track = Height - 2 * pad - t.Height;
                if (track > 0) Owner.ScrollTo((int)((long)(e.Y - dragOff - pad) * (Owner.ContentHeight - Owner.Height) / track), false);
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) { drag = false; Capture = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle t = Thumb();
            if (t.IsEmpty) return;
            Hq(e.Graphics);
            float w = (hover || drag) ? Ui.D(6) : Ui.D(2);
            Ui.Fill(e.Graphics, new RectangleF((Width - w) / 2f, t.Y, w, t.Height), w / 2, Ui.T3);
        }
    }

    /// <summary>
    /// Khung cuộn tự làm: nội dung đặt trong Content, cuộn bằng cách dời Content lên; lăn chuột có trượt mượt;
    /// thanh cuộn mảnh nằm trong rãnh hẹp bên phải.
    /// </summary>
    class Scroller : Panel
    {
        public readonly Panel Content = new Panel();
        public readonly ThinBar Bar = new ThinBar();
        public static readonly int Gutter = Ui.D(10);
        int value, contentH, target, gen;

        public Scroller()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Ui.Layer;
            Content.BackColor = Ui.Layer;
            typeof(Control).GetProperty("DoubleBuffered", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(Content, true, null);
            Bar.Owner = this;
            Content.ControlAdded += delegate (object s, ControlEventArgs e) { Hook(e.Control); };
            Controls.Add(Content);
            Controls.Add(Bar);
        }

        void Hook(Control c)
        {
            if (c.TabStop || c is TextBox) c.Enter += delegate { Reveal(c); };
            foreach (Control k in c.Controls) Hook(k);
            c.ControlAdded += delegate (object s, ControlEventArgs e) { Hook(e.Control); };
        }

        public int Value { get { return value; } }
        public int ContentHeight { get { return contentH; } }
        int Max { get { return Math.Max(0, contentH - Height); } }

        public void SetContentHeight(int h)
        {
            contentH = h;
            value = Math.Min(value, Max);
            target = Math.Min(target, Max);
            Place();
        }

        void Place()
        {
            Content.SetBounds(0, -value, Width - Gutter, Math.Max(contentH, Height));
            Bar.SetBounds(Width - Gutter, 0, Gutter, Height);
            Bar.Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); value = Math.Min(value, Max); target = Math.Min(target, Max); Place(); }

        /// <summary>Tab tới một control khuất -> cuộn cho nó hiện ra.</summary>
        public void Reveal(Control c)
        {
            int top = 0;
            for (Control x = c; x != null && x != Content; x = x.Parent) top += x.Top;
            int bottom = top + c.Height;
            if (top < value) ScrollTo(top - Ui.D(16), true);
            else if (bottom > value + Height) ScrollTo(bottom - Height + Ui.D(16), true);
        }

        public void ScrollBy(int delta, bool animate) { ScrollTo(target + delta, animate); }

        public void ScrollTo(int v, bool animate)
        {
            target = Math.Max(0, Math.Min(Max, v));
            int my = ++gen;
            if (!animate || !Visible)
            {
                value = target;
                Place();
                return;
            }
            Ui.Animate(delegate
            {
                if (my != gen) return true;
                int diff = target - value;
                if (Math.Abs(diff) <= 2) { value = target; Place(); return true; }
                value += (int)Math.Round(diff * 0.3);                    // trượt chậm dần về đích (~0,15 s)
                Place();
                return false;
            });
        }

        /// <summary>Lăn chuột: delta 120 = một nấc ≈ 3 dòng.</summary>
        public void Wheel(int delta)
        {
            int lines = Math.Max(1, SystemInformation.MouseWheelScrollLines);
            ScrollBy(-delta * lines * Ui.D(18) / 120, true);
        }
    }

    /// <summary>Một trang: tiêu đề, có thể kèm công tắc bên phải, và các hàng xếp dọc giãn theo bề rộng cửa sổ.</summary>
    class Page : Scroller
    {
        readonly Label head = new Label();
        readonly List<Control> rows = new List<Control>();
        readonly Dictionary<Control, int> gaps = new Dictionary<Control, int>();       // khoảng cách phía trên hàng
        readonly HashSet<Control> off = new HashSet<Control>();                         // hàng đang ẩn
        Control right;

        public Page()
        {
            head.AutoSize = false;
            head.UseMnemonic = false;
            head.Font = Ui.Title;
            head.ForeColor = Ui.T1;
            head.TextAlign = ContentAlignment.MiddleLeft;
            Content.Controls.Add(head);
        }

        public string Head { set { head.Text = value; } }

        public void SetRight(Control c) { right = c; Content.Controls.Add(c); }

        public void Add(Control c, int gap) { rows.Add(c); gaps[c] = Ui.D(gap); Content.Controls.Add(c); }

        /// <summary>Hiện / ẩn một hàng. (Không hỏi c.Visible: cửa sổ đang ẩn thì mọi control con đều báo false.)</summary>
        public void Toggle(Control c, bool show)
        {
            if (off.Contains(c) != show) return;
            if (show) off.Remove(c); else off.Add(c);
            c.Visible = show;
            Arrange();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

        public void Arrange()
        {
            int x = Ui.D(24), w = Math.Min(Ui.D(1000), Width - Gutter - x - Ui.D(14));
            if (w < Ui.D(120)) return;
            Content.SuspendLayout();
            int y = Ui.D(16);
            head.SetBounds(x - Ui.D(3), y, w - (right == null ? 0 : right.Width), Ui.D(40));
            if (right != null) right.Location = new Point(x + w - right.Width, y);
            y += Ui.D(48);
            bool first = true;
            foreach (Control c in rows)
            {
                if (off.Contains(c)) continue;
                if (!first) y += gaps[c];
                first = false;
                c.SetBounds(x, y, w, c.Height);
                y += c.Height;
            }
            Content.ResumeLayout(true);
            SetContentHeight(y + Ui.D(20));
        }
    }

    /// <summary>Vùng nội dung bên phải thanh bên, bo góc trên trái như app của Windows 11.</summary>
    class Host : Smooth
    {
        public Host() { Passive(); BackColor = Ui.Base; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Hq(e.Graphics);
            Ui.Fill(e.Graphics, new RectangleF(0, 0, Width + Ui.D(20), Height + Ui.D(20)), Ui.D(8), Ui.Layer);
        }
    }

    // ================================================================ cửa sổ + khay hệ thống
    class MainForm : Form, IMessageFilter
    {
        const string Repo = "https://github.com/hoang7ong/DiscordMobileStatus";
        static string Version { get { return typeof(MainForm).Assembly.GetName().Version.ToString(3); } }
        static int D(float v) { return Ui.D(v); }

        readonly EventWaitHandle showEvt;
        readonly bool sample;             // chỉ để chụp ảnh giao diện: số mẫu, không nối Discord, không ghi cấu hình
        bool allowShow;
        bool exiting;
        Engine engine;
        Config cfg;
        bool loading;

        NotifyIcon tray;
        ToolStripMenuItem miOpen, miHide, miMusic, miVideo, miSc, miGame, miTikTok, miInsta, miExit;

        Host host;
        Toast toast;
        NavButton[] navs;
        Page[] pages;                     // 0 trạng thái, 1 chia sẻ, 2 nguồn, 3 cài đặt
        int current;

        HeadSwitch hsHome, hsShare;       // cùng một công tắc, có ở hai trang
        NowCard nowCard, gameCard;
        LinkList links;
        Item itMusic, itVideo, itSc, itGame, itTikTok, itInsta, itPaused, itPc, itPhone, itCode, itApk, itStartup, itLang, itTest, itAbout;
        CodeBox code;
        UiCombo cbLang;
        UiButton btnApk, btnTest, btnAbout;
        System.Windows.Forms.Timer clock;

        public MainForm(bool startHidden, EventWaitHandle showEvt)
        {
            this.showEvt = showEvt;
            Config.ChooseLocation();
            cfg = Config.Load();
            if (cfg.ArtTopic.Length == 0)
            {
                cfg.ArtTopic = Config.RandomTopic("yts-art-");
                try { cfg.Save(); } catch (Exception) { }
            }
            if (cfg.Lang != "vi" && cfg.Lang != "en")
                cfg.Lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? "vi" : "en";
            L.En = cfg.Lang == "en";
            AutoStart.Refresh();
            allowShow = !startHidden;
            Log.W("Khởi động Discord Mobile Status " + Version + ", cấu hình: " + Config.FilePath);

            BuildUi();
            BuildTray();
            ApplyLang();
            LoadToUi();
            Application.AddMessageFilter(this);
            IntPtr h = Handle;          // tạo handle ngay để nhận trạng thái kể cả khi khởi động ẩn
            GC.KeepAlive(h);

            engine = new Engine(cfg.Copy());
            engine.StatusChanged += OnStatus;
            engine.GameStatusChanged += OnGameStatus;
            engine.Start();
            if (!allowShow) ScheduleTrim(15000);       // khởi động ẩn cùng Windows -> trả RAM khởi động thừa

            Thread t = new Thread(delegate ()
            {
                while (true)
                {
                    showEvt.WaitOne();
                    try { BeginInvoke(new Action(ShowFromTray)); } catch (Exception) { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>Cửa sổ mẫu để chụp ảnh, xem Shoot().</summary>
        MainForm(string lang)
        {
            sample = true;
            allowShow = true;
            L.En = lang == "en";
            cfg = new Config();
            cfg.Lang = lang;
            cfg.Channel = "nc-abcd-efgh-jkmn";
            BuildUi();
            ApplyLang();
            LoadToUi();
            itStartup.Sw.Checked = true;
            pending = new string[] { L.T("Đã kết nối · nhận lúc 20:15:04", "Connected · received at 20:15:04"), L.T("Đang phát: Đêm thành phố", "Playing: City Night"),
                                     L.T("Đã nối (long)", "Connected (long)"), "" };
            pendingGame = L.T("Đang chơi: Liên Quân Mobile", "Playing: Arena of Valor");
            PaintStatus();
        }

        protected override bool ShowWithoutActivation { get { return sample; } }

        protected override void SetVisibleCore(bool value)
        {
            if (!allowShow)
            {
                value = false;
                if (!IsHandleCreated) CreateHandle();
            }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Ui.DarkWindow(Handle);
        }

        /// <summary>Lăn chuột ở bất cứ đâu trong cửa sổ đều cuộn trang (mặc định WinForms chỉ cuộn khi panel có focus).</summary>
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != 0x020A || !Visible || pages == null) return false;
            Control c = Control.FromHandle(m.HWnd);
            if (c == null || c.FindForm() != this) return false;
            int delta = (short)(((long)m.WParam >> 16) & 0xFFFF);
            pages[current].Wheel(delta);
            return true;
        }

        // ------------------------------------------------ dựng giao diện
        Item SwitchItem(Page p, string icon, string logo, int gap)
        {
            Item it = new Item(icon, logo == null ? null : Ui.Logo(logo), new UiSwitch());
            it.Sw.Toggled += delegate { SaveFlags(); };
            p.Add(it, gap);
            return it;
        }

        static UiButton NewButton(int width) { UiButton b = new UiButton(); b.Width = D(width); return b; }

        void BuildUi()
        {
            SuspendLayout();
            Text = L.App;
            Font = Ui.Body;
            BackColor = Ui.Base;
            ForeColor = Ui.T1;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;    // tự nhân tỉ lệ qua D()
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            string[] icons = { "\uE80F", "\uE72D", "\uE703", "\uE713" };
            navs = new NavButton[icons.Length];
            Page[] made = new Page[icons.Length];
            host = new Host();
            for (int i = 0; i < icons.Length; i++)
            {
                int k = i;
                navs[i] = new NavButton(icons[i]);
                navs[i].TabIndex = i;
                navs[i].Click += delegate { Go(k); };
                Controls.Add(navs[i]);
                made[i] = new Page();
                made[i].Visible = false;
                host.Controls.Add(made[i]);
            }
            host.TabIndex = icons.Length;
            Controls.Add(host);
            toast = new Toast();
            host.Controls.Add(toast);

            // ---- trạng thái
            hsHome = new HeadSwitch();
            hsShare = new HeadSwitch();
            hsHome.Sw.Toggled += delegate { hsShare.Sw.Checked = hsHome.Sw.Checked; SaveFlags(); };
            hsShare.Sw.Toggled += delegate { hsHome.Sw.Checked = hsShare.Sw.Checked; SaveFlags(); };
            made[0].SetRight(hsHome);
            nowCard = new NowCard();
            gameCard = new NowCard();
            gameCard.Height = D(96);
            links = new LinkList(new string[] { "\uE8BD", "\uE7F4", "\uE8EA", "\uE7FC" });
            made[0].Add(nowCard, 0);
            made[0].Add(gameCard, 8);
            made[0].Add(links, 8);
            made[0].Toggle(gameCard, false);

            // ---- chia sẻ
            made[1].SetRight(hsShare);
            itMusic = SwitchItem(made[1], null, "ytmusic", 4);
            itVideo = SwitchItem(made[1], null, "youtube", 4);
            itSc = SwitchItem(made[1], null, "soundcloud", 4);
            itTikTok = SwitchItem(made[1], null, "tiktok", 4);
            itInsta = SwitchItem(made[1], null, "instagram", 4);
            itGame = SwitchItem(made[1], null, "game", 4);
            itPaused = SwitchItem(made[1], "\uE769", null, 12);

            // ---- nguồn
            itPc = SwitchItem(made[2], "\uE7F4", null, 4);
            itPhone = SwitchItem(made[2], "\uE8EA", null, 4);
            code = new CodeBox();
            code.Save.Primary = true;
            code.Save.Click += delegate { SaveCode(); };
            code.Box.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveCode(); } };
            itCode = new Item("\uE8D7", null, code);
            made[2].Add(itCode, 4);
            btnApk = NewButton(120);
            btnApk.Click += delegate { OpenLink(Repo + "/releases/latest"); };
            itApk = new Item("\uE896", null, btnApk);
            made[2].Add(itApk, 4);

            // ---- cài đặt
            itStartup = new Item("\uE7E8", null, new UiSwitch());
            itStartup.Sw.Toggled += delegate { SaveStartup(); };
            made[3].Add(itStartup, 4);
            cbLang = new UiCombo(new string[] { "Tiếng Việt", "English" });
            cbLang.Width = D(160);
            cbLang.Index = L.En ? 1 : 0;
            cbLang.Changed += delegate { SaveLang(cbLang.Index == 1); };
            itLang = new Item("\uE774", null, cbLang);
            made[3].Add(itLang, 4);
            btnTest = NewButton(120);
            btnTest.Click += delegate
            {
                if (engine == null) return;
                engine.Demo();
                toast.Say(L.T("Mở hồ sơ Discord của bạn để xem bài mẫu", "Open your Discord profile to see the test track"));
            };
            itTest = new Item("\uE724", null, btnTest);
            made[3].Add(itTest, 4);
            btnAbout = NewButton(120);
            btnAbout.Text = "GitHub";
            btnAbout.Click += delegate { OpenLink(Repo); };
            itAbout = new Item("\uE946", null, btnAbout);
            made[3].Add(itAbout, 4);

            // đồng hồ của bài đang hiện: chỉ chạy khi đang mở trang Trạng thái
            clock = new System.Windows.Forms.Timer();
            clock.Interval = 1000;
            clock.Tick += delegate { PaintNow(); };

            pages = made;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = SizeFromClientSize(new Size(Math.Min(D(680), wa.Width - D(40)), Math.Min(D(400), wa.Height - D(80))));
            ClientSize = new Size(Math.Min(D(780), wa.Width - D(40)), Math.Min(D(560), wa.Height - D(80)));
            ResumeLayout(false);
            LayoutUi();
            Go(0);
        }

        protected override void OnClientSizeChanged(EventArgs e) { base.OnClientSizeChanged(e); LayoutUi(); }

        void LayoutUi()
        {
            if (pages == null || ClientSize.Width < D(200) || ClientSize.Height < D(100)) return;      // đang thu nhỏ
            int side = D(84), step = D(62);
            for (int i = 0; i < navs.Length - 1; i++) navs[i].Location = new Point(D(6), D(4) + i * step);
            navs[navs.Length - 1].Location = new Point(D(6), ClientSize.Height - navs[0].Height - D(8));
            host.SetBounds(side, 0, ClientSize.Width - side, ClientSize.Height);
            // chừa mép trên và mép trái để thấy góc bo của vùng nội dung
            foreach (Page p in pages) p.SetBounds(D(8), D(8), host.Width - D(8), host.Height - D(8));
            toast.Place();
        }

        void Go(int k)
        {
            current = k;
            for (int i = 0; i < pages.Length; i++) { navs[i].Selected = i == k; pages[i].Visible = i == k; }
            RunClock();
        }

        void RunClock()
        {
            bool run = !sample && Visible && current == 0 && WindowState != FormWindowState.Minimized;
            if (run) PaintNow();
            clock.Enabled = run;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (pages != null) RunClock(); }

        void BuildTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenu();
            menu.Font = Ui.Body;
            menu.ShowImageMargin = true;
            menu.Opened += delegate { Ui.RoundMenu(menu.Handle); };
            miOpen = new ToolStripMenuItem();
            miOpen.Click += delegate { ShowFromTray(); };
            miHide = new ToolStripMenuItem();
            miHide.Click += delegate { bool on = !hsHome.Sw.Checked; hsHome.Sw.Checked = on; hsShare.Sw.Checked = on; SaveFlags(); };
            miMusic = TrayItem("YouTube Music", itMusic);
            miVideo = TrayItem("YouTube", itVideo);
            miSc = TrayItem("SoundCloud", itSc);
            miTikTok = TrayItem("TikTok", itTikTok);
            miInsta = TrayItem("Instagram", itInsta);
            miGame = TrayItem("", itGame);
            miExit = new ToolStripMenuItem();
            miExit.Click += delegate { ExitApp(); };
            menu.Items.Add(miOpen);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miHide);
            menu.Items.Add(miMusic);
            menu.Items.Add(miVideo);
            menu.Items.Add(miSc);
            menu.Items.Add(miTikTok);
            menu.Items.Add(miInsta);
            menu.Items.Add(miGame);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miExit);
            foreach (ToolStripItem mi in menu.Items) if (mi is ToolStripMenuItem) mi.Padding = new Padding(0, D(3), 0, D(3));

            tray = new NotifyIcon();
            try { tray.Icon = new Icon(Icon, SystemInformation.SmallIconSize); }
            catch (Exception) { tray.Icon = SystemIcons.Application; }
            tray.Text = L.App;
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.MouseClick += delegate (object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowFromTray(); };
        }

        ToolStripMenuItem TrayItem(string text, Item it)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.Click += delegate { it.Sw.Checked = !it.Sw.Checked; SaveFlags(); };
            return mi;
        }

        /// <summary>Đặt toàn bộ chữ trên cửa sổ + menu khay theo ngôn ngữ đang chọn.</summary>
        void ApplyLang()
        {
            string[] names = { L.T("Trạng thái", "Status"), L.T("Chia sẻ", "Sharing"), L.T("Nguồn", "Sources"), L.T("Cài đặt", "Settings") };
            for (int i = 0; i < names.Length; i++) { navs[i].Text = names[i]; pages[i].Head = names[i]; }
            string share = L.T("Chia sẻ lên Discord", "Share on Discord");
            hsHome.SetText(share);
            hsShare.SetText(share);
            links.SetKey(0, "Discord");
            links.SetKey(1, L.T("Máy tính", "Computer"));
            links.SetKey(2, L.T("Điện thoại", "Phone"));
            links.SetKey(3, "Game");

            string both = L.T("Trình duyệt và điện thoại", "Browser and phone");
            itMusic.SetText("YouTube Music", both);
            itVideo.SetText("YouTube", both);
            itSc.SetText("SoundCloud", both);
            itTikTok.SetText("TikTok", both);
            itInsta.SetText("Instagram", L.T("Trình duyệt: Reels. Điện thoại: bất cứ khi nào mở Instagram.", "Browser: Reels. Phone: whenever Instagram is open."));
            itGame.SetText(L.T("Game trên điện thoại", "Phone games"), L.T("Cần app trên điện thoại", "Requires the phone app"));
            itPaused.SetText(L.T("Hiện khi tạm dừng", "Show while paused"), L.T("Tối đa 5 phút", "Up to 5 minutes"));

            itPc.SetText(L.T("Trình duyệt trên máy này", "Browser on this PC"),
                PcMedia.Supported ? L.T("Chrome, Edge, Cốc Cốc, Firefox, Brave, Opera", "Chrome, Edge, Firefox, Brave, Opera")
                                  : L.T("Cần Windows 10 bản 1809 trở lên", "Requires Windows 10 1809 or later"));
            itPhone.SetText(L.T("Điện thoại Android", "Android phone"), L.T("Nhạc, video và game trên điện thoại", "Music, videos and games on your phone"));
            itCode.SetText(L.T("Mã kết nối", "Pairing code"), L.T("Hiện trong app trên điện thoại", "Shown in the phone app"));
            code.Box.AccessibleName = L.T("Mã kết nối", "Pairing code");
            code.Save.Text = L.T("Lưu", "Save");
            itApk.SetText(L.T("App trên điện thoại", "Phone app"), "DiscordMobileStatus.apk");
            btnApk.Text = L.T("Tải xuống", "Download");

            itStartup.SetText(L.T("Khởi động cùng Windows", "Start with Windows"), L.T("Chạy ẩn ở khay hệ thống", "Starts in the notification area"));
            itLang.SetText(L.T("Ngôn ngữ", "Language"), "");
            itTest.SetText(L.T("Kiểm tra Discord", "Test Discord"), L.T("Hiện một bài mẫu trong 20 giây", "Shows a test track for 20 seconds"));
            btnTest.Text = L.T("Kiểm tra", "Test");
            itAbout.SetText(L.App, L.T("Phiên bản ", "Version ") + Version);

            if (tray != null)
            {
                miOpen.Text = L.T("Mở ", "Open ") + L.App;
                miHide.Text = share;
                miGame.Text = L.T("Game trên điện thoại", "Phone games");
                miExit.Text = L.T("Thoát", "Exit");
            }
            PaintStatus();
        }

        // ------------------------------------------------ dữ liệu <-> giao diện
        void LoadToUi()
        {
            loading = true;
            hsHome.Sw.Checked = hsShare.Sw.Checked = !cfg.Hidden;
            itMusic.Sw.Checked = cfg.ShareMusic;
            itVideo.Sw.Checked = cfg.ShareVideo;
            itSc.Sw.Checked = cfg.ShareSoundCloud;
            itTikTok.Sw.Checked = cfg.ShareTikTok;
            itInsta.Sw.Checked = cfg.ShareInsta;
            itGame.Sw.Checked = cfg.ShareGame;
            itPaused.Sw.Checked = cfg.ShowPaused;
            itPc.Sw.Checked = cfg.UsePc && PcMedia.Supported;
            itPc.Sw.Enabled = PcMedia.Supported;
            itPhone.Sw.Checked = cfg.UsePhone;
            code.Box.Text = cfg.Channel;
            try { itStartup.Sw.Checked = AutoStart.IsOn(); } catch (Exception) { }
            loading = false;
            Sync();
        }

        /// <summary>Menu khay, hàng bị mờ và hàng ẩn theo cấu hình hiện tại.</summary>
        void Sync()
        {
            bool on = !cfg.Hidden;
            foreach (Item it in new Item[] { itMusic, itVideo, itSc, itTikTok, itInsta, itGame, itPaused }) it.Sw.Enabled = on;
            pages[2].Toggle(itCode, cfg.UsePhone);
            pages[2].Toggle(itApk, cfg.UsePhone);
            if (tray == null) return;
            miHide.Checked = on;
            miMusic.Checked = cfg.ShareMusic;
            miVideo.Checked = cfg.ShareVideo;
            miGame.Checked = cfg.ShareGame;
            miTikTok.Checked = cfg.ShareTikTok;
            miSc.Checked = cfg.ShareSoundCloud;
            miInsta.Checked = cfg.ShareInsta;
            miMusic.Enabled = miVideo.Enabled = miSc.Enabled = miGame.Enabled = miTikTok.Enabled = miInsta.Enabled = on;
        }

        void SaveFlags()
        {
            if (loading || engine == null) return;
            bool phoneChanged = cfg.UsePhone != itPhone.Sw.Checked;
            cfg.Hidden = !hsHome.Sw.Checked;
            cfg.ShareMusic = itMusic.Sw.Checked;
            cfg.ShareVideo = itVideo.Sw.Checked;
            cfg.ShareGame = itGame.Sw.Checked;
            cfg.ShareTikTok = itTikTok.Sw.Checked;
            cfg.ShareSoundCloud = itSc.Sw.Checked;
            cfg.ShareInsta = itInsta.Sw.Checked;
            cfg.ShowPaused = itPaused.Sw.Checked;
            if (PcMedia.Supported) cfg.UsePc = itPc.Sw.Checked;
            cfg.UsePhone = itPhone.Sw.Checked;
            Sync();
            WriteConfig();
            if (phoneChanged) engine.Reconfigure(cfg.Copy());
            else { engine.Cfg = cfg.Copy(); engine.Poke(); }
        }

        void SaveCode()
        {
            if (engine == null) return;
            string ch = code.Box.Text.Trim();
            if (ch.Length > 0 && !Regex.IsMatch(ch, "^[A-Za-z0-9_-]{6,64}$"))
            {
                toast.Say(L.T("Mã chưa đúng. Mã có dạng nc-abcd-efgh-jkmn.", "That code is not valid. It looks like nc-abcd-efgh-jkmn."));
                code.Box.Focus();
                return;
            }
            bool changed = ch != cfg.Channel;
            cfg.Channel = ch;
            if (!WriteConfig()) return;
            if (changed) engine.Reconfigure(cfg.Copy());
            else { engine.Cfg = cfg.Copy(); engine.Poke(); }
            toast.Say(ch.Length > 0 ? L.T("Đã lưu mã kết nối", "Pairing code saved") : L.T("Đã xoá mã kết nối", "Pairing code removed"));
        }

        void SaveLang(bool en)
        {
            if (engine == null || en == L.En) return;
            L.En = en;
            cfg.Lang = en ? "en" : "vi";
            WriteConfig();
            ApplyLang();
            engine.Cfg = cfg.Copy();
            engine.Relabel();
        }

        void SaveStartup()
        {
            if (loading || sample) return;
            try { AutoStart.Set(itStartup.Sw.Checked); }
            catch (Exception e)
            {
                toast.Say(L.T("Không đổi được cài đặt khởi động: ", "Could not change the startup setting: ") + e.Message);
                try { itStartup.Sw.Checked = AutoStart.IsOn(); } catch (Exception) { }
            }
        }

        bool WriteConfig()
        {
            try { cfg.Save(); return true; }
            catch (Exception e)
            {
                // có thể đang bấm từ menu khay, lúc cửa sổ ẩn -> dùng hộp thoại
                MessageBox.Show(this, L.T("Không lưu được ", "Could not save ") + Config.FilePath + ":\n" + e.Message, L.App, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        void OpenLink(string url)
        {
            if (sample) return;
            try { using (Process.Start(url)) { } }
            catch (Exception) { toast.Say(url); }
        }

        // ------------------------------------------------ trạng thái (cửa sổ ẩn thì không vẽ)
        string pendingGame;
        string[] pending;
        string lastTip;

        void OnGameStatus(string g)
        {
            if (!IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    pendingGame = g;
                    if (Visible) PaintStatus();
                }));
            }
            catch (Exception) { }
        }

        void OnStatus(string phone, string pc, string discord, string now)
        {
            if (!IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    pending = new string[] { phone, pc, discord, now };
                    string tip = "Discord Status · " + now;
                    if (tip.Length > 63) tip = tip.Substring(0, 62) + "…";
                    if (tip != lastTip) { lastTip = tip; tray.Text = tip; }
                    if (Visible) PaintStatus();
                }));
            }
            catch (Exception) { }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (pages == null) return;
            if (Visible) PaintStatus();
            RunClock();
        }

        /// <summary>Màu chấm: xanh = đang chạy / đang hiện, xám = chờ, đỏ = lỗi / tắt.</summary>
        static Color Tone(string s)
        {
            if (string.IsNullOrEmpty(s) || s == "—") return Ui.T4;
            string l = s.ToLowerInvariant();
            if (l.Contains("lỗi") || l.Contains("error") || l.Contains("cannot") || l.Contains("mất kết nối") || l.Contains("disconnected") || l.Contains("chưa mở") || l.Contains("not open")
                || l.Contains("từ chối") || l.Contains("rejected")) return Ui.Red;
            if (l.StartsWith("không ") || l.StartsWith("not ") || l.StartsWith("nothing")) return Ui.T4;
            if (l.Contains("đang nghe") || l.Contains("đang xem") || l.Contains("đang chơi") || l.Contains("đang phát") || l.Contains("listening")
                || l.Contains("watching") || l.Contains("playing") || l.Contains("đã nối") || l.Contains("connected") || l.Contains("đã kết nối")) return Ui.Green;
            return Ui.T4;
        }

        void PaintStatus()
        {
            if (pendingGame != null) links.SetValue(3, pendingGame, Tone(pendingGame));
            string[] p = pending;
            if (p != null)
            {
                links.SetValue(0, p[2], Tone(p[2]));
                links.SetValue(1, p[1], Tone(p[1]));
                links.SetValue(2, p[0], Tone(p[0]));
            }
            PaintNow();
        }

        /// <summary>Hai thẻ lớn: đúng thứ đang nằm trên hồ sơ Discord lúc này.</summary>
        void PaintNow()
        {
            Track t = engine != null ? engine.Shown : sample ? SampleTrack() : null;
            GameTrack g = engine != null ? engine.ShownGame : sample ? SampleGame() : null;
            if (t != null)
            {
                string app = Track.AppName(t.App);
                bool music = t.App == "ytmusic" || t.App == "soundcloud";
                string kind = !t.Playing ? L.T("Tạm dừng · ", "Paused · ") + app : (music ? L.T("Đang nghe ", "Listening to ") : L.T("Đang xem ", "Watching ")) + app;
                bool phoneSocial = t.Source == "phone-social";
                string title = phoneSocial ? L.T("Lướt ", "Scrolling ") + app : t.Title;
                string sub = phoneSocial ? L.OnMobile() : t.Artist;
                nowCard.Show(Ui.Logo(t.App), kind, title, sub, t.Playing ? t.StartMs : 0, t.IsSocial ? 0 : t.DurationMs);
            }
            else if (cfg.Hidden)
                nowCard.Show(null, "", L.T("Đang tắt chia sẻ", "Sharing is off"), L.T("Bạn bè không thấy gì trên Discord", "Friends see nothing on Discord"), 0, 0);
            else if (pending != null && pending[2].StartsWith(L.NoDiscord()))
                nowCard.Show(null, "", L.NoDiscord(), L.T("Mở app Discord trên máy tính này", "Open the Discord app on this PC"), 0, 0);
            else
            {
                string s = pending == null ? "" : pending[3];
                nowCard.Show(null, "", s.Length > 0 ? s : L.Nothing(), L.T("Phát nhạc hoặc video để hiện lên Discord", "Play music or a video to show it on Discord"), 0, 0);
            }
            if (g != null) gameCard.Show(Ui.Logo("game"), L.T("Đang chơi", "Playing"), g.Name, L.OnMobile(), g.StartMs, 0);
            pages[0].Toggle(gameCard, g != null);
        }

        // ------------------------------------------------ khay
        System.Windows.Forms.Timer trimTimer;

        /// <summary>Sau vài giây chạy ẩn thì trả RAM không dùng cho Windows (một lần).</summary>
        void ScheduleTrim(int ms)
        {
            if (trimTimer == null)
            {
                trimTimer = new System.Windows.Forms.Timer();
                trimTimer.Tick += delegate
                {
                    trimTimer.Stop();
                    if (!Visible) Program.TrimMemory();
                };
            }
            trimTimer.Stop();
            trimTimer.Interval = ms;
            trimTimer.Start();
        }

        void ShowFromTray()
        {
            allowShow = true;
            PaintStatus();
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        void HideToTray()
        {
            Hide();
            ScheduleTrim(3000);
            if (cfg.Balloon)
            {
                tray.ShowBalloonTip(4000, L.App + L.T(" vẫn đang chạy", " is still running"),
                    L.T("Muốn tắt hẳn: chuột phải vào biểu tượng, chọn Thoát.", "To quit, right-click the icon and choose Exit."), ToolTipIcon.Info);
                cfg.Balloon = false;
                try { cfg.Save(); } catch (Exception) { }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (sample) { base.OnFormClosing(e); return; }
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;        // bấm X -> xuống khay, không tắt
                HideToTray();
                return;
            }
            exiting = true;
            ShutdownEngine();
            base.OnFormClosing(e);
        }

        void ExitApp()
        {
            exiting = true;
            ShutdownEngine();
            Close();
            Application.Exit();
        }

        bool shutDown;
        void ShutdownEngine()
        {
            if (shutDown) return;
            shutDown = true;
            Log.W("Thoát Discord Mobile Status");
            clock.Stop();
            try { Application.RemoveMessageFilter(this); } catch (Exception) { }
            try { engine.Stop(); } catch (Exception) { }
            tray.Visible = false;
            tray.Dispose();
        }

        // ------------------------------------------------ chụp ảnh giao diện cho README: DiscordMobileStatus.exe --chup docs
        static Track SampleTrack()
        {
            Track t = new Track();
            t.Title = L.T("Đêm thành phố", "City Night");
            t.Artist = L.T("Bài mẫu", "Sample track");
            t.Playing = true;
            t.DurationMs = 248000;
            t.StartMs = U.NowMs() - 83000;
            return t;
        }

        static GameTrack SampleGame()
        {
            GameTrack g = new GameTrack();
            g.Name = L.T("Liên Quân Mobile", "Arena of Valor");
            g.StartMs = U.NowMs() - 1394000;
            return g;
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);

        public static void Shoot(string dir)
        {
            Directory.CreateDirectory(dir);
            string[] names = { "status", "sharing", "sources", "settings" };
            foreach (string lang in new string[] { "vi", "en" })
                using (MainForm f = new MainForm(lang))
                {
                    f.StartPosition = FormStartPosition.Manual;
                    f.ShowInTaskbar = false;
                    f.Location = new Point(SystemInformation.VirtualScreen.Right + 200, 0);      // ngoài màn hình
                    f.Show();
                    for (int i = 0; i < names.Length; i++)
                    {
                        f.Go(i);
                        f.Refresh();
                        for (int k = 0; k < 12; k++) { Application.DoEvents(); Thread.Sleep(25); }
                        f.Snap(Path.Combine(dir, names[i] + "-" + lang + ".png"));
                    }
                }
        }

        void Snap(string file)
        {
            RECT w, v;
            GetWindowRect(Handle, out w);
            if (DwmGetWindowAttribute(Handle, 9, out v, 16) != 0) v = w;          // khung thấy được, bỏ viền ẩn để kéo cỡ cửa sổ
            using (Bitmap all = new Bitmap(w.R - w.L, w.B - w.T, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(all))
                {
                    IntPtr dc = g.GetHdc();
                    PrintWindow(Handle, dc, 2);
                    g.ReleaseHdc(dc);
                }
                Rectangle r = new Rectangle(v.L - w.L, v.T - w.T, v.R - v.L, v.B - v.T);
                r.Intersect(new Rectangle(0, 0, all.Width, all.Height));
                using (Bitmap cut = all.Clone(r, all.PixelFormat)) cut.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
}
