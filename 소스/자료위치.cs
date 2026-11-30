// 만화 보관함 — 자료(만화) 저장 위치: 프로그램 옆 '자료' 폴더(처음) / 원드라이브 밖 / 외장 하드 등 아무 곳
// 프로그램 옆 '자료 위치.txt' 에 쓴 곳을 씀 (없으면 프로그램 옆 '자료')
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;

namespace ComicShelf
{
    static class DataPlace
    {
        static string ExeDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        public static string PointerFile { get { return Path.Combine(ExeDir, "자료 위치.txt"); } }
        public static string Default { get { return Path.Combine(ExeDir, "자료"); } }
        public static string OutsideOneDrive { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "만화 보관함 자료"); } }

        public static string Resolve()
        {
            try
            {
                if (File.Exists(PointerFile))
                {
                    string p = File.ReadAllText(PointerFile, Encoding.UTF8).Trim();
                    if (p.Length > 0 && Path.IsPathRooted(p)) return p;
                }
            }
            catch { }
            return Default;
        }

        public static bool IsDefault(string p) { return Same(p, Default); }

        static bool Same(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        static bool Inside(string child, string parent)
        {
            string c = Path.GetFullPath(child).TrimEnd('\\') + "\\", p = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
            return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        }

        // 원드라이브 폴더 안인지 (안이면 넣은 만화가 원드라이브 용량을 씀)
        public static bool InOneDrive(string p)
        {
            foreach (var v in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            {
                string od = Environment.GetEnvironmentVariable(v);
                if (!string.IsNullOrEmpty(od) && Inside(p, od)) return true;
            }
            return false;
        }

        public static string FreeText(string p)
        {
            try { var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(p))); return "빈 공간 " + Net.Size(d.AvailableFreeSpace); }
            catch { return ""; }
        }

        public static long SizeOf(string dir)
        {
            long s = 0;
            try { foreach (var f in Directory.EnumerateFiles(dir, "*", System.IO.SearchOption.AllDirectories)) { try { s += new FileInfo(f).Length; } catch { } } }
            catch { }
            return s;
        }

        static bool HasData(string dir)
        {
            return Directory.Exists(Path.Combine(dir, "만화")) || File.Exists(Path.Combine(dir, "설정.txt"));
        }

        static void WritePointer(string p)
        {
            File.WriteAllText(PointerFile, p, new UTF8Encoding(false));
        }

        // 켤 때: 고른 곳(외장 하드 등)이 없으면 물어봄. false = 끝내기
        public static bool CheckAtStart()
        {
            while (true)
            {
                string p = Resolve();
                if (IsDefault(p) || Directory.Exists(p)) { Store.Root = p; return true; }
                var r = MessageBox.Show("만화 자료 폴더를 찾을 수 없어요.\n\n" + p +
                    "\n\n외장 하드에 두었다면 꽂은 뒤 '다시 시도'를 눌러 주세요.\n'무시'를 누르면 프로그램 옆 처음 자리의 자료로 열어요. (고른 자리는 그대로 기억해요)\n'중단'을 누르면 끝내요.",
                    "만화 보관함", MessageBoxButtons.AbortRetryIgnore, MessageBoxIcon.Warning);
                if (r == DialogResult.Abort) return false;
                if (r == DialogResult.Ignore) { Store.Root = Default; return true; }
            }
        }

        // 자료를 다른 곳으로 옮김: 복사 → 확인 → 새 자리로 바꿈 → 예전 자리는 물어보고 휴지통으로 → 프로그램 다시 열기
        public static void MoveTo(IWin32Window owner, string target)
        {
            string from = Store.Root;
            if (Same(target, from)) { MessageBox.Show(owner, "지금 쓰는 자리와 같아요.", "자료 옮기기"); return; }
            if (Inside(target, from) || Inside(from, target))
            {
                MessageBox.Show(owner, "지금 자료 폴더 안(또는 그 위)으로는 옮길 수 없어요. 다른 곳을 골라 주세요.", "자료 옮기기");
                return;
            }
            if (Directory.Exists(target) && HasData(target))
            {
                var u = MessageBox.Show(owner, "고른 곳에 이미 만화 보관함 자료가 있어요.\n\n" + target +
                    "\n\n옮기지 않고 그 자료를 쓸까요? ('아니요'면 아무것도 하지 않아요)",
                    "자료 옮기기", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (u != DialogResult.Yes) return;
                if (IsDefault(target)) WritePointer(Default); else WritePointer(target);
                Restart(owner, "이제 이 자료를 써요:\n" + target);
                return;
            }
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                MessageBox.Show(owner, "고른 폴더가 비어 있지 않아요. 빈 폴더나 새 폴더를 골라 주세요.\n\n" + target, "자료 옮기기");
                return;
            }
            long size = SizeOf(from);
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(target)));
                if (!d.IsReady) { MessageBox.Show(owner, "그 드라이브를 쓸 수 없어요. (꽂혀 있나요?)", "자료 옮기기"); return; }
                if (d.AvailableFreeSpace < size + (200L << 20))
                {
                    MessageBox.Show(owner, "그곳에 빈 공간이 모자라요.\n자료 크기 " + Net.Size(size) + ", 빈 공간 " + Net.Size(d.AvailableFreeSpace), "자료 옮기기");
                    return;
                }
            }
            catch { }
            var ok = MessageBox.Show(owner, "만화 자료(" + Net.Size(size) + ")를 이곳으로 옮길까요?\n\n" + from + "\n→ " + target +
                "\n\n먼저 새 자리에 복사하고, 다 됐는지 확인한 뒤 바꿔요. 다 되면 프로그램을 다시 열어요.",
                "자료 옮기기", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ok != DialogResult.Yes) return;

            bool done = WorkForm.Run(owner, "자료 옮기기", delegate(Action<string, string> report) { CopyAll(from, target, size, report); }, Net.Cancel, "옮기기를 그만둘까요? (새 자리에 복사하던 것은 그대로 남아요)");
            if (!done) return;
            if (IsDefault(target)) WritePointer(Default); else WritePointer(target);

            var del = MessageBox.Show(owner, "다 옮겼어요. 이제 새 자리를 써요.\n\n예전 자리의 자료(" + Net.Size(size) + ")를 휴지통으로 보낼까요?\n" + from +
                (InOneDrive(from) ? "\n\n(원드라이브 안이라서, 보내면 원드라이브 용량이 비어요)" : "") +
                "\n\n'아니요'면 예전 자료를 그대로 둬요. (나중에 직접 지워도 돼요)",
                "자료 옮기기", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (del == DialogResult.Yes)
            {
                try { FileSystem.DeleteDirectory(from, UIOption.AllDialogs, RecycleOption.SendToRecycleBin); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { MessageBox.Show(owner, "예전 자료를 휴지통으로 보내지 못했어요. 그대로 있어요.\n" + ex.Message, "자료 옮기기"); }
            }
            Restart(owner, null);
        }

        static void Restart(IWin32Window owner, string msg)
        {
            if (msg != null) MessageBox.Show(owner, msg + "\n\n프로그램을 다시 열게요.", "자료 옮기기");
            Application.Restart();
            Environment.Exit(0);
        }

        static void CopyAll(string from, string to, long total, Action<string, string> report)
        {
            Net.CancelRequested = false;
            var files = Directory.EnumerateFiles(from, "*", System.IO.SearchOption.AllDirectories).ToList();
            long done = 0; int n = 0;
            var last = DateTime.MinValue;
            Directory.CreateDirectory(to);
            foreach (var d in Directory.EnumerateDirectories(from, "*", System.IO.SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, d.Substring(from.TrimEnd('\\').Length + 1)));
            var buf = new byte[1 << 20];
            foreach (var f in files)
            {
                string rel = f.Substring(from.TrimEnd('\\').Length + 1);
                string dst = Path.Combine(to, rel);
                using (var a = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var b = new FileStream(dst, FileMode.Create, FileAccess.Write))
                {
                    int k;
                    while ((k = a.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (Net.CancelRequested) throw new OperationCanceledException("그만뒀어요.");
                        b.Write(buf, 0, k); done += k;
                        if ((DateTime.Now - last).TotalMilliseconds > 300)
                        {
                            last = DateTime.Now;
                            report("복사하는 중 (" + (n + 1) + " / " + files.Count + "개)", (total > 0 ? Math.Min(100, done * 100 / total) : 0) + "%  (" + Net.Size(done) + " / " + Net.Size(total) + ")");
                        }
                    }
                }
                File.SetLastWriteTime(dst, File.GetLastWriteTime(f));
                n++;
            }
            // 확인: 파일 수와 크기가 같은지
            report("다 복사됐는지 확인하는 중", "");
            foreach (var f in files)
            {
                string dst = Path.Combine(to, f.Substring(from.TrimEnd('\\').Length + 1));
                if (!File.Exists(dst) || new FileInfo(dst).Length != new FileInfo(f).Length)
                    throw new Exception("복사한 파일이 원래와 달라서 멈췄어요. 예전 자리는 그대로 써요.\n" + dst);
            }
        }
    }
}
