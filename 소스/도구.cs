// 만화 보관함 — 오래 걸리는 일 창, 인터넷에서 파일 받기, 영상 줄이기(FFmpeg)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;

namespace ComicShelf
{
    // ───────────────────────── 오래 걸리는 일 창 (진행·그만두기) ─────────────────────────
    class WorkForm : Form
    {
        readonly Label step, detail;
        readonly ProgressBar bar;
        readonly Button cancel;
        bool finished;
        public Exception Error;

        public WorkForm(string title, Action<Action<string, string>> work, Action onCancel, string cancelQuestion)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bar; ForeColor = Theme.Text; Font = Theme.F(10.5f);
            ClientSize = new Size(560, 190);
            step = new Label(); step.Location = new Point(18, 18); step.Size = new Size(524, 26); step.Font = Theme.F(11f, FontStyle.Bold);
            detail = new Label(); detail.Location = new Point(18, 52); detail.Size = new Size(524, 44); detail.ForeColor = Theme.SubText;
            bar = new ProgressBar(); bar.Location = new Point(18, 102); bar.Size = new Size(524, 20); bar.Style = ProgressBarStyle.Marquee;
            cancel = Theme.MakeButton("그만두기", false);
            cancel.Location = new Point(560 - 18 - 120, 140);
            cancel.Enabled = onCancel != null;
            Controls.Add(step); Controls.Add(detail); Controls.Add(bar); Controls.Add(cancel);
            step.Text = "준비 중…";
            cancel.Click += delegate
            {
                if (MessageBox.Show(this, cancelQuestion, title, MessageBoxButtons.YesNo) == DialogResult.Yes)
                {
                    cancel.Enabled = false;
                    step.Text = "그만두는 중…";
                    onCancel();
                }
            };
            FormClosing += delegate(object s, FormClosingEventArgs e) { if (!finished) e.Cancel = true; };
            Shown += delegate
            {
                var t = new Thread(delegate()
                {
                    try
                    {
                        work(delegate(string a, string b)
                        {
                            try
                            {
                                BeginInvoke((MethodInvoker)delegate
                                {
                                    step.Text = a; detail.Text = b;
                                    // "37%" 로 시작하면 막대도 그만큼
                                    var m = Regex.Match(b ?? "", @"^(\d{1,3})%");
                                    if (m.Success) { bar.Style = ProgressBarStyle.Continuous; bar.Value = Math.Min(100, int.Parse(m.Groups[1].Value)); }
                                    else if (bar.Style != ProgressBarStyle.Marquee && !(b ?? "").Contains("%")) bar.Style = ProgressBarStyle.Marquee;
                                });
                            }
                            catch { }
                        });
                    }
                    catch (Exception ex) { Error = ex; }
                    try { BeginInvoke((MethodInvoker)delegate { finished = true; Close(); }); } catch { }
                });
                t.IsBackground = true;
                t.Start();
            };
        }

        // 일을 돌리고, 그만뒀으면 false, 오류면 알리고 false
        public static bool Run(IWin32Window owner, string title, Action<Action<string, string>> work, Action onCancel, string cancelQuestion)
        {
            using (var f = new WorkForm(title, work, onCancel, cancelQuestion))
            {
                f.ShowDialog(owner);
                if (f.Error is OperationCanceledException) return false;
                if (f.Error != null) { MessageBox.Show(owner, f.Error.Message, title); return false; }
                return true;
            }
        }
    }

    // ───────────────────────── 인터넷에서 파일 받기 ─────────────────────────
    static class Net
    {
        public static volatile bool CancelRequested;

        static void Check() { if (CancelRequested) throw new OperationCanceledException("그만뒀어요."); }

        public static string Text(string url)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 ComicShelf"; req.Timeout = 30000;
            using (var res = req.GetResponse()) using (var r = new StreamReader(res.GetResponseStream(), Encoding.UTF8)) return r.ReadToEnd();
        }

        public static byte[] Bytes(string url, int maxBytes)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 ComicShelf"; req.Timeout = 20000;
            using (var res = req.GetResponse())
            using (var s = res.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                var buf = new byte[65536]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    ms.Write(buf, 0, n);
                    if (ms.Length > maxBytes) throw new Exception("너무 커요.");
                }
                return ms.ToArray();
            }
        }

        // 파일 받기. 받은 파일 이름(서버가 알려 준 것, 없으면 null)을 돌려줌
        public static string Download(string url, string dest, string step, Action<string, string> report)
        {
            CancelRequested = false;
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 ComicShelf";
            req.Timeout = 60000;
            req.ReadWriteTimeout = 120000;
            req.AllowAutoRedirect = true;
            string name = null;
            try
            {
                using (var res = (HttpWebResponse)req.GetResponse())
                {
                    string ct = (res.ContentType ?? "").ToLowerInvariant();
                    if (ct.StartsWith("text/html"))
                        throw new Exception("파일이 아니라 웹 페이지가 와서 받지 못했어요.\n(로그인이 필요하거나, '링크가 있는 모든 사용자'에게 공유되지 않은 파일일 수 있어요)");
                    name = FileNameOf(res.Headers["Content-Disposition"]);
                    using (var s = res.GetResponseStream())
                    using (var f = File.Create(dest))
                    {
                        long total = res.ContentLength, got = 0;
                        var buf = new byte[81920];
                        int n; var last = DateTime.MinValue;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            Check();
                            f.Write(buf, 0, n); got += n;
                            if ((DateTime.Now - last).TotalMilliseconds > 300)
                            {
                                last = DateTime.Now;
                                report(step, total > 0 ? (got * 100 / total) + "%  (" + Size(got) + " / " + Size(total) + ")" : Size(got));
                            }
                        }
                    }
                }
            }
            catch (WebException ex)
            {
                try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                var hr = ex.Response as HttpWebResponse;
                if (hr != null && ((int)hr.StatusCode == 401 || (int)hr.StatusCode == 403))
                    throw new Exception("받을 권한이 없어요. 파일이 '링크가 있는 모든 사용자'에게 공유돼 있는지 확인해 주세요.");
                if (hr != null && (int)hr.StatusCode == 404) throw new Exception("파일을 찾지 못했어요. (지워졌거나 주소가 바뀌었어요)");
                throw new Exception("인터넷에서 받지 못했어요. 연결을 확인하고 다시 해 보세요.\n(" + ex.Message + ")");
            }
            catch
            {
                try { if (File.Exists(dest)) File.Delete(dest); } catch { }   // 받다 만 임시 파일
                throw;
            }
            return name;
        }

        static string FileNameOf(string cd)
        {
            if (string.IsNullOrEmpty(cd)) return null;
            var m = Regex.Match(cd, @"filename\*\s*=\s*UTF-8''([^;]+)", RegexOptions.IgnoreCase);
            if (m.Success) { try { return Uri.UnescapeDataString(m.Groups[1].Value.Trim('"')); } catch { } }
            m = Regex.Match(cd, "filename\\s*=\\s*\"?([^\";]+)\"?", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        public static string Size(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.0") + "GB";
            if (b >= 1L << 20) return (b >> 20) + "MB";
            return Math.Max(1, b >> 10) + "KB";
        }

        public static void Cancel() { CancelRequested = true; }
    }

    // ───────────────────────── 영상 줄이기 (FFmpeg) ─────────────────────────
    // 영상을 더 효율 좋은 방식(HEVC 또는 H.264)으로 다시 저장. 길이·소리·자막·크기(해상도)는 그대로.
    static class Ff
    {
        public const string SizeText = "FFmpeg 받기 약 114MB, 설치 뒤 약 200MB";
        static string Common { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ComicShelf"); } }
        public static string Dir { get { return Path.Combine(Common, "ffmpeg"); } }

        // 이미 받아 둔 FFmpeg 가 있으면 같이 씀 (유튜브 받기 도구 폴더)
        static string Pick(string name)
        {
            string a = Path.Combine(Dir, name);
            if (File.Exists(a)) return a;
            string b = Path.Combine(Common, "yt", name);
            return File.Exists(b) ? b : a;
        }
        public static string Exe { get { return Pick("ffmpeg.exe"); } }
        public static string Probe { get { return Pick("ffprobe.exe"); } }
        public static bool Installed { get { return File.Exists(Exe) && File.Exists(Probe); } }
        public static bool OwnInstalled { get { return File.Exists(Path.Combine(Dir, "ffmpeg.exe")); } }
        public static bool Shared { get { return Installed && !OwnInstalled; } }

        static volatile bool cancel;
        static Process current;

        public static void Cancel()
        {
            cancel = true;
            Net.Cancel();
            try { var p = current; if (p != null && !p.HasExited) p.Kill(); } catch { }
        }

        static void Check() { if (cancel) throw new OperationCanceledException("그만뒀어요."); }

        // ── 받기 (뒤쪽 스레드에서) ──
        public static void Install(Action<string, string> report)
        {
            cancel = false;
            Directory.CreateDirectory(Dir);
            string tmp = Path.Combine(Dir, "받는중");
            Directory.CreateDirectory(tmp);
            try
            {
                string fz = Path.Combine(tmp, "ffmpeg.zip");
                Net.Download("https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip", fz, "FFmpeg 받는 중", report);
                Check();
                report("받은 파일 확인하는 중", "");
                string want = Regex.Match(Net.Text("https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip.sha256"), "[0-9a-fA-F]{64}").Value.ToLowerInvariant();
                if (want.Length != 64) throw new Exception("받은 파일을 확인할 정보를 찾지 못했어요. 조금 뒤에 다시 받아 보세요.");
                string got;
                using (var sha = SHA256.Create()) using (var f = File.OpenRead(fz))
                    got = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (got != want) throw new Exception("받은 파일이 공식 파일과 달라서 쓰지 않았어요. 다시 받아 보세요.");
                report("FFmpeg 푸는 중", "");
                using (var z = ZipFile.OpenRead(fz))
                {
                    foreach (var name in new[] { "ffmpeg.exe", "ffprobe.exe" })
                    {
                        var e = z.Entries.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                        if (e == null) throw new Exception("받은 꾸러미에 " + name + " 이(가) 없어요.");
                        e.ExtractToFile(Path.Combine(Dir, name), true);
                    }
                }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }   // 받는 데 쓴 임시 파일
            encoders.Clear();
            report("다 됐어요", "");
        }

        public static void Remove()
        {
            if (Directory.Exists(Dir)) FileSystem.DeleteDirectory(Dir, UIOption.AllDialogs, RecycleOption.SendToRecycleBin);
        }

        public static bool EnsureInstalled(IWin32Window owner)
        {
            if (Installed) return true;
            var r = MessageBox.Show(owner,
                "영상을 줄이려면 영상 도구 'FFmpeg'를 한 번 받아야 해요.\n\n" + SizeText + "\n저장 위치: " + Dir +
                "\n\nFFmpeg 는 영상을 다시 저장하는 무료 공개 프로그램이에요. 받은 뒤 공식 파일이 맞는지 확인하고 써요.\n\n지금 받을까요?",
                "영상 도구 받기", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return false;
            WorkForm.Run(owner, "영상 도구 받기", Install, Cancel, "받기를 그만둘까요?");
            return Installed;
        }

        // ── 다른 프로그램 돌리기 ──
        static int Run(string exe, string args, Action<string> line, int timeoutMs, out string all)
        {
            var psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false; psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8; psi.StandardErrorEncoding = Encoding.UTF8;
            var sb = new StringBuilder();
            using (var p = Process.Start(psi))
            {
                current = p;
                Action<StreamReader> pump = delegate(StreamReader r)
                {
                    string l;
                    while ((l = r.ReadLine()) != null)
                    {
                        lock (sb) { if (sb.Length < 200000) sb.AppendLine(l); }
                        if (line != null) line(l);
                    }
                };
                var t1 = new Thread(delegate() { pump(p.StandardOutput); });
                var t2 = new Thread(delegate() { pump(p.StandardError); });
                t1.IsBackground = t2.IsBackground = true;
                t1.Start(); t2.Start();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                t1.Join(5000); t2.Join(5000);
                current = null;
                all = sb.ToString();
                return p.HasExited ? p.ExitCode : -1;
            }
        }

        static string Q(string s) { return "\"" + s.Replace("\"", "") + "\""; }

        public class Info
        {
            public double Duration;
            public int Videos, Audios, Subs, Attach;
            public List<string> AudioCodecs = new List<string>();
            public string VideoCodec = "";
        }

        public static Info ProbeFile(string file)
        {
            string all;
            int code = Run(Probe, "-v error -show_entries format=duration:stream=codec_type,codec_name -of json " + Q(file), null, 60000, out all);
            if (code != 0) throw new Exception("영상을 읽지 못했어요. 망가졌거나 FFmpeg 가 모르는 영상이에요.");
            var js = new System.Web.Script.Serialization.JavaScriptSerializer();
            var d = js.Deserialize<Dictionary<string, object>>(all);
            var info = new Info();
            object o;
            if (d.TryGetValue("format", out o) && o is Dictionary<string, object>)
            {
                object du;
                if (((Dictionary<string, object>)o).TryGetValue("duration", out du))
                    double.TryParse(Convert.ToString(du, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out info.Duration);
            }
            if (d.TryGetValue("streams", out o) && o is System.Collections.ArrayList)
            {
                foreach (var so in (System.Collections.ArrayList)o)
                {
                    var s = so as Dictionary<string, object>;
                    if (s == null) continue;
                    string type = s.ContainsKey("codec_type") ? Convert.ToString(s["codec_type"]) : "";
                    string name = s.ContainsKey("codec_name") ? Convert.ToString(s["codec_name"]) : "";
                    if (type == "video" && name != "mjpeg" && name != "png") { if (info.Videos == 0) info.VideoCodec = name; info.Videos++; }
                    else if (type == "audio") { info.Audios++; info.AudioCodecs.Add(name); }
                    else if (type == "subtitle") info.Subs++;
                    else if (type == "attachment") info.Attach++;
                }
            }
            return info;
        }

        // 이 컴퓨터에서 쓸 수 있는 압축기 (그래픽 카드가 있으면 그것으로 빠르게)
        static readonly Dictionary<bool, string> encoders = new Dictionary<bool, string>();
        static string Encoder(bool hevc)
        {
            string e;
            if (encoders.TryGetValue(hevc, out e)) return e;
            string[] list = hevc ? new[] { "hevc_nvenc", "hevc_qsv", "hevc_amf", "libx265" } : new[] { "h264_nvenc", "h264_qsv", "h264_amf", "libx264" };
            foreach (var c in list)
            {
                string all;
                string fmt = c.EndsWith("_qsv") ? "nv12" : "yuv420p";
                if (Run(Exe, "-hide_banner -loglevel error -f lavfi -i color=c=black:s=640x360:d=0.2 -pix_fmt " + fmt + " -c:v " + c + " -f null -", null, 30000, out all) == 0) { e = c; break; }
            }
            if (e == null) e = hevc ? "libx265" : "libx264";
            encoders[hevc] = e;
            return e;
        }

        public static string EncoderName(bool hevc)
        {
            string e = Encoder(hevc);
            if (e.EndsWith("_nvenc")) return "엔비디아 그래픽 카드 (빠름)";
            if (e.EndsWith("_qsv")) return "인텔 그래픽 (빠름)";
            if (e.EndsWith("_amf")) return "AMD 그래픽 카드 (빠름)";
            return "CPU (느림)";
        }

        static string VideoArgs(string enc, bool mp4)
        {
            switch (enc)
            {
                case "hevc_nvenc": return "-c:v hevc_nvenc -preset p6 -tune hq -rc vbr -cq 25 -b:v 0 -pix_fmt yuv420p" + (mp4 ? " -tag:v hvc1" : "");
                case "h264_nvenc": return "-c:v h264_nvenc -preset p6 -tune hq -rc vbr -cq 22 -b:v 0 -pix_fmt yuv420p";
                case "hevc_qsv": return "-c:v hevc_qsv -preset slower -global_quality 24 -pix_fmt nv12" + (mp4 ? " -tag:v hvc1" : "");
                case "h264_qsv": return "-c:v h264_qsv -preset slower -global_quality 22 -pix_fmt nv12";
                case "hevc_amf": return "-c:v hevc_amf -quality quality -rc cqp -qp_i 23 -qp_p 25 -pix_fmt yuv420p" + (mp4 ? " -tag:v hvc1" : "");
                case "h264_amf": return "-c:v h264_amf -quality quality -rc cqp -qp_i 21 -qp_p 23 -pix_fmt yuv420p";
                case "libx265": return "-c:v libx265 -crf 23 -preset medium -x265-params log-level=error -pix_fmt yuv420p" + (mp4 ? " -tag:v hvc1" : "");
                default: return "-c:v libx264 -crf 20 -preset medium -pix_fmt yuv420p";
            }
        }

        public class Result
        {
            public string File;        // 줄인 파일 (임시 폴더). 줄일 보람이 없으면 null
            public long Before, After;
            public string Note = "";
        }

        // 줄여서 임시 폴더에 만든 파일을 돌려줌 (다 쓰면 그 폴더를 지울 것)
        public static Result Shrink(string src, bool hevc, Action<string, string> report)
        {
            cancel = false;
            if (!Installed) throw new Exception("영상 도구(FFmpeg)가 없어요.");
            var res = new Result();
            res.Before = new FileInfo(src).Length;
            report("영상을 살펴보는 중", "");
            var info = ProbeFile(src);
            if (info.Videos == 0) throw new Exception("이 파일에는 영상이 없어요.");
            Check();
            string enc = Encoder(hevc);
            Check();
            string ext = Path.GetExtension(src).ToLowerInvariant();
            bool mkv = ext == ".mkv" || info.Subs > 0 || info.Attach > 0;   // 자막·글꼴이 든 영상은 mkv 로 (자막 그대로)
            string outDir = Path.Combine(Path.GetTempPath(), "만화보관함_줄이기_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outDir);
            string dst = Path.Combine(outDir, "영상" + (mkv ? ".mkv" : ".mp4"));
            bool audioCopy = mkv || info.AudioCodecs.All(c => c == "aac" || c == "mp3");
            var a = new StringBuilder("-hide_banner -y -nostats -progress pipe:1 -i " + Q(src));
            a.Append(" -map 0:v:0 -map 0:a?");
            if (mkv) a.Append(" -map 0:s? -map 0:t? -c:s copy -c:t copy");
            a.Append(" " + VideoArgs(enc, !mkv));
            a.Append(audioCopy ? " -c:a copy" : " -c:a aac -b:a 192k");
            a.Append(" -map_metadata 0");
            if (!mkv) a.Append(" -movflags +faststart");
            a.Append(" " + Q(dst));
            double dur = info.Duration;
            var started = DateTime.Now;
            string all;
            int code = Run(Exe, a.ToString(), delegate(string l)
            {
                if (!l.StartsWith("out_time_us=") && !l.StartsWith("out_time_ms=")) return;
                long us;
                if (!long.TryParse(l.Substring(l.IndexOf('=') + 1), out us) || dur <= 0) return;
                double done = us / 1e6, frac = Math.Max(0, Math.Min(1, done / dur));
                string left = "";
                double spent = (DateTime.Now - started).TotalSeconds;
                if (frac > 0.02) { double rest = spent / frac - spent; left = ", 남은 시간 약 " + (rest >= 90 ? (int)Math.Round(rest / 60) + "분" : Math.Max(1, (int)rest) + "초"); }
                report("영상 줄이는 중 — " + EncoderName(hevc), (int)(frac * 100) + "%" + left);
            }, 24 * 3600 * 1000, out all);
            Check();
            if (code != 0 || !File.Exists(dst))
            {
                try { Directory.Delete(outDir, true); } catch { }   // 실패한 임시 파일
                string tail = all.Length > 600 ? all.Substring(all.Length - 600) : all;
                throw new Exception("영상을 줄이지 못했어요. 원래 영상은 그대로예요.\n\n(FFmpeg: " + tail.Trim().Split('\n').LastOrDefault() + ")");
            }
            // 다 담겼는지 확인: 길이와 영상·소리 수
            report("다 담겼는지 확인하는 중", "");
            var after = ProbeFile(dst);
            res.After = new FileInfo(dst).Length;
            if (after.Videos < 1 || after.Audios != info.Audios || (dur > 0 && Math.Abs(after.Duration - dur) > Math.Max(1.5, dur * 0.01)))
            {
                try { Directory.Delete(outDir, true); } catch { }
                throw new Exception("줄인 영상이 원래 영상과 길이(또는 소리)가 달라서 쓰지 않았어요. 원래 영상은 그대로예요.");
            }
            if (res.After > res.Before * 0.9)
            {
                try { Directory.Delete(outDir, true); } catch { }
                res.Note = "이 영상은 이미 작게 저장돼 있어서 거의 안 줄어요. (" + Net.Size(res.Before) + " → " + Net.Size(res.After) + ")\n원래 영상을 그대로 둘게요.";
                return res;
            }
            res.File = dst;
            res.Note = Net.Size(res.Before) + " → " + Net.Size(res.After) + "  (" + (100 - res.After * 100 / Math.Max(1, res.Before)) + "% 줄었어요)";
            return res;
        }
    }
}
