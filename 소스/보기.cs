// 만화 보관함 — 3. 보기 화면 (웹툰처럼 내려 보기·영상·음악)
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ComicShelf
{
    class ViewerPage : Panel
    {
        static bool sideOpen;              // 오른쪽 회차 목록을 열어 둘지 (프로그램을 켜 둔 동안 기억)
        static bool musicWanted = true;    // 음악을 켜 둘지 (프로그램을 켜 둔 동안 기억)

        readonly MainForm main;
        readonly Comic comic;
        readonly int ep;
        readonly List<int> eps;
        readonly StripView view;
        readonly Panel side;
        readonly Button musicBtn;
        readonly Slider musicVol;
        readonly Label zoomLabel;
        TopBar topBar;
        bool wasFull;
        EpLayout lay;
        Control editBar;
        Button orderBtn, spaceBtn, editBtn;
        Label editHint;
        dynamic music;
        bool musicOn;

        public ViewerPage(MainForm main, Comic comic, int ep)
        {
            this.main = main;
            this.comic = comic;
            this.ep = ep;
            BackColor = Theme.ViewBack;
            eps = Store.Episodes(comic);
            try { Store.MarkViewed(comic, ep); } catch { }

            view = new StripView();
            view.Dock = DockStyle.Fill;
            view.EndText = "— " + ep + "화 끝 —";
            view.DeleteRequested += DeleteItem;
            view.EditRequested += EditItem;
            view.GoogleImageRequested += GoogleImage;
            view.ReplaceRequested += ReplaceWithTranslated;
            view.ItemAction += OnItemAction;
            lay = EpLayout.Load(Store.EpisodeDir(comic, ep));
            view.EpisodeLayout = lay;
            view.OrderChanged += delegate(List<string> list)
            {
                SaveLayout(list);
                view.SetItems(Store.EpisodeItems(comic, ep));
            };
            view.LayoutChanged += delegate { SaveLayout(view.Paths); };
            view.ZoomChanged += delegate { zoomLabel.Text = "보기 " + (int)Math.Round(view.Zoom * 100) + "%"; };
            int idx = eps.IndexOf(ep);
            view.PrevButton.Enabled = idx > 0;
            view.NextButton.Enabled = idx >= 0 && idx < eps.Count - 1;
            view.PrevButton.Click += delegate { if (idx > 0) main.ShowViewer(comic, eps[idx - 1]); };
            view.NextButton.Click += delegate { if (idx >= 0 && idx < eps.Count - 1) main.ShowViewer(comic, eps[idx + 1]); };
            view.ListButton.Click += delegate { ToggleSide(); };
            view.VideoFullChanged += delegate(bool on)
            {
                if (on)
                {
                    wasFull = main.IsFullScreen;
                    topBar.Visible = false;
                    side.Visible = false;
                    if (!wasFull) main.ToggleFullScreen();
                }
                else
                {
                    topBar.Visible = true;
                    side.Visible = sideOpen;
                    if (!wasFull && main.IsFullScreen) main.ToggleFullScreen();
                }
            };

            side = BuildSide();
            side.Visible = sideOpen;
            Controls.Add(view);
            Controls.Add(side);

            var bar = new TopBar();
            topBar = bar;
            var back = Theme.MakeButton("←  회차 목록", false);
            back.Click += delegate { main.ShowEpisodes(comic); };
            bar.LeftArea.Controls.Add(back);
            bar.AddTitle(comic.Title + "  ·  " + ep + "화");
            // 가운데: 1화 2화 3화 … (휠로 옆으로 넘김, 누르면 그 화로)
            var strip = new EpisodeStrip(eps, ep);
            strip.Dock = DockStyle.Fill;
            strip.Picked += delegate(int n) { if (n != ep) main.ShowViewer(comic, n); };
            bar.Center.Controls.Add(strip);

            zoomLabel = new Label();
            zoomLabel.AutoSize = true;
            zoomLabel.ForeColor = Theme.SubText;
            zoomLabel.Font = Theme.F(10.5f);
            zoomLabel.Text = "보기 100%";
            zoomLabel.Margin = new Padding(0, 10, 6, 0);
            var resetBtn = Theme.MakeButton("원래 크기·위치", false);
            resetBtn.Margin = new Padding(0, 0, 8, 0);
            new ToolTip().SetToolTip(resetBtn, "100% 크기로, 가운데로 돌려요\n(Ctrl+휠: 확대·축소, 왼쪽 클릭으로 끌기: 옮기기)");
            resetBtn.Click += delegate { view.ResetView(); view.Focus(); };

            musicBtn = Theme.MakeButton("♪  음악 끄기", false);
            musicBtn.AccessibleName = "음악";
            musicBtn.Visible = false;
            musicBtn.Margin = new Padding(0, 0, 4, 0);
            musicBtn.Click += delegate { ToggleMusic(); view.Focus(); };
            var mm = new ContextMenuStrip();
            mm.Font = Theme.F(10.5f);
            mm.Items.Add("이 화의 음악 빼기 (휴지통으로)", null, delegate { RemoveMusic(); });
            musicBtn.ContextMenuStrip = mm;
            musicVol = new Slider();
            musicVol.Width = 90;
            musicVol.Height = 24;
            musicVol.BackColor = Theme.Bar;
            musicVol.Margin = new Padding(0, 8, 10, 0);
            musicVol.Visible = false;
            musicVol.AccessibleName = "음악 소리 크기";
            new ToolTip().SetToolTip(musicVol, "음악 소리 크기");
            musicVol.SetValue(Edits.GetInt("음악소리", 60) / 100.0);
            musicVol.Changed += delegate
            {
                try { if (music != null) music.settings.volume = (int)Math.Round(musicVol.Value * 100); } catch { }
            };
            musicVol.Released += delegate { Edits.Set("음악소리", ((int)Math.Round(musicVol.Value * 100)).ToString()); };

            editBtn = Theme.MakeButton("✎  편집", false);
            editBtn.Margin = new Padding(0, 0, 8, 0);
            new ToolTip().SetToolTip(editBtn, "그림 순서 바꾸기, 그림 사이 빈 공간, 만화 칸 테두리, 바탕색");
            editBtn.Click += delegate { ShowEdit(!editBar.Visible); };
            var add = Theme.MakeButton("+  넣기", true);
            add.AccessibleName = "넣기";
            var addMenu = new ContextMenuStrip();
            addMenu.Font = Theme.F(11f);
            addMenu.Items.Add("파일 넣기 (그림·영상·음악)…", null, delegate { AddItem(); });
            addMenu.Items.Add("폴더 넣기 (누르면 그 폴더가 열리는 장면)…", null, delegate { AddFolder(); });
            addMenu.Items.Add("링크 넣기 (유튜브·구글 드라이브·사이트 등)…", null, delegate { AddWebLinks(); });
            addMenu.Items.Add(new ToolStripSeparator());
            addMenu.Items.Add("새 캔버스 만들기 (빈 그림)", null, delegate { NewCanvas(); });
            add.Click += delegate { addMenu.Show(add, new Point(0, add.Height)); };
            bar.RightArea.Controls.Add(zoomLabel);
            bar.RightArea.Controls.Add(resetBtn);
            bar.RightArea.Controls.Add(musicBtn);
            bar.RightArea.Controls.Add(musicVol);
            bar.RightArea.Controls.Add(editBtn);
            bar.RightArea.Controls.Add(add);
            editBar = BuildEditBar();
            editBar.Visible = false;
            Controls.Add(editBar);
            Controls.Add(bar);

            UpdateListButton();
            view.SetItems(Store.EpisodeItems(comic, ep));
            StartMusic();
            Disposed += delegate { StopMusic(); };
        }

        public void FocusView() { view.Focus(); }

        // ── 편집 줄 ──
        void SaveLayout(IList<string> paths)
        {
            try { lay.Save(Store.EpisodeDir(comic, ep), paths); }
            catch (Exception ex) { MessageBox.Show(FindForm(), "배치를 저장하지 못했어요.\n" + ex.Message, "편집"); }
        }

        void ShowEdit(bool on)
        {
            editBar.Visible = on;
            editBtn.BackColor = on ? Theme.Accent : Theme.Card;
            editBtn.ForeColor = on ? Color.FromArgb(30, 20, 10) : Theme.Text;
            SetEditMode(on ? StripView.EditMode.Order : StripView.EditMode.None);
            view.Focus();
        }

        void SetEditMode(StripView.EditMode m)
        {
            view.Mode = m;
            foreach (var b in new[] { orderBtn, spaceBtn })
            {
                bool act = (b == orderBtn && m == StripView.EditMode.Order) || (b == spaceBtn && m == StripView.EditMode.Space);
                b.BackColor = act ? Theme.Accent : Theme.Card;
                b.ForeColor = act ? Color.FromArgb(30, 20, 10) : Theme.Text;
            }
            editHint.Text = m == StripView.EditMode.Order ? "그림을 끌어서 놓을 자리(주황 줄)에 놓으면 순서가 바뀌어요."
                          : m == StripView.EditMode.Space ? "그림을 아래로 끌면 그 위에 빈 공간이 생겨요. 위로 끌면 줄어요."
                          : "";
        }

        Control BuildEditBar()
        {
            var p = new FlowLayoutPanel();
            p.Dock = DockStyle.Top;
            p.AutoSize = true;
            p.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            p.WrapContents = true;
            p.BackColor = Color.FromArgb(40, 42, 50);
            p.Padding = new Padding(12, 8, 12, 6);
            Func<string, Label> lbl = delegate(string s)
            {
                var l = new Label(); l.Text = s; l.AutoSize = true; l.ForeColor = Theme.SubText; l.Font = Theme.F(10.5f);
                l.Margin = new Padding(14, 9, 4, 0); return l;
            };
            Func<int, int, int, int, NumericUpDown> num = delegate(int min, int max, int val, int inc)
            {
                var n = new NumericUpDown(); n.Minimum = min; n.Maximum = max; n.Value = Math.Max(min, Math.Min(max, val)); n.Increment = inc;
                n.Width = 70; n.Font = Theme.F(11f); n.Margin = new Padding(0, 5, 0, 0); n.BackColor = Theme.Card; n.ForeColor = Theme.Text; return n;
            };

            orderBtn = Theme.MakeButton("↕  순서 바꾸기", false);
            spaceBtn = Theme.MakeButton("⇕  빈 공간 만들기", false);
            orderBtn.Margin = spaceBtn.Margin = new Padding(0, 0, 6, 0);
            orderBtn.Click += delegate { SetEditMode(StripView.EditMode.Order); view.Focus(); };
            spaceBtn.Click += delegate { SetEditMode(StripView.EditMode.Space); view.Focus(); };
            p.Controls.Add(orderBtn); p.Controls.Add(spaceBtn);

            p.Controls.Add(lbl("모든 그림 사이 간격"));
            var gap = num(0, 1000, lay.Gap, 10);
            gap.AccessibleName = "모든 그림 사이 간격";
            gap.ValueChanged += delegate { lay.Gap = (int)gap.Value; view.RefreshLayout(); SaveLayout(view.Paths); };
            p.Controls.Add(gap);

            p.Controls.Add(lbl("칸 테두리 두께"));
            var bor = num(0, 40, lay.Border, 1);
            bor.AccessibleName = "칸 테두리 두께";
            bor.ValueChanged += delegate { lay.Border = (int)bor.Value; view.RefreshLayout(); SaveLayout(view.Paths); };
            p.Controls.Add(bor);
            var sw = new Panel(); sw.Size = new Size(26, 26); sw.Margin = new Padding(6, 6, 0, 0); sw.BackColor = lay.BorderColor; sw.BorderStyle = BorderStyle.FixedSingle;
            var colBtn = Theme.MakeButton("테두리 색", false);
            colBtn.Margin = new Padding(4, 0, 0, 0);
            EventHandler pick = delegate
            {
                using (var cd = new ColorDialog())
                {
                    cd.Color = lay.BorderColor; cd.FullOpen = true;
                    if (cd.ShowDialog(FindForm()) != DialogResult.OK) return;
                    lay.BorderColor = cd.Color; sw.BackColor = cd.Color;
                    if (lay.Border == 0) bor.Value = 3;   // 색을 골랐으면 보이게
                    view.RefreshLayout(); SaveLayout(view.Paths);
                }
            };
            colBtn.Click += pick; sw.Click += pick;
            p.Controls.Add(sw); p.Controls.Add(colBtn);

            p.Controls.Add(lbl("바탕"));
            var back = new ComboBox();
            back.DropDownStyle = ComboBoxStyle.DropDownList;
            back.Items.AddRange(new object[] { "그대로 (어둡게)", "흰 종이", "검은 종이" });
            back.SelectedIndex = lay.Back;
            back.Width = 140; back.Font = Theme.F(10.5f); back.Margin = new Padding(0, 6, 0, 0);
            back.AccessibleName = "바탕";
            back.SelectedIndexChanged += delegate { lay.Back = back.SelectedIndex; view.RefreshLayout(); SaveLayout(view.Paths); };
            p.Controls.Add(back);

            var clear = Theme.MakeButton("직접 만든 빈 공간 모두 없애기", false);
            clear.Margin = new Padding(14, 0, 6, 0);
            clear.Click += delegate
            {
                if (lay.Extra.Count == 0) return;
                if (MessageBox.Show(FindForm(), "이 화에서 직접 만든 빈 공간을 모두 없앨까요?", "편집", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                lay.Extra.Clear(); view.RefreshLayout(); SaveLayout(view.Paths);
            };
            p.Controls.Add(clear);
            var done = Theme.MakeButton("다 했어요", true);
            done.Click += delegate { ShowEdit(false); };
            p.Controls.Add(done);

            editHint = lbl("");
            editHint.ForeColor = Theme.Accent;
            p.SetFlowBreak(done, true);
            editHint.Margin = new Padding(2, 6, 0, 2);
            p.Controls.Add(editHint);
            return p;
        }

        Panel BuildSide()
        {
            var p = new Panel();
            p.Dock = DockStyle.Right;
            p.Width = 220;
            p.BackColor = Theme.Bar;
            var head = new Label();
            head.Text = "회차 목록";
            head.Dock = DockStyle.Top;
            head.Height = 46;
            head.Font = Theme.F(12f, FontStyle.Bold);
            head.ForeColor = Theme.Text;
            head.Padding = new Padding(14, 12, 8, 0);
            var list = new FlowLayoutPanel();
            list.Dock = DockStyle.Fill;
            list.FlowDirection = FlowDirection.TopDown;
            list.WrapContents = false;
            list.AutoScroll = true;
            list.Padding = new Padding(10, 2, 6, 10);
            list.BackColor = Theme.Bar;
            Button cur = null;
            foreach (int n in eps)
            {
                var b = Theme.MakeButton(n + "화", n == ep);
                b.AutoSize = false;
                b.Size = new Size(176, 40);
                b.TextAlign = ContentAlignment.MiddleLeft;
                b.Margin = new Padding(0, 0, 0, 6);
                int k = n;
                b.Click += delegate { if (k != ep) main.ShowViewer(comic, k); };
                list.Controls.Add(b);
                if (n == ep) cur = b;
            }
            var close = Theme.MakeButton("목록 닫기", false);
            close.AutoSize = false;
            close.Dock = DockStyle.Bottom;
            close.Height = 46;
            close.Click += delegate { ToggleSide(); };
            p.Controls.Add(list);
            p.Controls.Add(head);
            p.Controls.Add(close);
            if (cur != null) p.VisibleChanged += delegate { if (p.Visible) list.ScrollControlIntoView(cur); };
            return p;
        }

        void ToggleSide()
        {
            sideOpen = !sideOpen;
            side.Visible = sideOpen;
            UpdateListButton();
        }

        void UpdateListButton() { view.ListButton.Text = sideOpen ? "목록 닫기" : "목록 열기"; }

        // ── 음악 (윈도우 미디어 플레이어를 화면 없이 씀) ──
        void StartMusic()
        {
            string mp = Store.MusicPath(comic, ep);
            musicBtn.Visible = mp != null;
            musicVol.Visible = mp != null;
            if (mp == null) return;
            try
            {
                music = Activator.CreateInstance(Type.GetTypeFromProgID("WMPlayer.OCX"));
                music.settings.autoStart = false;
                music.settings.setMode("loop", true);
                music.settings.volume = (int)Math.Round(musicVol.Value * 100);
                music.URL = mp;
                if (musicWanted) music.controls.play();
                musicOn = musicWanted;
            }
            catch
            {
                music = null;
                musicBtn.Visible = false;
                musicVol.Visible = false;
                MessageBox.Show("음악을 틀 수 없어요.\n(윈도우 미디어 플레이어가 꺼져 있을 수 있어요.)", "음악");
            }
            UpdateMusicButton();
        }

        void StopMusic()
        {
            if (music == null) return;
            try { music.controls.stop(); music.close(); Marshal.FinalReleaseComObject((object)music); } catch { }
            music = null;
        }

        void ToggleMusic()
        {
            if (music == null) return;
            try
            {
                if (musicOn) music.controls.pause(); else music.controls.play();
                musicOn = !musicOn;
                musicWanted = musicOn;
            }
            catch { }
            UpdateMusicButton();
        }

        void UpdateMusicButton()
        {
            musicBtn.Text = musicOn ? "♪  음악 끄기" : "♪  음악 켜기";
            musicBtn.ForeColor = musicOn ? Theme.Accent : Theme.Text;
        }

        void RemoveMusic()
        {
            string mp = Store.MusicPath(comic, ep);
            if (mp == null) return;
            var r = MessageBox.Show(FindForm(), ep + "화의 음악을 뺄까요?\n(음악 파일은 휴지통으로 가요.)", "음악 빼기",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            StopMusic();
            try { Store.Recycle(mp); }
            catch (Exception ex) { MessageBox.Show(FindForm(), "빼지 못했어요.\n" + ex.Message, "음악 빼기"); }
            musicBtn.Visible = musicVol.Visible = Store.MusicPath(comic, ep) != null;
        }

        // ── 파일 넣기 / 폴더 넣기: 복사할지 연결만 할지는 설정대로 (설정이 '묻기'면 한 창에서 고름) ──
        void AddItem()
        {
            string[] files;
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = ep + "화에 넣을 그림·영상·음악 고르기 (여러 개 골라도 돼요)";
                ofd.Filter = Media.AddFilter;
                ofd.Multiselect = true;
                if (ofd.ShowDialog(FindForm()) != DialogResult.OK) return;
                files = ofd.FileNames;
            }
            AddFiles(files, null);
        }

        void AddFolder()
        {
            string dir;
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = ep + "화에 넣을 폴더 고르기 — 폴더 모양 장면이 생기고, 누르면 그 폴더가 열려요.";
                fbd.ShowNewFolderButton = false;
                if (fbd.ShowDialog(FindForm()) != DialogResult.OK) return;
                dir = fbd.SelectedPath;
            }
            string tmp = FolderScene.MakeTemp(dir);
            try { Store.AddItem(comic, ep, tmp); }
            catch (Exception ex) { MessageBox.Show(FindForm(), "넣지 못했어요.\n" + ex.Message, "폴더 넣기"); return; }
            finally { try { File.Delete(tmp); } catch { } }
            view.SetItems(Store.EpisodeItems(comic, ep));
            view.ScrollToLast();
            view.Focus();
        }

        [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int StrCmpLogicalW(string a, string b);
        static int NaturalCompare(string a, string b) { return StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b)); }

        // link: null = 설정대로 (설정 '넣는방법' 0 복사 · 1 연결 · 2 묻기)
        void AddFiles(string[] files, bool? link)
        {
            var form = FindForm();
            var bad = new List<string>();
            var notes = new List<string>();
            int added = 0;
            int videos = files.Count(f => Media.KindOf(f) == Kind.Video);
            int howMode = Edits.GetInt("넣는방법", 2);
            int shrinkMode = Edits.GetInt("영상줄이기", 0);   // 0 = 안 줄임, 1 = 물어보기, 2 = 늘 줄이기
            bool askLink = link == null && howMode == 2;
            bool askShrink = videos > 0 && shrinkMode == 1 && link != true && !(link == null && howMode == 1);
            bool doLink = link ?? howMode == 1;
            bool doShrink = shrinkMode == 2;
            if (askLink || askShrink)
            {
                using (var d = new AddChoiceDialog(files.Length, askLink, askShrink ? videos : 0, false))
                {
                    if (d.ShowDialog(form) != DialogResult.OK) return;
                    if (askLink) doLink = d.Link;
                    if (askShrink) doShrink = d.Shrink;
                    if (d.Remember)
                    {
                        if (askLink) Edits.Set("넣는방법", d.Link ? "1" : "0");
                        if (askShrink && !d.Link) Edits.Set("영상줄이기", d.Shrink ? "2" : "0");
                    }
                }
            }
            if (doLink) doShrink = false;
            if (doShrink && videos > 0 && !Ff.EnsureInstalled(form)) doShrink = false;
            foreach (var f in files)
            {
                var k = Media.KindOf(f);
                if (k == Kind.None || Links.IsLink(f) || WebLink.Is(f) || Media.IsYouTube(f)) { bad.Add(Path.GetFileName(f)); continue; }
                if (k == Kind.Music)
                {
                    if (files.Length == 1) SetMusic(f); else notes.Add("음악은 하나씩 넣어 주세요: " + Path.GetFileName(f));
                    continue;
                }
                if (k == Kind.Image || k == Kind.Gif)
                {
                    try { Pics.ReadSize(f); }
                    catch { bad.Add(Path.GetFileName(f)); continue; }
                }
                string src = f, tmpDir = null;
                try
                {
                    if (doLink) src = Links.MakeTemp(f);
                    else if (k == Kind.Video && doShrink)
                    {
                        Ff.Result res = null;
                        string name = Path.GetFileName(f);
                        if (WorkForm.Run(form, "영상 줄이기 — " + name, delegate(Action<string, string> rep) { res = Ff.Shrink(f, Edits.GetInt("영상줄이기방식", 0) == 0, rep); }, Ff.Cancel, "줄이기를 그만둘까요? (원래 영상을 그대로 넣어요)") && res != null)
                        {
                            if (res.File != null) { src = res.File; tmpDir = Path.GetDirectoryName(res.File); notes.Add(name + ": " + res.Note); }
                            else notes.Add(name + ": " + res.Note.Replace("\n", " "));
                        }
                    }
                    Store.AddItem(comic, ep, src);
                    added++;
                }
                catch (Exception ex) { bad.Add(Path.GetFileName(f) + " (" + ex.Message + ")"); }
                finally
                {
                    if (doLink && src != f) { try { File.Delete(src); } catch { } }   // 연결 쪽지 임시 파일
                    if (tmpDir != null) { try { Directory.Delete(tmpDir, true); } catch { } }   // 줄인 영상 임시 폴더
                }
            }
            if (added > 0)
            {
                view.SetItems(Store.EpisodeItems(comic, ep));
                view.ScrollToLast();
            }
            var msg = new StringBuilder();
            if (notes.Count > 0) msg.AppendLine(string.Join("\n", notes));
            if (bad.Count > 0) msg.AppendLine((msg.Length > 0 ? "\n" : "") + "넣지 못한 파일:\n" + string.Join("\n", bad.Take(15)) + (bad.Count > 15 ? "\n…" : "") +
                "\n\n(넣을 수 있는 것: 그림 jpg·png·bmp, 움직이는 그림 gif, 영상 mp4·mkv·avi·wmv·mov, 음악 mp3·wav·m4a·wma·flac)");
            if (msg.Length > 0) MessageBox.Show(form, msg.ToString().Trim(), "넣기");
            view.Focus();
        }

        // ── 링크 넣기 (유튜브·구글 드라이브·비메오·드롭박스·사진/영상 주소·아무 사이트) ──
        void AddWebLinks()
        {
            List<string> urls;
            using (var d = new LinkAddDialog())
            {
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                urls = d.Urls;
            }
            AddWebLinks(urls);
        }

        public void AddWebLinks(List<string> urls)
        {
            var form = FindForm();
            var bad = new List<string>();
            var login = new List<string>();
            int added = 0;
            var links = new List<object>();
            WorkForm.Run(form, "링크 살펴보기", delegate(Action<string, string> rep)
            {
                int i = 0;
                foreach (var u in urls)
                {
                    rep("링크 살펴보는 중 (" + (++i) + " / " + urls.Count + ")", u);
                    try
                    {
                        int st;
                        if (YtLink.ParseId(u, out st) != null) links.Add(YtLink.Fetch(u));
                        else links.Add(WebLink.Detect(u));
                    }
                    catch (Exception ex) { lock (bad) bad.Add(u + "\n  → " + ex.Message); }
                }
            }, null, "");
            foreach (var o in links)
            {
                bool yt = o is YtLink;
                string tmp = Path.Combine(Path.GetTempPath(), "만화보관함_" + Guid.NewGuid().ToString("N") + (yt ? YtLink.Ext : WebLink.Ext));
                try
                {
                    if (yt) ((YtLink)o).Save(tmp);
                    else
                    {
                        var w = (WebLink)o;
                        w.Save(tmp);
                        if (w.NeedLogin) login.Add(w.Title);
                    }
                    Store.AddItem(comic, ep, tmp);
                    added++;
                }
                catch (Exception ex) { bad.Add(ex.Message); }
                finally { try { File.Delete(tmp); } catch { } }
            }
            if (added > 0)
            {
                view.SetItems(Store.EpisodeItems(comic, ep));
                view.ScrollToLast();
            }
            var msg = new StringBuilder();
            if (login.Count > 0)
                msg.AppendLine("이 링크는 공개 공유가 아니라서, 볼 때 로그인이 필요할 수 있어요:\n" + string.Join("\n", login) +
                    "\n→ 장면을 오른쪽 클릭 → '이 사이트에 로그인하기'로 한 번 로그인하면 볼 수 있어요.");
            if (bad.Count > 0) msg.AppendLine((msg.Length > 0 ? "\n" : "") + "넣지 못한 링크:\n" + string.Join("\n", bad));
            if (msg.Length > 0) MessageBox.Show(form, msg.ToString().Trim(), "링크 넣기");
            view.Focus();
        }

        // ── 오른쪽 클릭: 다운로드 · 보관함으로 가져오기 · 영상 줄이기 · 열기 · 로그인 ──
        void OnItemAction(string what, int index, string path)
        {
            try
            {
                if (what == "openfolder")
                {
                    var fs = FolderScene.Load(path);
                    if (fs.Missing) MessageBox.Show(FindForm(), "폴더를 찾을 수 없어요.\n" + fs.Dir + "\n\n외장 하드라면 꽂혀 있는지 확인해 주세요.", "폴더 열기");
                    else System.Diagnostics.Process.Start("explorer.exe", "\"" + fs.Dir + "\"");
                }
                else if (what == "folderimg" || what == "folderdefault")
                {
                    var fs = FolderScene.Load(path);
                    if (what == "folderimg")
                    {
                        using (var ofd = new OpenFileDialog())
                        {
                            ofd.Title = "'" + fs.Name + "' 폴더 장면에 쓸 그림 고르기";
                            ofd.Filter = "그림 파일|*.png;*.jpg;*.jpeg;*.bmp;*.gif|모든 파일|*.*";
                            if (Directory.Exists(fs.Dir)) ofd.InitialDirectory = fs.Dir;
                            if (ofd.ShowDialog(FindForm()) != DialogResult.OK) return;
                            fs.SetImage(ofd.FileName);
                        }
                    }
                    else fs.Image = null;
                    view.ReleaseAll();
                    fs.Save(path);
                    view.SetItems(Store.EpisodeItems(comic, ep));
                    view.Focus();
                }
                else if (what == "save") SaveItem(index, path);
                else if (what == "import") ImportItem(path);
                else if (what == "shrink") ShrinkItem(path);
                else if (what == "open")
                {
                    if (WebLink.Is(path)) System.Diagnostics.Process.Start(WebLink.Load(path).Url);
                    else if (Links.IsLink(path))
                    {
                        string t = Links.Target(path);
                        if (File.Exists(t)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + t + "\"");
                        else if (t != null && Directory.Exists(Path.GetDirectoryName(t))) System.Diagnostics.Process.Start(Path.GetDirectoryName(t));
                        else MessageBox.Show(FindForm(), Links.MissingText(path), "원래 파일 열기");
                    }
                }
                else if (what == "login")
                {
                    var w = WebLink.Load(path);
                    new WebWindow(w.LoginUrl, w.Label + " 로그인").Show(FindForm());
                    MessageBox.Show(FindForm(), "열린 창에서 로그인해 주세요. 비밀번호는 그 사이트에 바로 들어가고, 이 프로그램은 보지 않아요.\n\n로그인한 뒤 창을 닫고, 장면을 다시 눌러 보세요. (한 번 로그인하면 기억해요)",
                        "로그인", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex) { MessageBox.Show(FindForm(), ex.Message, "만화 보관함"); }
        }

        static string Downloads { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); } }

        string AskSavePath(string name, string ext)
        {
            using (var sfd = new SaveFileDialog())
            {
                sfd.Title = "어디에 저장할까요?";
                if (Directory.Exists(Downloads)) sfd.InitialDirectory = Downloads;
                var bad = Path.GetInvalidFileNameChars();
                sfd.FileName = new string(name.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray());
                sfd.Filter = (ext.Length > 0 ? ext.TrimStart('.') + " 파일|*" + ext + "|" : "") + "모든 파일|*.*";
                sfd.OverwritePrompt = true;
                return sfd.ShowDialog(FindForm()) == DialogResult.OK ? sfd.FileName : null;
            }
        }

        void SaveItem(int index, string path)
        {
            var form = FindForm();
            string baseName = comic.Title + " " + ep + "화 " + (index + 1) + "번째";
            if (Media.IsYouTube(path))
            {
                MessageBox.Show(form, "유튜브 영상은 다운로드할 수 없어요. (유튜브 규칙)", "다운로드");
                return;
            }
            if (WebLink.Is(path))
            {
                var w = WebLink.Load(path);
                if (w.DownloadUrl == null)
                {
                    MessageBox.Show(form, "이 링크는 바로 받을 수 없어요.\n장면 안 사이트의 다운로드 단추를 누르면 '다운로드' 폴더에 저장돼요.", "다운로드");
                    return;
                }
                string name = w.GuessFileName();
                string dest = AskSavePath(name, Path.GetExtension(name));
                if (dest == null) return;
                string part = dest + ".받는중";
                if (WorkForm.Run(form, "다운로드", delegate(Action<string, string> rep) { Net.Download(w.DownloadUrl, part, "받는 중 — " + name, rep); }, Net.Cancel, "받기를 그만둘까요?"))
                {
                    if (File.Exists(dest)) Store.Recycle(dest);   // 덮어쓰기는 저장 창에서 이미 물어봄 (예전 것은 휴지통으로)
                    File.Move(part, dest);
                    Saved(dest);
                }
                else { try { File.Delete(part); } catch { } }   // 받다 만 파일
                return;
            }
            if (Links.Missing(path)) { MessageBox.Show(form, Links.MissingText(path), "다운로드"); return; }
            string real = Links.Real(path);
            var kind = Media.KindOf(path);
            if (kind == Kind.Image && Edits.HasAny(path))
            {
                var r = MessageBox.Show(form, "고친 그림(자막·브러시 포함)으로 저장할까요?\n\n'예' = 지금 보이는 그대로 (png)\n'아니요' = 처음 원본 그림", "다운로드", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.Yes)
                {
                    string d2 = AskSavePath(baseName + ".png", ".png");
                    if (d2 == null) return;
                    using (var b = Edits.Compose(path))
                    {
                        string t2 = d2 + ".만드는중";
                        b.Save(t2, System.Drawing.Imaging.ImageFormat.Png);
                        if (File.Exists(d2)) Store.Recycle(d2);
                        File.Move(t2, d2);
                    }
                    Saved(d2);
                    return;
                }
            }
            string ext = Path.GetExtension(real);
            string dst = AskSavePath(baseName + ext, ext);
            if (dst == null) return;
            if (string.Equals(Path.GetFullPath(dst), Path.GetFullPath(real), StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(form, "원래 파일과 같은 자리예요. 다른 곳을 골라 주세요.", "다운로드"); return; }
            string tmp = dst + ".복사중";
            if (WorkForm.Run(form, "다운로드", delegate(Action<string, string> rep) { rep("복사하는 중", Path.GetFileName(dst)); File.Copy(real, tmp, true); }, null, ""))
            {
                if (File.Exists(dst)) Store.Recycle(dst);
                File.Move(tmp, dst);
                Saved(dst);
            }
            else { try { File.Delete(tmp); } catch { } }
        }

        void Saved(string file)
        {
            var r = MessageBox.Show(FindForm(), "저장했어요.\n" + file + "\n\n저장한 폴더를 열까요?", "다운로드", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r == DialogResult.Yes) { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + file + "\""); } catch { } }
        }

        void ReloadAfterReplace()
        {
            lay = EpLayout.Load(Store.EpisodeDir(comic, ep));
            view.EpisodeLayout = lay;
            view.SetItems(Store.EpisodeItems(comic, ep));
            view.Focus();
        }

        // 연결·링크 장면을 보관함 안의 진짜 파일로 (같은 자리에)
        void ImportItem(string path)
        {
            var form = FindForm();
            if (Media.IsYouTube(path))
            {
                MessageBox.Show(form, "유튜브 영상은 받을 수 없어요. (유튜브 규칙)", "보관함으로 가져오기");
                return;
            }
            if (Links.IsLink(path))
            {
                if (Links.Missing(path)) { MessageBox.Show(form, Links.MissingText(path), "보관함으로 가져오기"); return; }
                string t = Links.Target(path);
                long size = new FileInfo(t).Length;
                if (MessageBox.Show(form, "연결한 파일(" + Net.Size(size) + ")을 보관함 안으로 복사할까요?\n\n" + t + "\n\n복사하면 외장 하드가 없어도 볼 수 있어요. 원래 파일은 그대로 있어요.",
                    "보관함으로 가져오기", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                string tmpDir = Path.Combine(Path.GetTempPath(), "만화보관함_가져오기_" + Guid.NewGuid().ToString("N"));
                string tmp = Path.Combine(tmpDir, Path.GetFileName(t));
                try
                {
                    Directory.CreateDirectory(tmpDir);
                    if (!WorkForm.Run(form, "보관함으로 가져오기", delegate(Action<string, string> rep) { rep("복사하는 중", Path.GetFileName(t)); File.Copy(t, tmp, true); }, null, "")) return;
                    view.ReleaseAll();
                    Store.ReplaceItemFile(path, tmp);
                }
                finally { try { Directory.Delete(tmpDir, true); } catch { } }   // 임시 복사본
                ReloadAfterReplace();
                return;
            }
            if (WebLink.Is(path))
            {
                var w = WebLink.Load(path);
                if (w.DownloadUrl == null) { MessageBox.Show(form, "이 링크는 바로 받을 수 없어요.\n장면 안 사이트의 다운로드 단추로 받은 뒤 '파일 넣기'로 넣어 주세요.", "보관함으로 가져오기"); return; }
                if (MessageBox.Show(form, "'" + w.Title + "' 을(를) 받아서 보관함 안에 넣을까요?\n받은 뒤에는 인터넷 없이 볼 수 있어요. 링크 장면은 휴지통으로 가요.",
                    "보관함으로 가져오기", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                string tmpDir = Path.Combine(Path.GetTempPath(), "만화보관함_가져오기_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tmpDir);
                    string part = Path.Combine(tmpDir, "받는중");
                    string got = null;
                    if (!WorkForm.Run(form, "보관함으로 가져오기", delegate(Action<string, string> rep) { got = Net.Download(w.DownloadUrl, part, "받는 중 — " + w.Title, rep); }, Net.Cancel, "받기를 그만둘까요?")) return;
                    string name = got ?? w.GuessFileName();
                    string ext = Path.GetExtension(name).ToLowerInvariant();
                    var k = Media.KindOf("x" + ext);
                    if (k != Kind.Image && k != Kind.Gif && k != Kind.Video)
                    {
                        MessageBox.Show(form, "받은 파일(" + name + ")이 보관함에 넣을 수 있는 그림·영상이 아니에요.\n(넣을 수 있는 것: jpg·png·bmp·gif·mp4·mkv·avi·wmv·mov)", "보관함으로 가져오기");
                        return;
                    }
                    string file = Path.Combine(tmpDir, "받은것" + ext);
                    File.Move(part, file);
                    view.ReleaseAll();
                    Store.ReplaceItemFile(path, file);
                }
                finally { try { Directory.Delete(tmpDir, true); } catch { } }
                ReloadAfterReplace();
            }
        }

        // 넣어 둔 영상 줄이기 (같은 자리에, 원래 영상은 휴지통으로)
        void ShrinkItem(string path)
        {
            var form = FindForm();
            if (Links.IsLink(path)) return;
            if (!Ff.EnsureInstalled(form)) return;
            long before = new FileInfo(path).Length;
            if (MessageBox.Show(form, "이 영상(" + Net.Size(before) + ")을 줄일까요?\n\n화질은 거의 그대로, 길이·소리·자막도 그대로 두고 크기만 작게 다시 저장해요.\n" +
                "줄인 영상이 원래와 길이가 다르면 쓰지 않아요. 바꾼 뒤 원래 영상은 휴지통으로 가요. (되살릴 수 있어요)",
                "영상 줄이기", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Ff.Result res = null;
            if (!WorkForm.Run(form, "영상 줄이기", delegate(Action<string, string> rep) { res = Ff.Shrink(path, Edits.GetInt("영상줄이기방식", 0) == 0, rep); }, Ff.Cancel, "줄이기를 그만둘까요? (원래 영상은 그대로예요)") || res == null) return;
            if (res.File == null) { MessageBox.Show(form, res.Note, "영상 줄이기"); return; }
            bool ok = false;
            try
            {
                view.ReleaseAll();
                Store.ReplaceItemFile(path, res.File);
                ok = true;
            }
            catch (Exception ex) { MessageBox.Show(form, "바꾸지 못했어요. 원래 영상은 그대로예요.\n" + ex.Message, "영상 줄이기"); }
            finally { try { Directory.Delete(Path.GetDirectoryName(res.File), true); } catch { } }
            ReloadAfterReplace();
            if (ok) MessageBox.Show(form, "줄였어요. " + res.Note + "\n원래 영상은 휴지통에 있어요. (되살릴 수 있어요)", "영상 줄이기", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }


        // 이 화 그림들의 너비 (가장 많은 것). 없으면 800
        int CanvasWidth()
        {
            var widths = new List<int>();
            foreach (var f in Store.EpisodeItems(comic, ep))
            {
                if (Media.KindOf(f) == Kind.Video) continue;
                try { widths.Add(Pics.ReadSize(f).Width); } catch { }
            }
            if (widths.Count == 0) return 800;
            return widths.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key;
        }

        void NewCanvas()
        {
            int w = CanvasWidth();
            using (var d = new CanvasDialog(w))
            {
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string tmp = Path.Combine(Path.GetTempPath(), "만화보관함_캔버스_" + Guid.NewGuid().ToString("N") + ".png");
                string path;
                try
                {
                    using (var b = new Bitmap(w, d.CanvasHeight))
                    {
                        using (var g = Graphics.FromImage(b)) g.Clear(d.Back);
                        b.Save(tmp, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    path = Store.AddItem(comic, ep, tmp);
                }
                catch (Exception ex) { MessageBox.Show(FindForm(), "캔버스를 만들지 못했어요.\n" + ex.Message, "새 캔버스"); return; }
                finally { try { File.Delete(tmp); } catch { } }
                var list = Store.EpisodeItems(comic, ep);
                view.SetItems(list);
                view.ScrollToLast();
                EditItem(list.IndexOf(path), path);   // 바로 그리기 창 열기
            }
        }

        void SetMusic(string f)
        {
            if (Store.MusicPath(comic, ep) != null)
            {
                var r = MessageBox.Show(FindForm(), "이 화에는 이미 음악이 있어요. 새 음악으로 바꿀까요?\n(원래 음악은 휴지통으로 가요.)", "음악 넣기",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }
            StopMusic();
            try { Store.SetMusic(comic, ep, f); }
            catch (Exception ex) { MessageBox.Show(FindForm(), "음악을 넣지 못했어요.\n" + ex.Message, "음악 넣기"); }
            musicWanted = true;
            StartMusic();
        }

        void DeleteItem(int index, string path)
        {
            string what = Media.IsYouTube(path) ? "유튜브 장면" : WebLink.Is(path) ? "링크 장면" : FolderScene.Is(path) ? "폴더 장면" : Links.IsLink(path) ? "연결" : Media.KindOf(path) == Kind.Video ? "영상" : "그림";
            var r = MessageBox.Show(FindForm(),
                (index + 1) + "번째 " + what + "을 지울까요?\n\n" + (FolderScene.Is(path) ? "장면만 지워요. 진짜 폴더(" + FolderScene.Load(path).Dir + ")와 안의 파일은 그대로 있어요." : Links.IsLink(path) ? "연결만 지워요. 원래 파일(" + Links.Target(path) + ")은 그대로 있어요." : "파일이 휴지통으로 가요. (휴지통에서 되살릴 수 있어요.)"),
                what + " 지우기", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            view.ReleaseAll();
            try { Store.DeleteItem(path); }
            catch (Exception ex) { MessageBox.Show(FindForm(), "지우지 못했어요.\n" + ex.Message, what + " 지우기"); }
            view.SetItems(Store.EpisodeItems(comic, ep));
        }

        void EditItem(int index, string path)
        {
            EditorForm ed;
            try { ed = new EditorForm(path); }
            catch (Exception ex) { MessageBox.Show(FindForm(), "이 그림을 열 수 없어요.\n" + ex.Message, "그림 고치기"); return; }
            using (ed)
            {
                if (ed.ShowDialog(FindForm()) == DialogResult.OK)
                    view.SetItems(Store.EpisodeItems(comic, ep));
            }
            view.Focus();
        }

        // 구글 번역 사이트의 '이미지' 번역: 그림을 복사해 두고 사이트를 열어 줌 (사용자가 붙여 넣기 → 번역된 그림 받기)
        void GoogleImage(int index, string path)
        {
            try
            {
                using (var b = Edits.Compose(path)) Clipboard.SetImage(b);
            }
            catch (Exception ex) { MessageBox.Show(FindForm(), "그림을 복사하지 못했어요.\n" + ex.Message, "구글 이미지 번역"); return; }
            try { System.Diagnostics.Process.Start("https://translate.google.com/?sl=auto&tl=ko&op=images"); }
            catch (Exception ex) { MessageBox.Show(FindForm(), "인터넷 창을 열지 못했어요.\n" + ex.Message, "구글 이미지 번역"); return; }
            if (Edits.Get("구글이미지안내", "") != "1")
            {
                MessageBox.Show(FindForm(),
                    "구글 번역 사이트가 열렸어요. 이렇게 해 주세요.\n\n" +
                    "1. 사이트에서 Ctrl+V 를 눌러 그림을 붙여 넣어요. (그림은 이미 복사돼 있어요)\n" +
                    "2. 번역된 그림이 나오면 '번역본 다운로드' 단추를 눌러 받아요.\n" +
                    "3. 이 프로그램으로 돌아와 그림을 오른쪽 클릭 → '번역된 그림으로 바꾸기…' 에서 받은 파일을 골라요.\n\n" +
                    "원본 그림은 그대로 남아서, 그림 고치기의 '원래대로 (처음 그림)' 단추로 언제든 되돌릴 수 있어요.\n" +
                    "(이 안내는 처음 한 번만 보여요)",
                    "구글 이미지 번역", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Edits.Set("구글이미지안내", "1");
            }
        }

        // 받은 번역 그림을 이 칸의 '고친 판'으로 넣음 (원본 파일은 그대로)
        void ReplaceWithTranslated(int index, string path)
        {
            string file;
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "번역된 그림 파일 고르기";
                dlg.Filter = "그림 파일|*.png;*.jpg;*.jpeg;*.webp;*.bmp|모든 파일|*.*";
                string down = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                if (Directory.Exists(down)) dlg.InitialDirectory = down;
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                file = dlg.FileName;
            }
            try
            {
                Size orig;
                using (var o = Pics.Load(path)) orig = o.Size;
                using (var src = Pics.Load(file))
                using (var dst = new Bitmap(orig.Width, orig.Height))
                {
                    using (var g = Graphics.FromImage(dst))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(src, 0, 0, orig.Width, orig.Height);
                    }
                    view.ReleaseAll();
                    // 번역 그림에 이미 자막·브러시가 들어 있으니, 예전 고친 것은 휴지통으로 (되살릴 수 있음)
                    foreach (var f in new[] { Edits.BasePath(path), Store.OverlayPath(path), Edits.ObjsPath(path) })
                        if (File.Exists(f)) Store.Recycle(f);
                    string bp = Edits.BasePath(path);
                    Directory.CreateDirectory(Path.GetDirectoryName(bp));
                    dst.Save(bp, System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(FindForm(), "바꾸지 못했어요.\n" + ex.Message, "번역된 그림으로 바꾸기");
                view.SetItems(Store.EpisodeItems(comic, ep));
                return;
            }
            view.SetItems(Store.EpisodeItems(comic, ep));
            MessageBox.Show(FindForm(),
                (index + 1) + "번째 그림을 번역된 그림으로 바꿨어요.\n원본은 그대로 남아 있어서, 그림 고치기의 '원래대로 (처음 그림)' 단추로 되돌릴 수 있어요.",
                "번역된 그림으로 바꾸기", MessageBoxButtons.OK, MessageBoxIcon.Information);
            view.Focus();
        }
    }

    // 위쪽 가운데 회차 줄: 1화 2화 3화 … 지금 화는 주황색. 휠·화살표로 옆으로 넘김
    class EpisodeStrip : Control
    {
        readonly List<int> eps;
        readonly int current;
        int offset, hover = -1;
        bool centered;
        public event Action<int> Picked;
        const int ChipW = 62, Gap = 6, ArrowW = 24;

        public EpisodeStrip(List<int> eps, int current)
        {
            this.eps = eps;
            this.current = current;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bar;
            Cursor = Cursors.Hand;
            Text = "회차 줄";
        }

        int TotalW { get { return Math.Max(0, eps.Count * (ChipW + Gap) - Gap); } }
        bool Overflow { get { return TotalW > Width; } }
        int AreaLeft { get { return Overflow ? ArrowW : 0; } }
        int AreaW { get { return Overflow ? Width - ArrowW * 2 : Width; } }
        int MaxOffset { get { return Math.Max(0, TotalW - AreaW); } }

        int ChipX(int i) { return Overflow ? AreaLeft + i * (ChipW + Gap) - offset : (Width - TotalW) / 2 + i * (ChipW + Gap); }

        void Clamp() { offset = Math.Max(0, Math.Min(MaxOffset, offset)); }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!centered && Width > 0)
            {
                int i = eps.IndexOf(current);
                if (i >= 0) offset = i * (ChipW + Gap) - (AreaW - ChipW) / 2;
                centered = true;
            }
            Clamp();
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            offset -= e.Delta / 120 * (ChipW + Gap) * 2;
            Clamp();
            Invalidate();
            var he = e as HandledMouseEventArgs;
            if (he != null) he.Handled = true;
        }

        int Hit(Point p)
        {
            if (Overflow && (p.X < ArrowW || p.X >= Width - ArrowW)) return -1;
            for (int i = 0; i < eps.Count; i++)
            {
                int x = ChipX(i);
                if (p.X >= x && p.X < x + ChipW) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = Hit(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (Overflow && e.X < ArrowW) { offset -= (ChipW + Gap) * 3; Clamp(); Invalidate(); return; }
            if (Overflow && e.X >= Width - ArrowW) { offset += (ChipW + Gap) * 3; Clamp(); Invalidate(); return; }
            int i = Hit(e.Location);
            if (i >= 0 && Picked != null) Picked(eps[i]);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.SetClip(new Rectangle(AreaLeft, 0, AreaW, Height));
            for (int i = 0; i < eps.Count; i++)
            {
                int x = ChipX(i);
                if (x + ChipW < AreaLeft || x > AreaLeft + AreaW) continue;
                var r = new Rectangle(x, 2, ChipW, Height - 4);
                bool cur = eps[i] == current;
                Color bg = cur ? Theme.Accent : i == hover ? Theme.CardHover : Theme.Card;
                using (var path = Theme.Round(r, 8))
                using (var br = new SolidBrush(bg))
                    g.FillPath(br, path);
                TextRenderer.DrawText(g, eps[i] + "화", Theme.F(10.5f, FontStyle.Bold), r, cur ? Color.FromArgb(30, 20, 10) : Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping);
            }
            g.ResetClip();
            if (Overflow)
            {
                TextRenderer.DrawText(g, "‹", Theme.F(16f, FontStyle.Bold), new Rectangle(0, 0, ArrowW, Height), offset > 0 ? Theme.Text : Theme.CardHover,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, "›", Theme.F(16f, FontStyle.Bold), new Rectangle(Width - ArrowW, 0, ArrowW, Height), offset < MaxOffset ? Theme.Text : Theme.CardHover,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    // 새 캔버스: 가로는 이 화 그림과 같게 고정, 세로는 숫자나 끌기로
    class CanvasDialog : Form
    {
        readonly int w;
        readonly NumericUpDown hBox;
        readonly Control preview;
        readonly Button bgBtn;
        public Color Back = Color.White;
        public int CanvasHeight { get { return (int)hBox.Value; } }
        float PScale { get { return 360f / (3f * w); } }

        class Pane : Control
        {
            public Pane() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }
        }

        public CanvasDialog(int width)
        {
            w = width;
            Text = "새 캔버스 만들기";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bar; ForeColor = Theme.Text; Font = Theme.F(10.5f);
            ClientSize = new Size(560, 470);

            preview = new Pane();
            preview.Bounds = new Rectangle(16, 16, 200, 400);
            preview.BackColor = Theme.ViewBack;
            preview.Cursor = Cursors.SizeNS;
            preview.Paint += delegate(object s, PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Theme.ViewBack);
                int pw = (int)(w * PScale), ph = (int)Math.Min(preview.Height - 30, CanvasHeight * PScale);
                var r = new Rectangle((preview.Width - pw) / 2, 20, pw, ph);
                using (var br = new SolidBrush(Back)) g.FillRectangle(br, r);
                using (var pen = new Pen(Theme.Accent, 2)) g.DrawRectangle(pen, r);
                TextRenderer.DrawText(g, w + " × " + CanvasHeight, Theme.F(9f), new Rectangle(0, 0, preview.Width, 18), Theme.SubText, TextFormatFlags.HorizontalCenter);
            };
            MouseEventHandler drag = delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                int h = (int)Math.Round((e.Y - 20) / PScale);
                hBox.Value = Math.Max(hBox.Minimum, Math.Min(hBox.Maximum, h));
            };
            preview.MouseDown += drag;
            preview.MouseMove += drag;
            Controls.Add(preview);

            int x = 240;
            Controls.Add(Lbl("가로: " + w + " 픽셀\n(이 화의 다른 그림과 같은 너비로 고정돼요)", x, 18, 300, 44));
            Controls.Add(Lbl("세로 (픽셀)", x, 80, 300, 22));
            hBox = new NumericUpDown();
            hBox.Minimum = 50; hBox.Maximum = 30000; hBox.Value = w;
            hBox.Location = new Point(x, 106); hBox.Width = 200; hBox.Font = Theme.F(12f);
            hBox.AccessibleName = "세로 픽셀";
            hBox.ValueChanged += delegate { preview.Invalidate(); };
            Controls.Add(hBox);
            int bx = x;
            foreach (var pair in new[] { new KeyValuePair<string, double>("정사각형", 1), new KeyValuePair<string, double>("세로 2배", 2), new KeyValuePair<string, double>("세로 3배", 3) })
            {
                var b = Theme.MakeButton(pair.Key, false);
                b.Font = Theme.F(9.5f, FontStyle.Bold);
                b.Location = new Point(bx, 146);
                double k = pair.Value;
                b.Click += delegate { hBox.Value = Math.Min(hBox.Maximum, (decimal)Math.Round(w * k)); };
                Controls.Add(b);
                bx += 98;
            }
            Controls.Add(Lbl("왼쪽 그림을 위아래로 끌어서 세로 길이를 정할 수도 있어요.", x, 196, 300, 44));
            bgBtn = Theme.MakeButton("바탕색 고르기", false);
            bgBtn.Location = new Point(x, 250);
            bgBtn.Click += delegate
            {
                using (var cd = new ColorDialog())
                {
                    cd.Color = Back; cd.FullOpen = true;
                    cd.CustomColors = Edits.LoadColors().Take(16).Select(c => c.R | (c.G << 8) | (c.B << 16)).ToArray();
                    if (cd.ShowDialog(this) == DialogResult.OK) { Back = cd.Color; preview.Invalidate(); }
                }
            };
            Controls.Add(bgBtn);

            var ok = Theme.MakeButton("만들기", true);
            ok.DialogResult = DialogResult.OK;
            var cancel = Theme.MakeButton("취소", false);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(ok); Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
            Shown += delegate
            {
                cancel.Location = new Point(ClientSize.Width - 16 - cancel.Width, 412);
                ok.Location = new Point(cancel.Left - 10 - ok.Width, 412);
            };
        }

        Label Lbl(string t, int x, int y, int w2, int h)
        {
            var l = new Label();
            l.Text = t; l.Location = new Point(x, y); l.Size = new Size(w2, h); l.ForeColor = Theme.SubText;
            return l;
        }
    }

    // 윈도우 미디어 플레이어 (영상 그림만 쓰고, 조작 막대는 직접 그림)
    class WmpHost : AxHost
    {
        public WmpHost() : base("6bf52a52-394a-11d3-b153-00c04f79faa6") { }
        public object Ocx { get { return GetOcx(); } }
    }

    // ───────────────────────── 영상 한 칸 ─────────────────────────
    // 처음엔 첫 장면 + 큰 ▶. 누르면 재생. 아래 막대(재생·-5초·+5초·위치·소리)는 마우스를 움직일 때만 보임.
    class VideoBox : Control
    {
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int key);

        static int volume = -1;
        const int BarH = 46;

        readonly string path;
        readonly YtLink yt;        // 유튜브 링크 장면이면 (아니면 null)
        readonly WebLink wl;       // 다른 사이트 링크 장면이면 (아니면 null)
        YtPlayer ytPlayer;
        string failText = "이 영상은 틀 수 없어요\n(윈도우 미디어 플레이어가 필요해요)";
        Bitmap poster;
        WmpHost player;
        bool failed, started, wasDown, downInVideo, cursorHidden;
        readonly Panel bar;
        readonly IconButton playBtn, muteBtn, fullBtn;
        public event Action<VideoBox> FullToggle;   // 전체 화면 켜기·끄기 요청
        public bool IsFull;
        readonly Button back5, fwd5;
        readonly Slider seek, vol;
        readonly Label time;
        readonly Timer poll;
        Point lastMouse;
        DateTime lastMove = DateTime.Now;

        public VideoBox(string path)
        {
            this.path = path;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Black;
            Cursor = Cursors.Hand;
            Text = "영상";
            if (volume < 0) volume = Edits.GetInt("영상소리", 80);
            if (Media.IsYouTube(path))
            {
                yt = YtLink.Load(path);
                Text = "유튜브";
                AccessibleName = "유튜브 영상: " + yt.Title;
                poster = yt.ThumbImage();
            }
            else if (WebLink.Is(path))
            {
                wl = WebLink.Load(path);
                Text = wl.Label;
                AccessibleName = wl.Label + ": " + wl.Title;
                poster = wl.ThumbImage();
            }
            else if (!Links.Missing(path)) poster = ShellThumb.Get(Links.Real(path), 720);

            bar = new Panel();
            bar.BackColor = Color.FromArgb(22, 22, 26);
            bar.Visible = false;
            playBtn = new IconButton(IconKind.Pause);
            playBtn.BackColor = bar.BackColor;
            playBtn.AccessibleName = "재생·멈춤";
            back5 = SmallButton("-5초");
            fwd5 = SmallButton("+5초");
            time = new Label();
            time.ForeColor = Color.White;
            time.Font = Theme.F(9.5f);
            time.AutoSize = false;
            time.TextAlign = ContentAlignment.MiddleLeft;
            time.Text = "0:00 / 0:00";
            seek = new Slider();
            seek.BackColor = bar.BackColor;
            seek.AccessibleName = "영상 위치";
            muteBtn = new IconButton(IconKind.Speaker);
            muteBtn.BackColor = bar.BackColor;
            muteBtn.AccessibleName = "소리 끄기";
            vol = new Slider();
            vol.BackColor = bar.BackColor;
            vol.AccessibleName = "영상 소리 크기";
            vol.SetValue(volume / 100.0);
            fullBtn = new IconButton(IconKind.FullOn);
            fullBtn.BackColor = bar.BackColor;
            fullBtn.AccessibleName = "전체 화면";
            new ToolTip().SetToolTip(fullBtn, "전체 화면 (다시 누르거나 Esc 로 돌아와요)");
            fullBtn.Click += delegate { if (FullToggle != null) FullToggle(this); };
            bar.Controls.AddRange(new Control[] { playBtn, back5, fwd5, time, seek, muteBtn, vol, fullBtn });
            bar.Resize += delegate { LayoutBar(); };
            Controls.Add(bar);

            playBtn.Click += delegate { TogglePlay(); };
            back5.Click += delegate { SeekBy(-5); };
            fwd5.Click += delegate { SeekBy(5); };
            seek.Changed += delegate
            {
                try { double d = Duration; if (d > 0) O.controls.currentPosition = seek.Value * d; } catch { }
            };
            vol.Changed += delegate
            {
                volume = (int)Math.Round(vol.Value * 100);
                try { O.settings.volume = volume; O.settings.mute = false; muteBtn.SetKind(IconKind.Speaker); } catch { }
            };
            vol.Released += delegate { Edits.Set("영상소리", volume.ToString()); };
            muteBtn.Click += delegate
            {
                try
                {
                    bool m = !(bool)O.settings.mute;
                    O.settings.mute = m;
                    muteBtn.SetKind(m ? IconKind.Mute : IconKind.Speaker);
                }
                catch { }
            };

            poll = new Timer();
            poll.Interval = 50;
            poll.Tick += delegate { Poll(); };
        }

        static Button SmallButton(string text)
        {
            var b = Theme.MakeButton(text, false);
            b.AutoSize = false;
            b.Size = new Size(54, 30);
            b.Padding = new Padding(0);
            b.Font = Theme.F(9.5f, FontStyle.Bold);
            b.BackColor = Color.FromArgb(48, 48, 54);
            return b;
        }

        dynamic O { get { return player == null ? null : player.Ocx; } }

        public bool Started { get { return started; } }

        public bool MouseInside
        {
            get { return Visible && IsHandleCreated && RectangleToScreen(ClientRectangle).Contains(Cursor.Position); }
        }

        double Duration
        {
            get
            {
                try { var m = O.currentMedia; return m == null ? 0 : (double)m.duration; } catch { return 0; }
            }
        }

        int State { get { try { return player == null ? 0 : (int)O.playState; } catch { return 0; } } }

        void LayoutBar()
        {
            int h = bar.Height, w = bar.Width;
            playBtn.Location = new Point(6, (h - 36) / 2);
            back5.Location = new Point(46, (h - 30) / 2);
            fwd5.Location = new Point(104, (h - 30) / 2);
            time.Bounds = new Rectangle(164, 0, 100, h);
            fullBtn.Location = new Point(w - 42, (h - 36) / 2);
            vol.Bounds = new Rectangle(w - 42 - 92, (h - 22) / 2, 88, 22);
            muteBtn.Location = new Point(vol.Left - 38, (h - 36) / 2);
            seek.Bounds = new Rectangle(268, (h - 22) / 2, Math.Max(20, muteBtn.Left - 8 - 268), 22);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            bar.Bounds = new Rectangle(0, Height - BarH, Width, BarH);
            if (player != null) player.Bounds = ClientRectangle;
            if (ytPlayer != null) ytPlayer.Bounds = ClientRectangle;
            bar.BringToFront();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.Black);
            if (started && !failed) return;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (poster != null)
            {
                float s = Math.Min(Width / (float)poster.Width, Height / (float)poster.Height);
                int w = (int)(poster.Width * s), h = (int)(poster.Height * s);
                g.DrawImage(poster, (Width - w) / 2, (Height - h) / 2, w, h);
                using (var br = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillRectangle(br, ClientRectangle);
            }
            if (failed)
            {
                TextRenderer.DrawText(g, failText, Theme.F(11f), Rectangle.Inflate(ClientRectangle, -16, -10), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
                return;
            }
            if (yt != null || wl != null)
            {
                // 위쪽에 유튜브(빨강)·사이트(파랑) 표시 + 제목
                string label = yt != null ? "▶ 유튜브" : "▶ " + wl.Label;
                int tw = TextRenderer.MeasureText(label, Theme.F(9.5f, FontStyle.Bold)).Width + 16;
                var tag = new Rectangle(12, 12, tw, 26);
                using (var br = new SolidBrush(yt != null ? Color.FromArgb(230, 220, 30, 30) : Color.FromArgb(230, 40, 110, 210))) using (var gp = Theme.Round(tag, 6)) g.FillPath(br, gp);
                TextRenderer.DrawText(g, label, Theme.F(9.5f, FontStyle.Bold), tag, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, yt != null ? yt.Title : wl.Title, Theme.F(11f, FontStyle.Bold), new Rectangle(tag.Right + 10, 12, Math.Max(10, Width - tag.Right - 22), 26), Color.White,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (wl != null && wl.NeedLogin)
                    TextRenderer.DrawText(g, "나만 보기 파일이면 오른쪽 클릭 → '이 사이트에 로그인'을 먼저 해 주세요", Theme.F(9.5f), new Rectangle(12, Height - 40, Math.Max(10, Width - 24), 26), Color.FromArgb(230, 230, 230),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            // 큰 재생 단추
            float cx = Width / 2f, cy = Height / 2f, rad = Math.Max(26, Math.Min(46, Math.Min(Width, Height) / 7f));
            using (var br = new SolidBrush(Color.FromArgb(185, 20, 20, 24))) g.FillEllipse(br, cx - rad, cy - rad, rad * 2, rad * 2);
            using (var pen = new Pen(Color.FromArgb(230, 255, 255, 255), 3f)) g.DrawEllipse(pen, cx - rad, cy - rad, rad * 2, rad * 2);
            float t = rad * 0.45f;
            g.FillPolygon(Brushes.White, new[] { new PointF(cx - t * 0.7f, cy - t), new PointF(cx - t * 0.7f, cy + t), new PointF(cx + t, cy) });
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && !started) Start();
        }

        void Start()
        {
            if (started) return;
            if (yt != null || wl != null) { StartYt(); return; }
            if (Links.Missing(path)) { failText = Links.MissingText(path); failed = true; Invalidate(); return; }
            failed = false;
            try
            {
                var p = new WmpHost();
                ((ISupportInitialize)p).BeginInit();
                Controls.Add(p);
                ((ISupportInitialize)p).EndInit();
                p.Bounds = ClientRectangle;
                dynamic o = p.Ocx;
                o.uiMode = "none";
                o.stretchToFit = true;
                o.enableContextMenu = false;
                o.settings.autoStart = true;
                o.settings.volume = volume;
                o.URL = Links.Real(path);   // 연결한 영상이면 원래 파일
                player = p;
                started = true;
                bar.Visible = true;
                bar.BringToFront();
                lastMove = DateTime.Now;
                poll.Start();
            }
            catch { failed = true; }
            Invalidate();
        }

        // 유튜브: 장면 안에 유튜브 공식 재생기를 띄움 (조작은 유튜브 재생기 것을 씀)
        void StartYt()
        {
            try
            {
                var p = yt != null ? new YtPlayer(yt) : new YtPlayer(wl);
                p.Bounds = ClientRectangle;
                p.FullChanged += delegate(bool on) { if (on != IsFull && FullToggle != null) FullToggle(this); };
                p.Failed += delegate(string msg)
                {
                    failText = msg;
                    failed = true;
                    if (ytPlayer != null) { Controls.Remove(ytPlayer); ytPlayer.Dispose(); ytPlayer = null; }
                    Invalidate();
                };
                p.ContextMenuStrip = ContextMenuStrip;
                Controls.Add(p);
                ytPlayer = p;
                started = true;
            }
            catch (Exception ex) { failText = "유튜브 재생기를 켜지 못했어요.\n" + ex.Message; failed = true; }
            Invalidate();
        }

        public bool IsYouTube { get { return yt != null; } }
        public bool IsWeb { get { return wl != null; } }
        public WebLink Web { get { return wl; } }

        public void TogglePlay()
        {
            if (!started) { Start(); return; }
            if (yt != null || wl != null) return;   // 유튜브·링크는 재생기 안에서 (스페이스·클릭)
            try
            {
                if (State == 3) O.controls.pause();
                else O.controls.play();
            }
            catch { }
            lastMove = DateTime.Now;
        }

        public void SetFullLook(bool on)
        {
            IsFull = on;
            fullBtn.SetKind(on ? IconKind.FullOff : IconKind.FullOn);
            lastMove = DateTime.Now;
        }

        public void Pause()
        {
            if (ytPlayer != null) { ytPlayer.Pause(); return; }
            try { if (State == 3) O.controls.pause(); } catch { }
        }

        public void SeekBy(double sec)
        {
            if (!started || yt != null || wl != null) return;
            try
            {
                double d = Duration;
                double p = (double)O.controls.currentPosition + sec;
                if (p < 0) p = 0;
                if (d > 0 && p > d - 0.2) p = Math.Max(0, d - 0.2);
                O.controls.currentPosition = p;
            }
            catch { }
            lastMove = DateTime.Now;
        }

        static string Fmt(double s)
        {
            if (double.IsNaN(s) || s < 0) s = 0;
            var t = TimeSpan.FromSeconds(s);
            return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds) : string.Format("{0}:{1:00}", t.Minutes, t.Seconds);
        }

        void Poll()
        {
            if (player == null || IsDisposed) return;
            int st = State;
            double pos = 0, dur = Duration;
            try { pos = (double)O.controls.currentPosition; } catch { }
            if (!seek.Dragging && dur > 0) seek.SetValue(pos / dur);
            string tt = Fmt(pos) + " / " + Fmt(dur);
            if (time.Text != tt) time.Text = tt;
            playBtn.SetKind(st == 3 ? IconKind.Pause : IconKind.Play);
            try
            {
                if ((bool)O.fullScreen)
                {
                    O.fullScreen = false;
                    if (FullToggle != null) FullToggle(this);
                }
            }
            catch { }

            var m = Cursor.Position;
            bool inside = MouseInside;
            if (m != lastMouse) { lastMouse = m; if (inside) lastMove = DateTime.Now; }

            // 영상 위를 누르면 재생·멈춤 (막대 위는 빼고)
            var form = FindForm();
            bool active = form != null && Form.ActiveForm == form;
            bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
            var local = PointToClient(m);
            bool inVideo = inside && !(bar.Visible && bar.Bounds.Contains(local));
            if (down && !wasDown) downInVideo = inVideo && active;
            if (!down && wasDown && downInVideo && inVideo && active) TogglePlay();
            wasDown = down;

            bool show = st != 3 || seek.Dragging || vol.Dragging || (inside && (DateTime.Now - lastMove).TotalSeconds < 2.5);
            if (bar.Visible != show)
            {
                bar.Visible = show;
                if (show) bar.BringToFront();
            }
            // 재생 중에 영상 위에서 마우스를 가만히 두면 막대와 함께 마우스도 숨김 (움직이면 다시 보임)
            SetCursorHidden(inside && active && st == 3 && !show);
        }

        void SetCursorHidden(bool hide)
        {
            if (hide == cursorHidden) return;
            if (hide) Cursor.Hide(); else Cursor.Show();
            cursorHidden = hide;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SetCursorHidden(false);
                poll.Stop();
                poll.Dispose();
                if (player != null)
                {
                    try { O.controls.stop(); O.close(); } catch { }
                    player.Dispose();
                    player = null;
                }
                if (ytPlayer != null) { ytPlayer.Dispose(); ytPlayer = null; }
                if (poster != null) { poster.Dispose(); poster = null; }
            }
            base.Dispose(disposing);
        }
    }

    // ───────────────────────── 이어 보기 화면 ─────────────────────────
    // 스크롤 막대를 직접 다뤄서 다시 열어도 스크롤이 항상 됨. 보이는 것만 불러와서 가벼움.
    class StripView : Control, IMessageFilter
    {
        class Item
        {
            public string Path;
            public Kind Kind;
            public Size Natural;
            public bool Edited;
            public int Top, Height;
            public Bitmap Source, Cache;
            public int CacheW;
            public Image Anim;
            public MemoryStream AnimStream;
            public bool Animating;
            public VideoBox Box;
        }

        const int MaxBase = 900;
        const int NavH = 140;
        const float MinZoom = 0.3f, MaxZoom = 3f;

        readonly List<Item> items = new List<Item>();
        float zoom = 1f;
        int dispW = 100, contentW, contentH, navTop, sx, sy;
        bool fast, updatingBars, panning, filterOn;
        Point panStart;
        int panSx, panSy;
        readonly Timer fastTimer;
        readonly VScrollBar vbar;
        readonly HScrollBar hbar;
        readonly FlowLayoutPanel nav;
        public readonly Button PrevButton, ListButton, NextButton;
        readonly ContextMenuStrip menu;
        readonly EventHandler frameChanged;
        public string EndText = "";

        public event Action<int, string> DeleteRequested;
        public event Action<int, string> EditRequested;
        public event Action<int, string> GoogleImageRequested;
        public event Action<int, string> ReplaceRequested;
        public event Action<int, string> YtSaveRequested;   // 유튜브 링크 장면을 받은 영상으로 바꾸기
        public event Action<string, int, string> ItemAction;   // "save"(다운로드) · "import"(보관함으로 가져오기) · "shrink"(영상 줄이기) · "open" · "login"
        public event Action ZoomChanged;
        public event Action<bool> VideoFullChanged;
        VideoBox fullBox;

        // ── 편집 (순서 바꾸기·빈 공간 만들기·칸 테두리·바탕) ──
        public enum EditMode { None, Order, Space }
        EpLayout layout = new EpLayout();
        EditMode mode;
        int inset;                 // 종이 바탕일 때 옆 여백
        int paperBottom;           // 종이 바탕이 끝나는 곳
        int dragIdx = -1, dropIdx = -1, spaceIdx = -1, dragGrabY, dragMouseY, spaceStartY, spaceStartExtra;
        readonly Timer edgeTimer;  // 끌다가 위·아래 끝에 가면 저절로 내려감
        public event Action<List<string>> OrderChanged;
        public event Action LayoutChanged;

        public EpLayout EpisodeLayout { get { return layout; } set { layout = value ?? new EpLayout(); Relayout(); } }
        public void RefreshLayout() { Relayout(); }
        public EditMode Mode
        {
            get { return mode; }
            set
            {
                mode = value; dragIdx = -1; dropIdx = -1; spaceIdx = -1;
                if (Capture) Capture = false;
                Cursor = Cursors.Default;
                PositionChildren(); Invalidate();
            }
        }
        double LScale { get { return dispW / (double)EpLayout.RefWidth; } }
        int InnerW { get { return Math.Max(20, dispW - 2 * inset); } }
        public List<string> Paths { get { return items.Select(i => i.Path).ToList(); } }

        public StripView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.ViewBack;
            Text = "만화 보기";
            AccessibleName = "만화 보기";

            vbar = new VScrollBar();
            vbar.Dock = DockStyle.Right;
            vbar.ValueChanged += delegate { if (!updatingBars) { sy = vbar.Value; AfterScroll(); } };
            hbar = new HScrollBar();
            hbar.Dock = DockStyle.Bottom;
            hbar.Visible = false;
            hbar.ValueChanged += delegate { if (!updatingBars) { sx = hbar.Value; AfterScroll(); } };
            Controls.Add(vbar);
            Controls.Add(hbar);

            nav = new FlowLayoutPanel();
            nav.AutoSize = true;
            nav.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            nav.WrapContents = false;
            nav.BackColor = BackColor;
            PrevButton = Theme.MakeButton("◀  이전 화", false);
            ListButton = Theme.MakeButton("목록 열기", false);
            NextButton = Theme.MakeButton("다음 화  ▶", false);
            foreach (var b in new[] { PrevButton, ListButton, NextButton })
            {
                b.Margin = new Padding(8, 0, 8, 0);
                b.Font = Theme.F(12f, FontStyle.Bold);
                b.Padding = new Padding(20, 10, 20, 10);
                nav.Controls.Add(b);
            }
            ListButton.MinimumSize = new Size(140, 0);
            Controls.Add(nav);

            menu = new ContextMenuStrip();
            menu.Font = Theme.F(10.5f);
            frameChanged = delegate
            {
                if (IsHandleCreated && !IsDisposed)
                {
                    try { BeginInvoke((MethodInvoker)Invalidate); } catch { }
                }
            };
            fastTimer = new Timer();
            fastTimer.Interval = 250;
            fastTimer.Tick += delegate { fastTimer.Stop(); fast = false; Invalidate(); };
            edgeTimer = new Timer();
            edgeTimer.Interval = 40;
            edgeTimer.Tick += delegate
            {
                if (dragIdx < 0 && !(mode == EditMode.Space && Capture)) { edgeTimer.Stop(); return; }
                int h = View.Height, step = 0;
                if (dragMouseY < 50) step = -(50 - dragMouseY);
                else if (dragMouseY > h - 50) step = dragMouseY - (h - 50);
                if (step == 0) return;
                SetScrollY(sy + step);
                if (dragIdx >= 0) UpdateDrop();
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!filterOn) { Application.AddMessageFilter(this); filterOn = true; }
        }

        // 휠·키를 영상이나 단추 위에서 눌러도 이 화면이 받게 함
        public bool PreFilterMessage(ref Message m)
        {
            const int WM_MOUSEWHEEL = 0x020A, WM_KEYDOWN = 0x0100;
            if (m.Msg != WM_MOUSEWHEEL && m.Msg != WM_KEYDOWN) return false;
            if (IsDisposed || !Visible || !IsHandleCreated) return false;
            var form = FindForm();
            if (form == null || Form.ActiveForm != form) return false;
            if (fullBox != null)
            {
                if (m.Msg == WM_MOUSEWHEEL) return true;
                var k = (Keys)(int)m.WParam.ToInt64();
                if (k == Keys.Escape) { ToggleVideoFull(fullBox); return true; }
                if (k == Keys.Left) { fullBox.SeekBy(-5); return true; }
                if (k == Keys.Right) { fullBox.SeekBy(5); return true; }
                if (k == Keys.Space) { fullBox.TogglePlay(); return true; }
                return false;
            }
            var c = Control.FromChildHandle(m.HWnd);
            if (c == null || c == this || !IsMine(c)) return false;
            if (m.Msg == WM_MOUSEWHEEL)
            {
                long wp = m.WParam.ToInt64(), lp = m.LParam.ToInt64();
                int delta = (short)((wp >> 16) & 0xFFFF);
                var screen = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
                HandleWheel(PointToClient(screen), delta);
                return true;
            }
            // 영상에 손이 간 뒤 키보드: ← → 5초, 스페이스 재생·멈춤
            var box = FindBox(c);
            if (box == null) return false;
            var key = (Keys)(int)m.WParam.ToInt64();
            if (key == Keys.Left) { box.SeekBy(-5); return true; }
            if (key == Keys.Right) { box.SeekBy(5); return true; }
            if (key == Keys.Space) { box.TogglePlay(); return true; }
            return false;
        }

        bool IsMine(Control c)
        {
            for (var p = c; p != null; p = p.Parent) if (p == this) return true;
            return false;
        }

        static VideoBox FindBox(Control c)
        {
            for (var p = c; p != null; p = p.Parent) { var b = p as VideoBox; if (b != null) return b; }
            return null;
        }

        public float Zoom { get { return zoom; } }

        Rectangle View
        {
            get
            {
                int w = ClientSize.Width - vbar.Width;
                int h = ClientSize.Height - (hbar.Visible ? hbar.Height : 0);
                return new Rectangle(0, 0, Math.Max(1, w), Math.Max(1, h));
            }
        }

        int StripLeft { get { return (contentW - dispW) / 2 - sx; } }

        // 작게 볼 때도 옆으로 옮길 수 있게: 만화 가운데가 화면 왼쪽 끝~오른쪽 끝까지 갈 수 있음 (빈 곳은 검은색)
        int MinSx { get { return Math.Min(0, contentW / 2 - View.Width); } }
        int MaxSx { get { return Math.Max(contentW - View.Width, contentW / 2); } }

        public void SetItems(List<string> paths)
        {
            ReleaseAll();
            items.Clear();
            foreach (var p in paths)
            {
                var it = new Item();
                it.Path = p;
                it.Kind = Media.KindOf(p);
                if (it.Kind == Kind.Video) it.Natural = Media.VideoSize(p);
                else
                {
                    try { it.Natural = Pics.ReadSize(p); } catch { it.Natural = new Size(800, 200); }
                }
                if (it.Natural.Width <= 0 || it.Natural.Height <= 0) it.Natural = new Size(800, 200);
                it.Edited = it.Kind == Kind.Image && Edits.HasAny(p);
                items.Add(it);
            }
            Relayout();
        }

        void Relayout()
        {
            var v = View;
            int baseW = Math.Max(100, Math.Min(MaxBase, v.Width - 40));
            dispW = Math.Max(40, (int)Math.Round(baseW * zoom));
            int gap = (int)Math.Round(layout.Gap * LScale);
            inset = layout.Paper ? gap : 0;
            int innerW = InnerW;
            int y = layout.Paper ? gap : 0;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (i > 0) y += gap;
                y += (int)Math.Round(layout.ExtraOf(it.Path) * LScale);
                int h = Math.Max(1, (int)Math.Round((double)it.Natural.Height * innerW / it.Natural.Width));
                if (it.Kind == Kind.Video)
                {
                    int cap = Math.Max(240, (int)((v.Height - 40) * zoom));
                    if (h > cap) h = cap;
                }
                it.Top = y;
                it.Height = h;
                y += h;
            }
            if (layout.Paper && items.Count > 0) y += gap;
            paperBottom = y;
            navTop = items.Count == 0 ? 40 : y + 70;
            contentH = navTop + NavH;
            contentW = Math.Max(v.Width, dispW + 40);
            bool needH = contentW > v.Width && fullBox == null;
            if (hbar.Visible != needH) hbar.Visible = needH;
            UpdateBars();
            PositionChildren();
            Invalidate();
        }

        void UpdateBars()
        {
            var v = View;
            int maxY = Math.Max(0, contentH - v.Height);
            int maxX = Math.Max(0, contentW - v.Width);
            sy = Math.Min(Math.Max(0, sy), maxY);
            sx = Math.Min(Math.Max(MinSx, sx), MaxSx);
            updatingBars = true;
            try
            {
                if (maxY > 0)
                {
                    vbar.Minimum = 0;
                    vbar.Maximum = contentH - 1;
                    vbar.LargeChange = v.Height;
                    vbar.SmallChange = 60;
                    vbar.Enabled = true;
                }
                else { vbar.Maximum = 0; vbar.LargeChange = 1; vbar.Enabled = false; }
                vbar.Value = sy;
                if (maxX > 0)
                {
                    hbar.Minimum = 0;
                    hbar.Maximum = contentW - 1;
                    hbar.LargeChange = v.Width;
                    hbar.SmallChange = 60;
                    hbar.Enabled = true;
                }
                else { hbar.Maximum = 0; hbar.LargeChange = 1; hbar.Enabled = false; }
                hbar.Value = Math.Min(Math.Max(0, sx), maxX);
            }
            finally { updatingBars = false; }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (vbar != null) Relayout();
        }

        public void SetScrollY(int y)
        {
            int max = Math.Max(0, contentH - View.Height);
            y = Math.Min(Math.Max(0, y), max);
            sy = y;
            updatingBars = true;
            try { if (vbar.Enabled && y <= vbar.Maximum) vbar.Value = y; } finally { updatingBars = false; }
            AfterScroll();
        }

        public void SetScrollX(int x)
        {
            x = Math.Min(Math.Max(MinSx, x), MaxSx);
            sx = x;
            updatingBars = true;
            try { if (hbar.Enabled) hbar.Value = Math.Min(Math.Max(0, x), Math.Max(0, contentW - View.Width)); } finally { updatingBars = false; }
            AfterScroll();
        }

        void AfterScroll()
        {
            PositionChildren();
            Invalidate();
        }

        public void ScrollToLast()
        {
            if (items.Count == 0) return;
            SetScrollY(items[items.Count - 1].Top);
        }

        // 100% 크기 + 가운데로
        public void ResetView()
        {
            var v = View;
            ZoomAt(1f, new Point(v.Width / 2, v.Height / 2));
            SetScrollX((contentW - v.Width) / 2);
            if (ZoomChanged != null) ZoomChanged();
        }

        // 마우스가 가리키는 곳을 기준으로 확대·축소
        public void ZoomAt(float z, Point p)
        {
            z = Math.Max(MinZoom, Math.Min(MaxZoom, z));
            if (Math.Abs(z - zoom) < 0.001f) return;
            double ry = (p.Y + sy) / (double)Math.Max(1, dispW);
            double rx = (p.X - StripLeft) / (double)Math.Max(1, dispW);
            zoom = z;
            fast = true;
            fastTimer.Stop();
            fastTimer.Start();
            Relayout();
            SetScrollY((int)Math.Round(ry * dispW - p.Y));
            SetScrollX((int)Math.Round(rx * dispW + (contentW - dispW) / 2.0 - p.X));
            if (ZoomChanged != null) ZoomChanged();
        }

        public bool IsVideoFull { get { return fullBox != null; } }

        // 유튜브 재생기 위에서 굴린 휠 (화면 좌표로 옴)
        public void WheelFromOutside(Point screen, int delta)
        {
            if (IsDisposed || fullBox != null) return;
            HandleWheel(PointToClient(screen), delta);
        }

        void HandleWheel(Point p, int delta)
        {
            if ((ModifierKeys & Keys.Control) != 0)
                ZoomAt((float)(zoom * Math.Pow(1.1, delta / 120.0)), p);   // 위로 = 확대, 아래로 = 축소
            else if ((ModifierKeys & Keys.Shift) != 0)
                SetScrollX(sx - delta * 3 / 2);
            else
                SetScrollY(sy - delta * 3 / 2);                            // 한 칸에 180 픽셀 정도
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            HandleWheel(e.Location, e.Delta);
            var he = e as HandledMouseEventArgs;
            if (he != null) he.Handled = true;
        }

        // 왼쪽 클릭으로 끌면 보고 싶은 쪽으로 옮김
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && mode != EditMode.None)
            {
                int hi = HitTest(e.Location);
                if (hi < 0) return;
                dragMouseY = e.Y;
                if (mode == EditMode.Order)
                {
                    dragIdx = hi;
                    dragGrabY = e.Y + sy - items[hi].Top;
                    UpdateDrop();
                }
                else
                {
                    dragIdx = -1;
                    spaceIdx = hi;
                    spaceStartY = e.Y;
                    spaceStartExtra = layout.ExtraOf(items[hi].Path);
                }
                Capture = true;
                Cursor = mode == EditMode.Order ? Cursors.Hand : Cursors.SizeNS;
                edgeTimer.Start();
                Invalidate();
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                panning = true;
                panStart = e.Location;
                panSx = sx;
                panSy = sy;
                Capture = true;
                Cursor = Cursors.SizeAll;
                return;
            }
            if (e.Button != MouseButtons.Right) return;
            int idx = HitTest(e.Location);
            if (idx < 0) return;
            var it = items[idx];
            string path = it.Path;
            menu.Items.Clear();
            if (FolderScene.Is(path))
            {
                menu.Items.Add("폴더 열기", null, delegate { Act("openfolder", idx, path); });
                menu.Items.Add("폴더 그림 바꾸기… (다른 그림 고르기)", null, delegate { Act("folderimg", idx, path); });
                if (FolderScene.Load(path).Image != null) menu.Items.Add("기본 폴더 그림으로 되돌리기", null, delegate { Act("folderdefault", idx, path); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("이 폴더 장면 지우기 (진짜 폴더는 그대로)", null, delegate { if (DeleteRequested != null) DeleteRequested(idx, path); });
                menu.Show(this, e.Location);
                return;
            }
            if (it.Kind == Kind.Image)
            {
                menu.Items.Add("그림 고치기 (브러시·자막·도형)", null, delegate { if (EditRequested != null) EditRequested(idx, path); });
                menu.Items.Add("구글 이미지 번역 열기 (그림이 복사돼요)", null, delegate { if (GoogleImageRequested != null) GoogleImageRequested(idx, path); });
                menu.Items.Add("번역된 그림으로 바꾸기… (받은 파일 고르기)", null, delegate { if (ReplaceRequested != null) ReplaceRequested(idx, path); });
            }
            else if (it.Kind == Kind.Gif)
            {
                var mi = new ToolStripMenuItem("움직이는 그림은 고칠 수 없어요");
                mi.Enabled = false;
                menu.Items.Add(mi);
            }
            if (Links.IsLink(path))
            {
                menu.Items.Add(new ToolStripSeparator());
                if (Links.Missing(path)) { var miss = new ToolStripMenuItem("연결한 파일을 찾을 수 없어요 (외장 하드가 꽂혀 있나요?)"); miss.Enabled = false; menu.Items.Add(miss); }
                else menu.Items.Add("보관함으로 가져오기 (복사해서 넣기)", null, delegate { Act("import", idx, path); });
                menu.Items.Add("원래 파일이 있는 폴더 열기", null, delegate { Act("open", idx, path); });
            }
            else menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("다운로드 (내 컴퓨터에 저장)…", null, delegate { Act("save", idx, path); });
            menu.Items.Add(Links.IsLink(path) ? "이 연결 지우기 (원래 파일은 그대로)" : "이 그림 지우기 (휴지통으로)", null, delegate { if (DeleteRequested != null) DeleteRequested(idx, path); });
            if (mode != EditMode.None)
            {
                menu.Items.Add(new ToolStripSeparator());
                if (layout.Border > 0)
                {
                    bool has = layout.HasBorder(path);
                    menu.Items.Add(has ? "이 그림만 칸 테두리 빼기" : "이 그림에 칸 테두리 다시 넣기", null, delegate
                    {
                        string nm = System.IO.Path.GetFileName(path);
                        if (has) layout.NoBorder.Add(nm); else layout.NoBorder.Remove(nm);
                        Invalidate();
                        if (LayoutChanged != null) LayoutChanged();
                    });
                }
                if (layout.ExtraOf(path) > 0)
                    menu.Items.Add("이 그림 위에 만든 빈 공간 없애기", null, delegate
                    {
                        layout.SetExtra(path, 0);
                        Relayout();
                        if (LayoutChanged != null) LayoutChanged();
                    });
            }
            menu.Show(this, e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (mode != EditMode.None && Capture)
            {
                dragMouseY = e.Y;
                if (dragIdx >= 0) { UpdateDrop(); Invalidate(); }
                else if (spaceIdx >= 0)
                {
                    int add = (int)Math.Round((e.Y - spaceStartY) / Math.Max(0.01, LScale));
                    layout.SetExtra(items[spaceIdx].Path, Math.Max(0, spaceStartExtra + add));
                    Relayout();
                }
                return;
            }
            if (!panning) { UpdateHoverCursor(e.Location); return; }
            SetScrollX(panSx - (e.X - panStart.X));
            SetScrollY(panSy - (e.Y - panStart.Y));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (mode != EditMode.None && (dragIdx >= 0 || spaceIdx >= 0))
            {
                edgeTimer.Stop();
                Capture = false;
                Cursor = Cursors.Default;
                if (dragIdx >= 0)
                {
                    int from = dragIdx, to = dropIdx;
                    dragIdx = -1; dropIdx = -1;
                    if (to >= 0 && to != from && to != from + 1)
                    {
                        var list = Paths;
                        string moving = list[from];
                        list.RemoveAt(from);
                        list.Insert(to > from ? to - 1 : to, moving);
                        if (OrderChanged != null) OrderChanged(list);
                    }
                    Invalidate();
                }
                else
                {
                    spaceIdx = -1;
                    if (LayoutChanged != null) LayoutChanged();
                }
                return;
            }
            if (!panning) return;
            panning = false;
            Capture = false;
            Cursor = Cursors.Default;
            if (e.Button == MouseButtons.Left && Math.Abs(e.X - panStart.X) < 5 && Math.Abs(e.Y - panStart.Y) < 5)
            {
                int hi = HitTest(e.Location);
                if (hi >= 0 && FolderScene.Is(items[hi].Path)) { Act("openfolder", hi, items[hi].Path); return; }
            }
            UpdateHoverCursor(e.Location);
        }

        // 폴더 장면 위에서는 손 모양
        void UpdateHoverCursor(Point p)
        {
            if (mode != EditMode.None || panning) return;
            int hi = HitTest(p);
            var want = hi >= 0 && FolderScene.Is(items[hi].Path) ? Cursors.Hand : Cursors.Default;
            if (Cursor != want) Cursor = want;
        }

        // 끌고 있는 그림을 어디에 놓을지: 그 사이 번호 (0 = 맨 앞, Count = 맨 뒤)
        void UpdateDrop()
        {
            int y = dragMouseY + sy;
            int k = 0;
            for (int i = 0; i < items.Count; i++)
                if (y > items[i].Top + items[i].Height / 2) k = i + 1;
            dropIdx = k;
        }

        // 편집 중 표시: 번호, 빈 공간 크기
        void DrawEditMarks(Graphics g, int i, Rectangle r)
        {
            var it = items[i];
            string tag = (i + 1).ToString();
            using (var f = Theme.F(13f, FontStyle.Bold))
            {
                var sz = TextRenderer.MeasureText(tag, f);
                var br = new Rectangle(r.X + 8, r.Y + 8, sz.Width + 12, sz.Height + 6);
                using (var bg = new SolidBrush(Color.FromArgb(210, Theme.Accent))) g.FillRectangle(bg, br);
                TextRenderer.DrawText(g, tag, f, br, Color.FromArgb(30, 20, 10), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            int ex = layout.ExtraOf(it.Path);
            if (ex > 0)
            {
                int gh = (int)Math.Round(ex * LScale);
                var gr = new Rectangle(r.X, r.Y - gh, r.Width, gh);
                using (var hb = new System.Drawing.Drawing2D.HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(90, Theme.Accent), Color.Transparent))
                    g.FillRectangle(hb, gr);
                if (gh >= 20)
                    TextRenderer.DrawText(g, "빈 공간 " + ex, Theme.F(10f), gr, Theme.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            if (dragIdx == i)
                using (var dim = new SolidBrush(Color.FromArgb(150, 20, 20, 24))) g.FillRectangle(dim, r);
        }

        // 끄는 중: 놓일 자리 주황 줄 + 손에 든 그림
        void DrawDrag(Graphics g, int left)
        {
            if (dropIdx >= 0)
            {
                int y;
                if (items.Count == 0) y = 0;
                else if (dropIdx >= items.Count) y = items[items.Count - 1].Top + items[items.Count - 1].Height;
                else y = items[dropIdx].Top;
                y -= sy;
                using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, left - 20, y - 4, dispW + 40, 8);
            }
            var it = items[dragIdx];
            // 손에 든 그림은 작게 (높이 최대 240)
            int w = Math.Max(60, InnerW / 3), h = Math.Max(20, it.Height * w / Math.Max(1, InnerW));
            if (h > 240) { w = Math.Max(30, w * 240 / h); h = 240; }
            var r = new Rectangle(left + inset + (InnerW - w) / 2, dragMouseY - Math.Min(h - 10, dragGrabY * w / Math.Max(1, InnerW)), w, h);
            if (it.Cache == null && it.Source == null && it.Kind == Kind.Image)
            {
                try { it.Source = it.Edited ? Edits.Compose(it.Path) : Pics.Load(it.Path); } catch { }
            }
            Image img = it.Cache != null ? (Image)it.Cache : it.Source;
            if (img != null && it.Kind == Kind.Image)
            {
                var cm = new System.Drawing.Imaging.ColorMatrix(); cm.Matrix33 = 0.75f;
                using (var ia = new System.Drawing.Imaging.ImageAttributes())
                {
                    ia.SetColorMatrix(cm);
                    g.DrawImage(img, r, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                }
            }
            else g.FillRectangle(Brushes.DimGray, r);
            using (var p = new Pen(Theme.Accent, 3)) g.DrawRectangle(p, r);
        }

        int HitTest(Point p)
        {
            int left = StripLeft;
            if (p.X < left || p.X >= left + dispW) return -1;
            int y = p.Y + sy;
            for (int i = 0; i < items.Count; i++)
                if (y >= items[i].Top && y < items[i].Top + items[i].Height) return i;
            return -1;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Up: case Keys.Down: case Keys.Left: case Keys.Right:
                case Keys.PageUp: case Keys.PageDown: case Keys.Home: case Keys.End: case Keys.Space:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        VideoBox HoveredVideo()
        {
            foreach (var it in items) if (it.Box != null && it.Box.Started && it.Box.MouseInside) return it.Box;
            return null;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int page = Math.Max(100, View.Height - 80);
            if (e.Control && (e.KeyCode == Keys.D0 || e.KeyCode == Keys.NumPad0)) { ResetView(); e.Handled = true; return; }
            var vb = HoveredVideo();
            if (vb != null && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right))
            {
                vb.SeekBy(e.KeyCode == Keys.Left ? -5 : 5);
                e.Handled = true;
                return;
            }
            switch (e.KeyCode)
            {
                case Keys.Down: SetScrollY(sy + 90); break;
                case Keys.Up: SetScrollY(sy - 90); break;
                case Keys.Right: SetScrollX(sx + 90); break;
                case Keys.Left: SetScrollX(sx - 90); break;
                case Keys.PageDown: case Keys.Space: SetScrollY(sy + page); break;
                case Keys.PageUp: SetScrollY(sy - page); break;
                case Keys.Home: SetScrollY(0); break;
                case Keys.End: SetScrollY(contentH); break;
                default: base.OnKeyDown(e); return;
            }
            e.Handled = true;
        }

        // ── 영상 칸·끝 단추 위치 맞추기 ──
        void PositionChildren()
        {
            if (fullBox != null)
            {
                fullBox.Bounds = ClientRectangle;
                fullBox.Visible = true;
                fullBox.BringToFront();
                foreach (var it in items) if (it.Box != null && it.Box != fullBox) it.Box.Visible = false;
                return;
            }
            var v = View;
            int left = StripLeft;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it.Kind != Kind.Video) continue;
                var r = new Rectangle(left + inset, it.Top - sy, InnerW, it.Height);
                bool vis = r.Bottom > 0 && r.Top < v.Height && r.Right > 0 && r.Left < v.Width && mode == EditMode.None;
                if (vis && it.Box == null) CreateBox(it, i);
                if (it.Box != null)
                {
                    it.Box.Bounds = r;
                    if (!vis && it.Box.Visible) { it.Box.Pause(); it.Box.Visible = false; }
                    else if (vis && !it.Box.Visible) it.Box.Visible = true;
                }
            }
            nav.Location = new Point((contentW - nav.Width) / 2 - sx, navTop - sy);
            vbar.BringToFront();
            hbar.BringToFront();
        }

        void CreateBox(Item it, int index)
        {
            var b = new VideoBox(it.Path);
            b.FullToggle += ToggleVideoFull;
            var m = new ContextMenuStrip();
            m.Font = Theme.F(10.5f);
            string path = it.Path;
            string del;
            if (b.IsYouTube)
            {
                m.Items.Add("유튜브에서 열기 (인터넷 창)", null, delegate
                {
                    try { System.Diagnostics.Process.Start(YtLink.Load(path).WatchUrl); } catch { }
                });
                del = "이 유튜브 장면 지우기 (휴지통으로)";
            }
            else if (b.IsWeb)
            {
                var w = b.Web;
                m.Items.Add("인터넷 창에서 열기", null, delegate { Act("open", index, path); });
                m.Items.Add("이 사이트에 로그인하기 (나만 보기 파일을 볼 때)…", null, delegate { Act("login", index, path); });
                if (w.DownloadUrl != null)
                {
                    m.Items.Add("다운로드 (내 컴퓨터에 저장)…", null, delegate { Act("save", index, path); });
                    m.Items.Add("보관함으로 가져오기 (받아서 넣기)", null, delegate { Act("import", index, path); });
                }
                else
                {
                    var hint = new ToolStripMenuItem("받기는 장면 안 사이트의 다운로드 단추로 ('다운로드' 폴더에 저장돼요)");
                    hint.Enabled = false;
                    m.Items.Add(hint);
                }
                del = "이 링크 장면 지우기 (휴지통으로)";
            }
            else
            {
                if (Links.IsLink(path))
                {
                    if (Links.Missing(path)) { var miss = new ToolStripMenuItem("연결한 파일을 찾을 수 없어요 (외장 하드가 꽂혀 있나요?)"); miss.Enabled = false; m.Items.Add(miss); }
                    else m.Items.Add("보관함으로 가져오기 (복사해서 넣기)", null, delegate { Act("import", index, path); });
                    m.Items.Add("원래 파일이 있는 폴더 열기", null, delegate { Act("open", index, path); });
                    del = "이 연결 지우기 (원래 파일은 그대로)";
                }
                else
                {
                    m.Items.Add("영상 줄이기 (화질은 거의 그대로, 크기만 작게)…", null, delegate { Act("shrink", index, path); });
                    del = "이 영상 지우기 (휴지통으로)";
                }
                m.Items.Add("다운로드 (내 컴퓨터에 저장)…", null, delegate { Act("save", index, path); });
            }
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(del, null, delegate { if (DeleteRequested != null) DeleteRequested(index, path); });
            b.ContextMenuStrip = m;
            foreach (Control c in b.Controls) c.ContextMenuStrip = m;
            b.Disposed += delegate { m.Dispose(); };
            Controls.Add(b);
            it.Box = b;
        }

        void Act(string what, int index, string path) { if (ItemAction != null) ItemAction(what, index, path); }

        // 영상 하나를 이 화면 전체로 키우기 / 되돌리기
        public void ToggleVideoFull(VideoBox box)
        {
            if (fullBox == null)
            {
                fullBox = box;
                box.SetFullLook(true);
                vbar.Visible = false;
                hbar.Visible = false;
                nav.Visible = false;
                if (VideoFullChanged != null) VideoFullChanged(true);
                PositionChildren();
                Invalidate();
            }
            else
            {
                var b = fullBox;
                fullBox = null;
                b.SetFullLook(false);
                vbar.Visible = true;
                nav.Visible = true;
                if (VideoFullChanged != null) VideoFullChanged(false);
                Relayout();
                for (int i = 0; i < items.Count; i++)
                    if (items[i].Box == b) { SetScrollY(items[i].Top - Math.Max(0, (View.Height - items[i].Height) / 2)); break; }
            }
        }

        // ── 그리기 ──
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (fullBox != null) { g.Clear(Color.Black); return; }
            g.Clear(BackColor);
            var v = View;
            int left = StripLeft;
            if (layout.Paper && items.Count > 0)
                using (var pb = new SolidBrush(layout.BackColor)) g.FillRectangle(pb, left, -sy, dispW, paperBottom);
            int first = -1, last = -1;
            int bw = layout.Border > 0 ? Math.Max(1, (int)Math.Round(layout.Border * LScale)) : 0;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                int y = it.Top - sy;
                if (y + it.Height < 0 || y > v.Height) continue;
                if (first < 0) first = i;
                last = i;
                var r = new Rectangle(left + inset, y, InnerW, it.Height);
                if (it.Kind == Kind.Image) DrawStill(g, it, r);
                else if (it.Kind == Kind.Gif) DrawGif(g, it, r);
                else
                {
                    g.FillRectangle(Brushes.Black, r);
                    if (mode != EditMode.None)
                        TextRenderer.DrawText(g, Media.IsYouTube(it.Path) ? "▶ 유튜브" : WebLink.Is(it.Path) ? "▶ 링크" : "▶ 영상", Theme.F(14f, FontStyle.Bold), r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                if (bw > 0 && layout.HasBorder(it.Path))
                    using (var pen = new Pen(layout.BorderColor, bw))
                    {
                        pen.Alignment = PenAlignment.Inset;
                        g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                    }
                if (mode != EditMode.None) DrawEditMarks(g, i, r);
            }
            if (dragIdx >= 0) DrawDrag(g, left);
            if (items.Count > 0 && EndText.Length > 0)
            {
                var er = new Rectangle(left, navTop - 56 - sy, dispW, 36);
                TextRenderer.DrawText(g, EndText, Theme.F(12f), er, Theme.SubText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            Evict(first, last);
        }

        static void DrawBroken(Graphics g, Rectangle r, string text)
        {
            g.FillRectangle(Brushes.DimGray, r);
            TextRenderer.DrawText(g, text, Theme.F(11f), r, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
        }

        void DrawStill(Graphics g, Item it, Rectangle r)
        {
            if (it.Cache != null && it.CacheW == r.Width && !fast) { g.DrawImageUnscaled(it.Cache, r.X, r.Y); return; }
            if (it.Source == null)
            {
                try { it.Source = it.Edited ? Edits.Compose(it.Path) : Pics.Load(it.Path); } catch { it.Source = null; }
            }
            if (it.Source == null) { DrawBroken(g, r, Links.Missing(it.Path) ? Links.MissingText(it.Path) : "그림을 열 수 없어요"); return; }
            if (fast)
            {
                // 확대·축소 중에는 빠르게, 멈추면 곱게 다시 그림
                g.InterpolationMode = InterpolationMode.Low;
                g.DrawImage(it.Cache != null ? (Image)it.Cache : it.Source, r);
                g.InterpolationMode = InterpolationMode.Default;
                return;
            }
            if (it.Cache != null) it.Cache.Dispose();
            it.Cache = Pics.Scale(it.Source, r.Width, r.Height);
            it.CacheW = r.Width;
            g.DrawImageUnscaled(it.Cache, r.X, r.Y);
        }

        void DrawGif(Graphics g, Item it, Rectangle r)
        {
            if (it.Anim == null)
            {
                try
                {
                    it.AnimStream = new MemoryStream(File.ReadAllBytes(Links.Real(it.Path)));
                    it.Anim = Image.FromStream(it.AnimStream);
                }
                catch { DrawBroken(g, r, Links.Missing(it.Path) ? Links.MissingText(it.Path) : "그림을 열 수 없어요"); return; }
            }
            if (!it.Animating && ImageAnimator.CanAnimate(it.Anim))
            {
                ImageAnimator.Animate(it.Anim, frameChanged);
                it.Animating = true;
            }
            ImageAnimator.UpdateFrames(it.Anim);
            g.InterpolationMode = fast ? InterpolationMode.Low : InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(it.Anim, r);
            g.InterpolationMode = InterpolationMode.Default;
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }

        // 화면에서 멀리 벗어난 것은 메모리에서 내림
        void Evict(int first, int last)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (first >= 0 && i >= first - 2 && i <= last + 2) continue;
                Unload(items[i], false);
            }
        }

        void Unload(Item it, bool boxes)
        {
            if (it.Cache != null) { it.Cache.Dispose(); it.Cache = null; }
            if (it.Source != null) { it.Source.Dispose(); it.Source = null; }
            if (it.Anim != null)
            {
                if (it.Animating) { ImageAnimator.StopAnimate(it.Anim, frameChanged); it.Animating = false; }
                it.Anim.Dispose(); it.Anim = null;
            }
            if (it.AnimStream != null) { it.AnimStream.Dispose(); it.AnimStream = null; }
            if (boxes && it.Box != null)
            {
                Controls.Remove(it.Box);
                it.Box.Dispose();
                it.Box = null;
            }
        }

        public void ReleaseAll()
        {
            foreach (var it in items) Unload(it, true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (filterOn) { Application.RemoveMessageFilter(this); filterOn = false; }
                ReleaseAll();
                fastTimer.Dispose();
                menu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
