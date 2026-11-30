// 만화 보관함 — 연결해서 넣기(복사 안 함: 외장 하드 등) · 여러 사이트 링크 장면(구글 드라이브·비메오·드롭박스·사진/영상 주소·아무 사이트)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ComicShelf
{
    // ───────────────────────── 연결한 파일 (.link) ─────────────────────────
    // 화 폴더에 0005.link 처럼 저장: 첫 줄 = 원래 파일의 전체 경로. 파일은 복사하지 않음
    static class Links
    {
        public const string Ext = ".link";
        static readonly Dictionary<string, KeyValuePair<DateTime, string>> cache = new Dictionary<string, KeyValuePair<DateTime, string>>(StringComparer.OrdinalIgnoreCase);

        public static bool IsLink(string p) { return p != null && Path.GetExtension(p).Equals(Ext, StringComparison.OrdinalIgnoreCase); }

        public static string Target(string p)
        {
            lock (cache)
            {
                try
                {
                    var t = File.GetLastWriteTimeUtc(p);
                    KeyValuePair<DateTime, string> v;
                    if (cache.TryGetValue(p, out v) && v.Key == t) return v.Value;
                    string s = File.ReadAllText(p, Encoding.UTF8).Replace("\r", "").Split('\n')[0].Trim();
                    if (s.Length == 0) return null;
                    cache[p] = new KeyValuePair<DateTime, string>(t, s);
                    return s;
                }
                catch { return null; }
            }
        }

        // 연결이면 원래 파일 경로, 아니면 그대로
        public static string Real(string p)
        {
            if (!IsLink(p)) return p;
            return Target(p) ?? p;
        }

        public static bool Missing(string p)
        {
            if (!IsLink(p)) return false;
            string t = Target(p);
            return t == null || !File.Exists(t);
        }

        public static string MissingText(string p)
        {
            return "연결한 파일을 찾을 수 없어요\n" + (Target(p) ?? "") + "\n(외장 하드라면 꽂혀 있는지 확인해 주세요)";
        }

        public static string MakeTemp(string target)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "만화보관함_" + Guid.NewGuid().ToString("N") + Ext);
            File.WriteAllText(tmp, Path.GetFullPath(target), new UTF8Encoding(false));
            return tmp;
        }
    }

    // ───────────────────────── 폴더 장면 (.folder) ─────────────────────────
    // 폴더 모양 + 폴더 이름 그림. 누르면 그 폴더가 탐색기로 열림. 그림은 원하면 다른 그림으로 바꿀 수 있음
    class FolderScene
    {
        public const string Ext = ".folder";
        static readonly System.Web.Script.Serialization.JavaScriptSerializer Json = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        public string Dir = "", Name = "";
        public byte[] Image;   // 바꾼 그림 (없으면 기본 폴더 그림)

        public static bool Is(string p) { return p != null && Path.GetExtension(p).Equals(Ext, StringComparison.OrdinalIgnoreCase); }
        public bool Missing { get { return !Directory.Exists(Dir); } }

        public static string NameOf(string dir)
        {
            string d = dir.TrimEnd('\\');
            string n = Path.GetFileName(d);
            return n.Length > 0 ? n : d.TrimEnd(':') + " 드라이브";
        }

        public static FolderScene Load(string path)
        {
            var f = new FolderScene();
            try
            {
                var d = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                object o;
                if (d.TryGetValue("dir", out o)) f.Dir = o as string ?? "";
                if (d.TryGetValue("name", out o)) f.Name = o as string ?? "";
                if (d.TryGetValue("image", out o) && o is string && ((string)o).Length > 0) f.Image = Convert.FromBase64String((string)o);
            }
            catch { }
            if (f.Name.Length == 0 && f.Dir.Length > 0) f.Name = NameOf(f.Dir);
            return f;
        }

        public void Save(string path)
        {
            var d = new Dictionary<string, object> { { "dir", Dir }, { "name", Name }, { "image", Image == null ? "" : Convert.ToBase64String(Image) } };
            File.WriteAllText(path, Json.Serialize(d), new UTF8Encoding(false));
        }

        public static string MakeTemp(string dir)
        {
            var f = new FolderScene { Dir = Path.GetFullPath(dir), Name = NameOf(dir) };
            string tmp = Path.Combine(Path.GetTempPath(), "만화보관함_" + Guid.NewGuid().ToString("N") + Ext);
            f.Save(tmp);
            return tmp;
        }

        // 바꿀 그림 넣기 (가로 1600 이하로 줄여서 담음)
        public void SetImage(string file)
        {
            using (var src = Pics.Load(file))
            {
                int w = Math.Min(1600, src.Width), h = Math.Max(1, src.Height * w / Math.Max(1, src.Width));
                using (var b = w == src.Width ? new Bitmap(src) : Pics.Scale(src, w, h))
                using (var ms = new MemoryStream())
                {
                    b.Save(ms, ImageFormat.Png);
                    Image = ms.ToArray();
                }
            }
        }

        public Size NaturalSize
        {
            get
            {
                if (Image != null) { try { using (var ms = new MemoryStream(Image)) using (var img = System.Drawing.Image.FromStream(ms, false, false)) return img.Size; } catch { } }
                return new Size(900, 380);
            }
        }

        public Bitmap Render()
        {
            if (Image != null)
            {
                try
                {
                    Bitmap b;
                    using (var ms = new MemoryStream(Image)) using (var img = System.Drawing.Image.FromStream(ms)) b = new Bitmap(img);
                    using (var g = Graphics.FromImage(b))
                    {
                        // 바꾼 그림이어도 왼쪽 위에 작게 폴더 이름
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        float fs = Math.Max(10f, b.Width / 60f);
                        using (var font = new Font("맑은 고딕", fs, FontStyle.Bold))
                        {
                            string t = "폴더 · " + Name + (Missing ? "  (찾을 수 없어요)" : "");
                            var sz = g.MeasureString(t, font);
                            var r = new RectangleF(fs, fs, Math.Min(b.Width - fs * 2, sz.Width + fs), sz.Height + fs * 0.4f);
                            using (var bg = new SolidBrush(Color.FromArgb(190, 20, 20, 24))) using (var gp = Theme.Round(Rectangle.Round(r), (int)(fs * 0.5f))) g.FillPath(bg, gp);
                            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                                g.DrawString(t, font, Brushes.White, r, sf);
                        }
                    }
                    return b;
                }
                catch { }
            }
            var bmp = new Bitmap(900, 380);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.FromArgb(40, 42, 50));
                // 폴더 모양
                var yellow = Missing ? Color.FromArgb(140, 140, 140) : Color.FromArgb(255, 196, 70);
                var dark = Missing ? Color.FromArgb(110, 110, 110) : Color.FromArgb(230, 160, 40);
                var tab = new Rectangle(350, 46, 90, 36);
                var body = new Rectangle(350, 64, 200, 140);
                using (var br = new SolidBrush(dark)) using (var gp = Theme.Round(tab, 8)) g.FillPath(br, gp);
                using (var br = new SolidBrush(dark)) using (var gp = Theme.Round(body, 12)) g.FillPath(br, gp);
                using (var br = new SolidBrush(yellow)) using (var gp = Theme.Round(new Rectangle(body.X, body.Y + 22, body.Width, body.Height - 22), 12)) g.FillPath(br, gp);
                using (var f1 = new Font("맑은 고딕", 22f, FontStyle.Bold))
                using (var f2 = new Font("맑은 고딕", 11f))
                using (var f3 = new Font("맑은 고딕", 12f, FontStyle.Bold))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    g.DrawString(Name, f1, Brushes.White, new RectangleF(30, 214, 840, 50), sf);
                    using (var sub = new SolidBrush(Color.FromArgb(160, 164, 176)))
                        g.DrawString(Dir, f2, sub, new RectangleF(30, 266, 840, 30), new StringFormat(sf) { Trimming = StringTrimming.EllipsisPath });
                    if (Missing)
                        using (var red = new SolidBrush(Color.FromArgb(255, 120, 110)))
                            g.DrawString("폴더를 찾을 수 없어요 (외장 하드라면 꽂혀 있는지 확인해 주세요)", f3, red, new RectangleF(30, 312, 840, 34), sf);
                    else
                        using (var acc = new SolidBrush(Theme.Accent))
                            g.DrawString("누르면 폴더가 열려요", f3, acc, new RectangleF(30, 312, 840, 34), sf);
                }
            }
            return bmp;
        }
    }

    // ───────────────────────── 사이트 링크 장면 (.weblink) ─────────────────────────
    class WebLink
    {
        public const string Ext = ".weblink";
        static readonly System.Web.Script.Serialization.JavaScriptSerializer Json = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static readonly string[] VideoExts = { ".mp4", ".webm", ".m4v", ".mov", ".ogv" };
        static readonly string[] ImageExts = { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp" };

        // Type: drive(구글 드라이브 파일) · drivefolder(구글 드라이브 폴더) · vimeo · video(영상 주소) · image(사진 주소) · page(아무 사이트)
        public string Url = "", Type = "page", Id = "", Embed = "", View = "", Direct = "", Title = "", Site = "";
        public int W = 16, H = 9;
        public bool NeedLogin;
        public byte[] Thumb;

        public static bool Is(string path) { return Path.GetExtension(path).Equals(Ext, StringComparison.OrdinalIgnoreCase); }

        public static WebLink Load(string path)
        {
            var l = new WebLink();
            try
            {
                var d = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                Func<string, string> s = k => { object o; return d.TryGetValue(k, out o) ? (o as string ?? "") : ""; };
                l.Url = s("url"); l.Type = s("type"); l.Id = s("id"); l.Embed = s("embed"); l.View = s("view"); l.Direct = s("direct");
                l.Title = s("title"); l.Site = s("site");
                object v;
                if (d.TryGetValue("w", out v)) l.W = Convert.ToInt32(v);
                if (d.TryGetValue("h", out v)) l.H = Convert.ToInt32(v);
                if (d.TryGetValue("login", out v)) l.NeedLogin = Convert.ToBoolean(v);
                string th = s("thumb");
                if (th.Length > 0) l.Thumb = Convert.FromBase64String(th);
            }
            catch { }
            if (l.W <= 0 || l.H <= 0) { l.W = 16; l.H = 9; }
            if (l.Type.Length == 0) l.Type = "page";
            return l;
        }

        public void Save(string path)
        {
            var d = new Dictionary<string, object>
            {
                { "url", Url }, { "type", Type }, { "id", Id }, { "embed", Embed }, { "view", View }, { "direct", Direct },
                { "title", Title }, { "site", Site }, { "w", W }, { "h", H }, { "login", NeedLogin },
                { "thumb", Thumb == null ? "" : Convert.ToBase64String(Thumb) }
            };
            File.WriteAllText(path, Json.Serialize(d), new UTF8Encoding(false));
        }

        public Bitmap ThumbImage()
        {
            if (Thumb == null) return null;
            try { using (var ms = new MemoryStream(Thumb)) using (var img = Image.FromStream(ms)) return new Bitmap(img); }
            catch { return null; }
        }

        // 장면 안에서 열 주소
        public string PlayerUrl
        {
            get
            {
                switch (Type)
                {
                    case "drive": return "https://drive.google.com/file/d/" + Id + "/preview";
                    case "drivefolder": return "https://drive.google.com/embeddedfolderview?id=" + Id + "#grid";
                    case "vimeo": return Embed + (Embed.Contains("?") ? "&" : "?") + "autoplay=1";
                    case "video": return "https://" + WebParts.Host + "/media.html?k=v&u=" + Uri.EscapeDataString(View.Length > 0 ? View : Url);
                    case "image": return "https://" + WebParts.Host + "/media.html?k=i&u=" + Uri.EscapeDataString(View.Length > 0 ? View : Url);
                    default: return Url;
                }
            }
        }

        // 바로 받을 수 있는 주소 (없으면 사이트 안의 다운로드 단추를 씀)
        public string DownloadUrl
        {
            get
            {
                if (Type == "drive") return "https://drive.usercontent.google.com/download?id=" + Id + "&export=download&confirm=t";
                if (Type == "video" || Type == "image") return Direct.Length > 0 ? Direct : Url;
                return null;
            }
        }

        public string LoginUrl
        {
            get
            {
                if (Type == "drive" || Type == "drivefolder") return "https://accounts.google.com/ServiceLogin?continue=" + Uri.EscapeDataString("https://drive.google.com/");
                if (Type == "vimeo") return "https://vimeo.com/log_in";
                return Url;
            }
        }

        public bool ForwardWheel { get { return Type != "page" && Type != "drivefolder"; } }

        public string Label
        {
            get
            {
                switch (Type)
                {
                    case "drive": return "구글 드라이브";
                    case "drivefolder": return "드라이브 폴더";
                    case "vimeo": return "비메오";
                    case "video": return "영상 링크";
                    case "image": return "사진 링크";
                    default: return Site.Length > 0 ? Site : "사이트";
                }
            }
        }

        // 저장할 때 쓸 파일 이름 (모르면 null)
        public string GuessFileName()
        {
            string t = (Title ?? "").Trim();
            var bad = Path.GetInvalidFileNameChars();
            t = new string(t.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray());
            if (Type == "drive" && Path.HasExtension(t)) return t;
            string ext = "";
            try { ext = Path.GetExtension(new Uri(Url).AbsolutePath).ToLowerInvariant(); } catch { }
            if (t.Length == 0) t = "받은 파일";
            return Path.HasExtension(t) ? t : t + ext;
        }

        // ── 주소를 보고 어떤 링크인지 알아냄 (제목·썸네일은 받을 수 있으면) ──
        public static WebLink Detect(string url)
        {
            url = (url ?? "").Trim();
            if (!Regex.IsMatch(url, "^https?://", RegexOptions.IgnoreCase)) throw new Exception("인터넷 주소(https:// 로 시작)가 아니에요.\n" + url);
            Uri u;
            try { u = new Uri(url); } catch { throw new Exception("주소를 읽지 못했어요.\n" + url); }
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var w = new WebLink();
            w.Url = url;
            string host = u.Host.ToLowerInvariant();
            w.Site = host.StartsWith("www.") ? host.Substring(4) : host;
            Match m;

            // 구글 드라이브 파일
            m = Regex.Match(url, @"(?:drive|docs)\.google\.com/(?:file/d/|open\?(?:[^#]*&)?id=|uc\?(?:[^#]*&)?id=)([\w-]{20,})", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                w.Type = "drive"; w.Id = m.Groups[1].Value; w.Title = "구글 드라이브 파일";
                try
                {
                    string html = Net.Text("https://drive.google.com/file/d/" + w.Id + "/view");
                    var t = Regex.Match(html, @"<title>(.*?)\s*-\s*Google\s*(?:Drive|드라이브)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                    if (t.Success) w.Title = WebUtility.HtmlDecode(t.Groups[1].Value.Trim());
                    else w.NeedLogin = true;
                }
                catch { w.NeedLogin = true; }
                if (!w.NeedLogin) TryThumb(w, "https://drive.google.com/thumbnail?id=" + w.Id + "&sz=w1280");
                return w;
            }
            // 구글 드라이브 폴더
            m = Regex.Match(url, @"drive\.google\.com/drive/(?:u/\d+/)?folders/([\w-]{10,})", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                w.Type = "drivefolder"; w.Id = m.Groups[1].Value; w.Title = "구글 드라이브 폴더"; w.W = 16; w.H = 11;
                try
                {
                    string html = Net.Text("https://drive.google.com/embeddedfolderview?id=" + w.Id);
                    var t = Regex.Match(html, @"<title>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                    if (t.Success && t.Groups[1].Value.Trim().Length > 0) w.Title = WebUtility.HtmlDecode(t.Groups[1].Value.Trim());
                }
                catch { w.NeedLogin = true; }
                return w;
            }
            // 비메오
            m = Regex.Match(url, @"vimeo\.com/(?:video/|channels/[\w-]+/|groups/[\w-]+/videos/)?(\d+)(?:/([0-9a-f]{6,}))?", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                w.Type = "vimeo"; w.Id = m.Groups[1].Value; w.Title = "비메오 영상";
                w.Embed = "https://player.vimeo.com/video/" + w.Id + (m.Groups[2].Success ? "?h=" + m.Groups[2].Value : "");
                try
                {
                    var d = Json.Deserialize<Dictionary<string, object>>(Net.Text("https://vimeo.com/api/oembed.json?url=" + Uri.EscapeDataString(url)));
                    object o;
                    if (d.TryGetValue("title", out o) && o is string) w.Title = (string)o;
                    if (d.TryGetValue("width", out o) && d.ContainsKey("height")) { w.W = Convert.ToInt32(o); w.H = Convert.ToInt32(d["height"]); }
                    if (d.TryGetValue("html", out o) && o is string)
                    {
                        var src = Regex.Match((string)o, "src=\"(https://player\\.vimeo\\.com/video/[^\"]+)\"");
                        if (src.Success) w.Embed = WebUtility.HtmlDecode(src.Groups[1].Value);
                    }
                    if (d.TryGetValue("thumbnail_url", out o) && o is string) TryThumb(w, (string)o);
                }
                catch { }
                return w;
            }
            string ext = Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
            // 드롭박스: 보기 = raw=1, 받기 = dl=1
            if (host.EndsWith("dropbox.com") && (VideoExts.Contains(ext) || ImageExts.Contains(ext)))
            {
                w.View = SetQuery(url, "raw", "1", "dl");
                w.Direct = SetQuery(url, "dl", "1", "raw");
                w.Type = VideoExts.Contains(ext) ? "video" : "image";
                w.Title = Uri.UnescapeDataString(Path.GetFileName(u.AbsolutePath));
                if (w.Type == "image") TryImage(w, w.View);
                return w;
            }
            // 사진·영상 파일 주소
            string ct = "";
            if (!VideoExts.Contains(ext) && !ImageExts.Contains(ext)) ct = ContentType(url);
            if (VideoExts.Contains(ext) || ct.StartsWith("video/"))
            {
                w.Type = "video"; w.Title = Uri.UnescapeDataString(Path.GetFileName(u.AbsolutePath));
                if (w.Title.Length == 0) w.Title = "영상";
                return w;
            }
            if (ImageExts.Contains(ext) || ct.StartsWith("image/"))
            {
                w.Type = "image"; w.Title = Uri.UnescapeDataString(Path.GetFileName(u.AbsolutePath));
                TryImage(w, url);
                return w;
            }
            // 아무 사이트: 그 사이트를 장면 안에서 그대로 엶
            w.Type = "page"; w.W = 16; w.H = 10; w.Title = w.Site;
            try
            {
                string html = Net.Text(url);
                var t = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (t.Success && t.Groups[1].Value.Trim().Length > 0) w.Title = WebUtility.HtmlDecode(Regex.Replace(t.Groups[1].Value, @"\s+", " ").Trim());
                var og = Regex.Match(html, "<meta[^>]+property=[\"']og:image[\"'][^>]+content=[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase);
                if (og.Success) TryThumb(w, WebUtility.HtmlDecode(og.Groups[1].Value));
                w.W = 16; w.H = 10;
            }
            catch { }
            return w;
        }

        static string SetQuery(string url, string key, string val, string remove)
        {
            var parts = url.Split(new[] { '#' }, 2);
            string baseUrl = parts[0];
            string q = "";
            int qi = baseUrl.IndexOf('?');
            if (qi >= 0) { q = baseUrl.Substring(qi + 1); baseUrl = baseUrl.Substring(0, qi); }
            var kv = q.Split('&').Where(x => x.Length > 0 && !x.StartsWith(key + "=") && !x.StartsWith(remove + "=")).ToList();
            kv.Add(key + "=" + val);
            return baseUrl + "?" + string.Join("&", kv);
        }

        static string ContentType(string url)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "HEAD"; req.UserAgent = "Mozilla/5.0 ComicShelf"; req.Timeout = 10000;
                using (var res = (HttpWebResponse)req.GetResponse()) return (res.ContentType ?? "").ToLowerInvariant();
            }
            catch { return ""; }
        }

        // 썸네일 (가로 1280 이하 jpg 로 줄여서 저장)
        static void TryThumb(WebLink w, string url)
        {
            try
            {
                var b = Net.Bytes(url, 15 << 20);
                using (var ms = new MemoryStream(b)) using (var img = Image.FromStream(ms))
                {
                    if (w.Type != "page" && w.Type != "drivefolder" && w.Type != "vimeo") { w.W = img.Width; w.H = img.Height; }
                    w.Thumb = Shrunk(img);
                }
            }
            catch { }
        }

        static void TryImage(WebLink w, string url)
        {
            try
            {
                var b = Net.Bytes(url, 40 << 20);
                using (var ms = new MemoryStream(b)) using (var img = Image.FromStream(ms))
                {
                    w.W = img.Width; w.H = img.Height;
                    w.Thumb = Shrunk(img);
                }
            }
            catch { }
        }

        static byte[] Shrunk(Image img)
        {
            int tw = Math.Min(1280, img.Width), th = Math.Max(1, img.Height * tw / Math.Max(1, img.Width));
            using (var bmp = Pics.Scale(img, tw, th))
            using (var outMs = new MemoryStream())
            {
                bmp.Save(outMs, ImageFormat.Jpeg);
                return outMs.ToArray();
            }
        }
    }

    // ───────────────────────── 보기 창 (링크 장면에서 연 다른 페이지·로그인) ─────────────────────────
    class WebWindow : Form
    {
        WebView2 web;
        readonly string start;

        public WebWindow(string url, string title)
        {
            start = url;
            Text = title + " — 만화 보관함";
            BackColor = Color.Black;
            Size = new Size(1100, 800);
            StartPosition = FormStartPosition.CenterScreen;
            Init();
        }

        async void Init()
        {
            try
            {
                var e = await WebParts.Env();
                if (IsDisposed) return;
                web = new WebView2();
                web.Dock = DockStyle.Fill;
                web.DefaultBackgroundColor = Color.White;
                Controls.Add(web);
                await web.EnsureCoreWebView2Async(e);
                if (IsDisposed) return;
                var core = web.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs a) { a.Handled = true; core.Navigate(a.Uri); };
                core.DocumentTitleChanged += delegate { try { Text = core.DocumentTitle + " — 만화 보관함"; } catch { } };
                core.Navigate(start);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "창을 열지 못했어요.\n" + ex.Message, "만화 보관함");
                Close();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && web != null) { try { web.Dispose(); } catch { } web = null; }
            base.Dispose(disposing);
        }
    }

    // ───────────────────────── 넣을 때 한 번에 고르는 창 (설정이 '묻기'일 때만) ─────────────────────────
    class AddChoiceDialog : Form
    {
        readonly RadioButton copyR, linkR, ytPlayR, ytSaveR;
        readonly CheckBox shrinkC, rememberC;
        readonly ComboBox qual;

        public bool Link { get { return linkR != null && linkR.Checked; } }
        public bool Shrink { get { return shrinkC != null && shrinkC.Checked && shrinkC.Enabled; } }
        public bool YtSave { get { return ytSaveR != null && ytSaveR.Checked; } }
        public int YtQuality { get { return qual != null ? qual.SelectedIndex : 2; } }
        public bool Remember { get { return rememberC.Checked; } }

        static RadioButton Radio(Control parent, string text, string note, int y)
        {
            var r = new RadioButton();
            r.Text = text;
            r.Font = Theme.F(10.5f, FontStyle.Bold);
            r.AutoSize = true;
            r.Location = new Point(0, y);
            parent.Controls.Add(r);
            var n = new Label();
            n.Text = note;
            n.ForeColor = Theme.SubText;
            n.AutoSize = true;
            n.Location = new Point(20, y + 24);
            parent.Controls.Add(n);
            return r;
        }

        public AddChoiceDialog(int count, bool askLink, int videos, bool askYt)
        {
            Text = "어떻게 넣을까요?";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bar; ForeColor = Theme.Text; Font = Theme.F(10.5f);
            int y = 16;
            if (askLink)
            {
                var g = new Panel(); g.Location = new Point(20, y); g.Size = new Size(560, 110);
                Controls.Add(g);
                var h = new Label(); h.Text = (count > 1 ? count + "개를 " : "") + "어떻게 넣을까요?"; h.Font = Theme.F(11f, FontStyle.Bold); h.AutoSize = true; h.Location = new Point(0, 0);
                g.Controls.Add(h);
                copyR = Radio(g, "보관함에 복사하기", "원래 파일을 지우거나 옮겨도 남아요. 그만큼 용량을 써요.", 28);
                linkR = Radio(g, "연결만 하기 (복사 안 함)", "용량을 쓰지 않아요. 원래 파일이 있을 때(외장 하드면 꽂혀 있을 때)만 보여요.", 70);
                copyR.Checked = true;
                y += 118;
            }
            if (videos > 0)
            {
                shrinkC = new CheckBox();
                shrinkC.Text = "영상 " + videos + "개를 줄여서 넣기 (화질은 거의 그대로, 크기만 작게 · 시간이 조금 걸려요)";
                shrinkC.AutoSize = true;
                shrinkC.Location = new Point(20, y);
                Controls.Add(shrinkC);
                if (linkR != null) linkR.CheckedChanged += delegate { shrinkC.Enabled = !linkR.Checked; };
                y += 36;
            }
            if (askYt)
            {
                var g = new Panel(); g.Location = new Point(20, y); g.Size = new Size(560, 140);
                Controls.Add(g);
                var h = new Label(); h.Text = "유튜브 링크" + (count > 1 ? " " + count + "개" : "") + "를 어떻게 넣을까요?"; h.Font = Theme.F(11f, FontStyle.Bold); h.AutoSize = true; h.Location = new Point(0, 0);
                g.Controls.Add(h);
                ytPlayR = Radio(g, "유튜브로 보기", "장면 안에서 유튜브 재생기로 봐요. 인터넷이 있어야 하고, 광고는 유튜브 그대로예요.", 28);
                ytSaveR = Radio(g, "받아서 영상으로 넣기", "광고 없이, 인터넷 없이 봐요. 내가 올린 영상이나 허락된 영상에만 써 주세요.", 70);
                var ql = new Label(); ql.Text = "화질"; ql.AutoSize = true; ql.ForeColor = Theme.SubText; ql.Location = new Point(20, 116);
                g.Controls.Add(ql);
                qual = new ComboBox(); qual.DropDownStyle = ComboBoxStyle.DropDownList; qual.Location = new Point(64, 112); qual.Width = 150;
                qual.Items.AddRange(new object[] { "480p (작게)", "720p (보통)", "1080p (크게)" });
                qual.SelectedIndex = Math.Max(0, Math.Min(2, Edits.GetInt("유튜브화질", 2)));
                g.Controls.Add(qual);
                ytPlayR.Checked = true;
                ytSaveR.CheckedChanged += delegate { qual.Enabled = ytSaveR.Checked; };
                qual.Enabled = false;
                y += 148;
            }
            rememberC = new CheckBox();
            rememberC.Text = "이렇게 기억하고 다음부터 묻지 않기 (설정 → '넣기·저장'에서 바꿀 수 있어요)";
            rememberC.AutoSize = true;
            rememberC.ForeColor = Theme.SubText;
            rememberC.Location = new Point(20, y + 6);
            Controls.Add(rememberC);
            y += 44;
            var ok = Theme.MakeButton("넣기", true);
            ok.DialogResult = DialogResult.OK;
            var cancel = Theme.MakeButton("그만두기", false);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
            ClientSize = new Size(600, y + 56);
            Shown += delegate
            {
                cancel.Location = new Point(ClientSize.Width - 20 - cancel.Width, ClientSize.Height - 16 - cancel.Height);
                ok.Location = new Point(cancel.Left - 10 - ok.Width, cancel.Top);
                ok.Focus();
            };
        }
    }

    // ───────────────────────── 링크 넣기 창 ─────────────────────────
    class LinkAddDialog : Form
    {
        readonly TextBox box;

        public List<string> Urls
        {
            get
            {
                return box.Text.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();
            }
        }

        public LinkAddDialog()
        {
            Text = "링크 넣기";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bar; ForeColor = Theme.Text; Font = Theme.F(10.5f);
            ClientSize = new Size(640, 340);

            var head = new Label();
            head.Text = "넣을 링크 (한 줄에 하나씩, 여러 개 넣어도 돼요)";
            head.Font = Theme.F(11f, FontStyle.Bold);
            head.AutoSize = true;
            head.Location = new Point(18, 16);
            Controls.Add(head);

            box = new TextBox();
            box.Multiline = true;
            box.ScrollBars = ScrollBars.Vertical;
            box.Font = Theme.F(11f);
            box.Location = new Point(20, 46);
            box.Size = new Size(600, 110);
            box.AccessibleName = "링크";
            Controls.Add(box);
            try
            {
                string c = Clipboard.GetText().Trim();
                if (Regex.IsMatch(c, "^https?://", RegexOptions.IgnoreCase)) box.Text = c;
            }
            catch { }

            var note = new Label();
            note.ForeColor = Theme.SubText;
            note.Location = new Point(20, 166);
            note.Size = new Size(600, 110);
            note.Text =
                "되는 링크: 유튜브 · 구글 드라이브(파일·폴더) · 비메오 · 드롭박스 · 원드라이브 · 사진/영상 파일 주소 · 그 밖의 사이트\n\n" +
                "· 장면 안에서 인터넷으로 봐요. 원하는 건 장면을 오른쪽 클릭 → '다운로드'로 받아요.\n" +
                "· 나만 보기(비공개) 파일은 오른쪽 클릭 → '이 사이트에 로그인하기'로 한 번 로그인해요.";
            Controls.Add(note);

            var ok = Theme.MakeButton("넣기", true);
            ok.Click += delegate
            {
                if (Urls.Count == 0) { MessageBox.Show(this, "링크를 적어 주세요.", Text); return; }
                DialogResult = DialogResult.OK;
            };
            var cancel = Theme.MakeButton("그만두기", false);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(ok); Controls.Add(cancel);
            CancelButton = cancel;
            Shown += delegate
            {
                cancel.Location = new Point(ClientSize.Width - 20 - cancel.Width, ClientSize.Height - 18 - cancel.Height);
                ok.Location = new Point(cancel.Left - 10 - ok.Width, cancel.Top);
                box.Focus(); box.SelectAll();
            };
        }
    }
}
