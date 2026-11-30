using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;

namespace QibaiDesktop
{
    // The panel has its own tool window. Native child controls keep keyboard,
    // screen-reader and ordinary mouse interaction on the same code path.
    sealed class TaskPanel : Form
    {
        const int PanelWidth = 278, MaxRows = 4;
        readonly ChromePalette colors;
        readonly Label heading, count, taskTitle;
        readonly Label localSource, macTitle, macStatus, macDetail, macSync;
        readonly TaskRow[] rows = new TaskRow[MaxRows];
        readonly QuotaRow[] quotas = new QuotaRow[2];
        readonly ActionButton hide, smaller, larger, more;
        readonly VScrollBar scroll = new VScrollBar();
        Font regular, strong, small, headerFont;
        bool english, initialized, updating, dirty = true;
        string petName;
        float scale = 1;
        int heightDip, firstLineY, separator1, macBottom, separator2, quotaY, footerY, visibleRows;
        string macName, macState, macSummary = "", macTransport = "";
        DateTimeOffset? macLastSynced;
        bool macOnline;
        CodexActivity.View activity;
        WeeklyUsage.View usage;
        public event Action<string> Chosen;
        public string QaImageFile;

        public TaskPanel(ChromePalette palette)
        {
            colors = palette;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = colors.Paper;
            DoubleBuffered = true;
            KeyPreview = true;
            AccessibleRole = AccessibleRole.Pane;
            heading = MakeLabel("petName", colors.Text);
            count = MakeLabel("planCount", colors.Muted, true);
            taskTitle = MakeLabel("taskTitle", colors.Text);
            localSource = MakeLabel("localSource", colors.Muted, true);
            macTitle = MakeLabel("macTitle", colors.Text);
            macStatus = MakeLabel("macState", colors.Muted, true);
            macDetail = MakeLabel("macDetail", colors.Text);
            macDetail.TextAlign = ContentAlignment.TopLeft;
            macSync = MakeLabel("macLastSynced", colors.Muted);
            for (int i = 0; i < rows.Length; i++) {
                rows[i] = new TaskRow(colors) { Name = "step" + (i + 1), TabStop = false };
                Controls.Add(rows[i]);
            }
            for (int i = 0; i < quotas.Length; i++) {
                var row = new QuotaRow();
                string name = i == 0 ? "fiveHour" : "weekly";
                row.Name = MakeLabel(name + "Label", colors.Text);
                row.Reset = MakeLabel(name + "Reset", colors.Muted);
                row.Left = MakeLabel(name + "Remaining", colors.Text, true);
                quotas[i] = row;
            }
            scroll.Name = "planScroll";
            scroll.ValueChanged += delegate { if (!updating) { RefreshRows(); dirty = true; SavePreview(); } };
            Controls.Add(scroll);
            hide = AddButton("hide", "tray");
            smaller = AddButton("smaller", "minus");
            larger = AddButton("larger", "plus");
            more = AddButton("menu", "more");
            SetFonts();
            SetData(false, null, null, true, true);
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x80; p.ClassStyle |= 0x20000; return p; }
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape) { Choose("dismiss"); return true; }
            if ((key == Keys.PageDown || key == Keys.PageUp) && scroll.Visible) {
                ScrollBy(key == Keys.PageDown ? visibleRows : -visibleRows);
                return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (scroll.Visible) { ScrollBy(e.Delta < 0 ? 1 : -1); return; }
            base.OnMouseWheel(e);
        }
        void ScrollBy(int by)
        {
            scroll.Value = Math.Max(0, Math.Min(scroll.Maximum - scroll.LargeChange + 1, scroll.Value + by));
        }
        Label MakeLabel(string id, Color ink, bool right = false)
        {
            var label = new Label { Name = id, UseMnemonic = false, AutoEllipsis = true,
                AutoSize = false, Margin = Padding.Empty, BackColor = colors.Paper, ForeColor = ink,
                TextAlign = right ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft };
            Controls.Add(label);
            return label;
        }
        ActionButton AddButton(string id, string glyph)
        {
            var button = new ActionButton(colors, glyph) { Name = id, TabIndex = Controls.Count };
            button.Click += delegate { Choose(id); };
            Controls.Add(button);
            return button;
        }
        void Choose(string id) { if (Chosen != null) Chosen(id); }
        string T(string zh, string en) { return english ? en : zh; }
        public void SetPetName(string name, bool en)
        {
            if (petName == name && english == en) return;
            petName = name;
            if (english != en) {
                SetData(en, activity, usage, smaller.Enabled, larger.Enabled);
                return;
            }
            UpdatePetHeading();
            dirty = true;
            SavePreview();
        }
        void UpdatePetHeading()
        {
            string name = petName ?? T("绮白","Qibai");
            string title = name;
            var task = activity == null ? null : activity.Task;
            if (task != null && task.Steps.Length > 0) {
                if (task.State == "completed") title += T(" · 已完成"," · Done");
                else if (task.State == "interrupted") title += T(" · 已中断"," · Stopped");
            }
            heading.Text = heading.AccessibleName = title;
            Text = AccessibleName = name + T(" · 任务面板"," · Task panel");
        }
        int P(int n) { return (int)Math.Round(n * scale); }
        void Put(Control c, int x, int y, int width, int height)
        {
            c.Bounds = Rectangle.FromLTRB(P(x),P(y),P(x+width),P(y+height));
        }
        public void SetRemote(string displayName, string state, string summary, DateTimeOffset? lastSynced, bool online, string transport = "")
        {
            summary = (summary ?? "").Trim();
            if (macName == displayName && macState == state && macSummary == summary && macLastSynced == lastSynced && macOnline == online && macTransport == transport) return;
            macName = displayName;
            macState = state;
            macSummary = summary;
            macLastSynced = lastSynced;
            macOnline = online;
            macTransport = transport;
            Arrange();
            dirty = true;
            Invalidate();
            SavePreview();
        }
        public void SetData(bool en, CodexActivity.View current, WeeklyUsage.View limits, bool canShrink, bool canGrow)
        {
            if (initialized && en == english && current == activity && limits == usage &&
                smaller.Enabled == canShrink && larger.Enabled == canGrow) return;
            bool changedLanguage = !initialized || en != english;
            bool resetScroll = activity == null || current == null ||
                (activity.Task == null || current.Task == null ? activity.Task != current.Task :
                    !String.Equals(activity.Task.Title, current.Task.Title, StringComparison.Ordinal));
            int activeStep = CurrentStep(current);
            bool followStep = resetScroll || activeStep != CurrentStep(activity);
            english = en; activity = current; usage = limits;
            if (changedLanguage) {
                hide.SetLabel(T("隐藏到托盘", "Hide to tray"), T("隐藏到托盘", "Hide"));
                smaller.SetLabel(T("缩小", "Shrink"), "");
                larger.SetLabel(T("放大", "Enlarge"), "");
                more.SetLabel(T("更多选项", "More options"), T("更多", "More"));
                scroll.AccessibleName = T("滚动任务清单", "Scroll task steps");
                quotas[0].Name.Text = T("5 小时", "5 hours");
                quotas[1].Name.Text = T("每周", "Weekly");
            }
            smaller.Enabled = canShrink; larger.Enabled = canGrow;
            SetQuota(quotas[0], limits == null ? -1 : limits.FiveHourRemainingPercent,
                limits == null ? null : limits.FiveHourResetsAtUtc, false);
            SetQuota(quotas[1], limits == null ? -1 : limits.RemainingPercent,
                limits == null ? null : limits.ResetsAtUtc, true);
            updating = true;
            if (resetScroll) scroll.Value = 0;
            Arrange(followStep ? activeStep : -1);
            updating = false;
            initialized = true; dirty = true;
            Invalidate();
            SavePreview();
        }
        public void RefreshTheme()
        {
            Arrange();
            dirty = true;
            Invalidate(true);
            SavePreview();
        }
        void SetQuota(QuotaRow row, int percent, DateTimeOffset? reset, bool weekly)
        {
            row.Percent = percent;
            row.Left.Text = percent >= 0 ? T("剩余 " + percent + "%", percent + "% left") : "—";
            row.Left.AccessibleName = row.Name.Text + " " + (percent >= 0 ? row.Left.Text : T("暂无额度数据", "Allowance unavailable"));
            string resetText = "";
            if (percent >= 0 && reset.HasValue) {
                DateTimeOffset local = reset.Value.ToLocalTime();
                bool includeDate = weekly || local.Date != DateTime.Today;
                string when = local.ToString(includeDate ? (english ? "d MMM HH:mm" : "M/d HH:mm") : "HH:mm",
                    english ? CultureInfo.GetCultureInfo("en-GB") : CultureInfo.GetCultureInfo("zh-CN"));
                resetText = T(when + " 重置", "Resets " + when);
            } else if (percent < 0) {
                resetText = usage == null || usage.State == "loading" ? T("读取中…", "Loading…") : T("暂无数据", "Unavailable");
            }
            row.Reset.Text = resetText;
        }
        static int CurrentStep(CodexActivity.View view)
        {
            if (view == null || view.Task == null) return -1;
            var steps = view.Task.Steps;
            for (int i = 0; i < steps.Length; i++)
                if (steps[i].Status == "in_progress") return i;
            return -1;
        }
        void Arrange(int follow = -1)
        {
            SuspendLayout();
            var task = activity == null ? null : activity.Task;
            int steps = task == null ? 0 : task.Steps.Length;
            UpdatePetHeading();
            count.Text = steps > 0 ? task.Completed + "/" + steps : "";
            count.AccessibleName = steps > 0 ? T("已完成 " + count.Text, count.Text + " completed") : "";
            Put(heading, 14, 11, macName == null ? 186 : 136, 23); Put(count, 210, 12, 54, 20);
            bool hasTitle = task != null && !String.IsNullOrWhiteSpace(task.Title);
            taskTitle.Visible = hasTitle;
            int listTop = steps > 0 ? 45 : 39;
            if (hasTitle) {
                taskTitle.Text = task.Title; Put(taskTitle, 14, listTop, 248, 20);
                listTop += 22;
            }
            firstLineY = listTop;
            visibleRows = Math.Min(MaxRows, Math.Max(1, steps));
            bool overflow = steps > MaxRows;
            scroll.Visible = overflow;
            if (overflow) {
                scroll.Maximum = steps - 1; scroll.LargeChange = MaxRows; scroll.SmallChange = 1;
                scroll.Value = Math.Min(scroll.Value, steps - MaxRows);
                if (follow >= 0 && (follow < scroll.Value || follow >= scroll.Value + MaxRows))
                    scroll.Value = Math.Max(0, Math.Min(steps - MaxRows, follow - 1));
                Put(scroll, 250, listTop, 14, visibleRows * 21);
            } else scroll.Value = 0;
            RefreshRows();
            separator1 = listTop + visibleRows * 21 + 7;
            macBottom = ArrangeRemote(separator1);
            quotaY = macBottom + 8;
            for (int i=0; i<quotas.Length; i++) {
                int y = quotaY + 37*i;
                quotas[i].Left.ForeColor = quotas[i].Percent >= 0 ? colors.ThemeInk : colors.Muted;
                Put(quotas[i].Name, 14, y, 49, 20);
                Put(quotas[i].Reset, 65, y, 129, 20);
                Put(quotas[i].Left, 192, y, 72, 20);
            }
            separator2 = quotaY + 74;
            footerY = separator2 + 9;
            Put(hide, 14, footerY, 83, 29);
            Put(smaller, 104, footerY, 32, 29); Put(larger, 138, footerY, 32, 29);
            Put(more, 177, footerY, 87, 29);
            heightDip = footerY + 40;
            ClientSize = new Size(P(PanelWidth), P(heightDip));
            ResumeLayout(false);
        }
        string MacStatusText()
        {
            switch (macState) {
                case "working": return T("处理中", "Working");
                case "completed": return T("已完成", "Done");
                case "interrupted": return T("已中断", "Stopped");
                case "failed": return T("出错", "Failed");
                case "idle": return T("待命", "Idle");
                default: return T("等待状态", "Awaiting status");
            }
        }
        int ArrangeRemote(int top)
        {
            bool enabled = macName != null;
            localSource.Visible = macTitle.Visible = macStatus.Visible = enabled;
            if (!enabled) { macSync.Visible = macDetail.Visible = false; return top; }
            localSource.Text = "Windows";
            localSource.AccessibleName = T("本机 Windows", "Local Windows");
            Put(localSource, 154, 12, 54, 20);
            macTitle.Text = "Mac · " + macName;
            macStatus.Text = macOnline ? MacStatusText() :
                (macLastSynced.HasValue ? T("离线", "Offline") : T("等待连接", "Connecting"));
            macStatus.ForeColor = macOnline && macState == "working" ? colors.ThemeInk : colors.Muted;
            macStatus.AccessibleName = macTitle.Text + " · " + macStatus.Text;
            Put(macTitle, 14, top + 7, 174, 19);
            Put(macStatus, 190, top + 7, 74, 19);
            int y = top + 28;
            macDetail.Visible = macSummary.Length != 0;
            if (macSummary.Length != 0) {
                macDetail.Text = macSummary;
                macDetail.AccessibleName = T("Mac 最近动态", "Latest Mac activity") + " · " + macSummary;
                var measured = TextRenderer.MeasureText(macSummary, regular, new Size(P(250),int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
                int h = measured.Height > P(17) ? 35 : 18;
                Put(macDetail,14,y,250,h);
                y += h;
            }
            macSync.Visible = macLastSynced.HasValue;
            if (macLastSynced.HasValue) {
                string when = macLastSynced.Value.ToLocalTime().ToString(english ? "d MMM HH:mm" : "M/d HH:mm",
                    CultureInfo.GetCultureInfo(english ? "en-GB" : "zh-CN"));
                macSync.Text = T("上次同步 ", "Last synced ") + when;
                if (macOnline && macTransport.Length != 0)
                    macSync.Text += " · " + (macTransport=="lan" ? T("局域网","LAN") :
                        macTransport=="relay" ? T("加密中继","Relay") : "OneDrive");
                if (!macOnline && macState != "unknown" && macState.Length > 0)
                    macSync.Text += T(" · 当时", " · ") + MacStatusText();
                macSync.AccessibleName = macSync.Text;
                Put(macSync,14,y,250,17);
                y += 17;
            }
            return y + 7;
        }
        void RefreshRows()
        {
            var task = activity == null ? null : activity.Task;
            int steps = task == null ? 0 : task.Steps.Length;
            for (int i=0; i<rows.Length; i++) {
                var row = rows[i];
                row.Visible = i < visibleRows;
                if (i >= visibleRows) continue;
                int index = (steps > MaxRows ? scroll.Value : 0) + i;
                string status, text;
                if (steps > 0) {
                    var step = task.Steps[index];
                    status = step.Status; text = step.Text;
                    if (status == "in_progress" && task.State != "working") status = "last";
                } else {
                    status = task == null ? "" : task.State;
                    if (status == "working")
                        text = activity.ActiveCount > 1 ? T(activity.ActiveCount + " 项 Codex 任务进行中", activity.ActiveCount + " active Codex tasks") : T("Codex 正在处理", "Codex is working");
                    else if (status == "completed") text = T("Codex 任务已完成", "Codex task completed");
                    else if (status == "interrupted") text = T("Codex 任务已中断", "Codex task interrupted");
                    else text = activity != null && activity.Available ? T("暂无进行中的任务", "No active tasks") : T("尚未连接 Codex", "Codex unavailable");
                }
                bool current = status == "in_progress" || status == "working";
                string state = current ? T("进行中", "In progress") : status == "completed" ? T("已完成", "Completed") :
                    status == "pending" ? T("待处理", "Pending") : status == "last" ? T("最后处理的步骤","Last active step") : "";
                row.UpdateRow(text, status, scale, current ? strong : regular);
                row.AccessibleName = state.Length == 0 ? text : state + " · " + text;
                Put(row, 14, firstLineY + i * 21, steps > MaxRows ? 230 : 250, 21);
            }
        }
        void SetFonts()
        {
            Font oldRegular = regular, oldStrong = strong, oldSmall = small, oldHeader = headerFont;
            regular = new Font("Microsoft YaHei UI", 12f*scale, FontStyle.Regular, GraphicsUnit.Pixel);
            strong = new Font(regular, FontStyle.Bold);
            small = new Font("Microsoft YaHei UI", 10.5f*scale, FontStyle.Regular, GraphicsUnit.Pixel);
            headerFont = new Font("Microsoft YaHei UI", 14f*scale, FontStyle.Bold, GraphicsUnit.Pixel);
            heading.Font = headerFont; count.Font = regular; taskTitle.Font = strong;
            localSource.Font = macSync.Font = macStatus.Font = small;
            macTitle.Font = strong;
            macDetail.Font = regular;
            foreach (var row in quotas) { row.Name.Font = regular; row.Left.Font = regular; row.Reset.Font = small; }
            foreach (var row in rows) row.Font = regular;
            foreach (var button in new[]{ hide, smaller, larger, more }) { button.Font = regular; button.ScaleFactor = scale; }
            if (oldRegular != null) { oldRegular.Dispose(); oldStrong.Dispose(); oldSmall.Dispose(); oldHeader.Dispose(); }
        }
        public void Place(Form owner, Rectangle anchor, Rectangle area, float dpi)
        {
            if (Math.Abs(scale - dpi) > .005f) {
                scale = dpi; SetFonts(); Arrange(); dirty = true;
            }
            int gap = P(6);
            int center = anchor.Left + (anchor.Width - Width)/2;
            Point pos;
            if (anchor.Top - gap - Height >= area.Top)
                pos = new Point(center, anchor.Top - gap - Height);
            else if (anchor.Bottom + gap + Height <= area.Bottom)
                pos = new Point(center, anchor.Bottom + gap);
            else {
                int rightRoom = area.Right - anchor.Right, leftRoom = anchor.Left - area.Left;
                pos = new Point(rightRoom >= leftRoom ? anchor.Right+gap : anchor.Left-Width-gap,
                    anchor.Top + (anchor.Height - Height)/2);
            }
            pos.X = Math.Max(area.Left, Math.Min(area.Right - Width, pos.X));
            pos.Y = Math.Max(area.Top, Math.Min(area.Bottom - Height, pos.Y));
            if (Location != pos) Location = pos;
            if (!Visible) { Show(owner); dirty = true; }
            SavePreview();
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width < 2 || Height < 2) return;
            using (var path = ChromePalette.Round(0, 0, Width, Height, Math.Max(5, P(13)))) {
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias; g.ScaleTransform(scale,scale);
            using (var border = new Pen(colors.Line)) {
                using (var path = ChromePalette.Round(.5f,.5f,Width/scale-1,Height/scale-1,13))
                    g.DrawPath(border,path);
                g.DrawLine(border,14,separator1+.5f,264,separator1+.5f);
                if (macName != null) g.DrawLine(border,14,macBottom+.5f,264,macBottom+.5f);
                g.DrawLine(border,14,separator2+.5f,264,separator2+.5f);
            }
            var task = activity == null ? null : activity.Task;
            if (task != null && task.Steps.Length > 0)
                Progress(g,37,4,100.0*task.Completed/task.Steps.Length);
            for (int i=0; i<quotas.Length; i++) Progress(g,quotaY+i*37+23,5,quotas[i].Percent);
        }
        void Progress(Graphics g, int y, int thickness, double percent)
        {
            using (var bg = new SolidBrush(colors.ThemeTrack))
            using (var path = ChromePalette.Round(14,y,250,thickness,thickness/2f)) g.FillPath(bg,path);
            if (percent <= 0) return;
            float width = (float)(250*Math.Min(100,percent)/100);
            using (var ink = new SolidBrush(colors.ThemeMeter))
            using (var path = ChromePalette.Round(14,y,width,thickness,thickness/2f)) g.FillPath(ink,path);
        }
        void SavePreview()
        {
            if (!dirty || !Visible || updating) return;
            dirty = false;
            if (QaImageFile == null || Width < 2 || Height < 2) return;
            using (var bitmap = new Bitmap(Width,Height)) {
                DrawToBitmap(bitmap,new Rectangle(Point.Empty,Size));
                bitmap.Save(QaImageFile,ImageFormat.Png);
            }
        }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && regular != null) {
                regular.Dispose(); strong.Dispose(); small.Dispose(); headerFont.Dispose();
            }
        }
        sealed class QuotaRow { public Label Name, Reset, Left; public int Percent; }

        sealed class TaskRow : Label
        {
            readonly ChromePalette colors;
            string status = "";
            float factor = 1;
            public TaskRow(ChromePalette colors)
            {
                this.colors = colors; AutoSize = false; AutoEllipsis = true; UseMnemonic = false;
                TextAlign = ContentAlignment.MiddleLeft; BackColor = colors.Paper;
                AccessibleRole = AccessibleRole.ListItem;
            }
            public void UpdateRow(string text,string state,float scale,Font font)
            {
                Text = text; Font = font; factor = scale; status = state;
                bool current = state == "in_progress" || state == "working";
                ForeColor = current ? colors.ThemeInk : colors.Muted;
                Padding = new Padding((int)Math.Round(16*scale),0,0,0);
                Invalidate();
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias; g.ScaleTransform(factor,factor);
                float cy = Height/(2*factor);
                if (status == "completed") { ChromePalette.Glyph(g,"check",5.5f,cy,.63f,colors.ThemeInk); return; }
                if (status == "in_progress" || status == "working") {
                    using (var brush = new SolidBrush(colors.ThemeMeter)) g.FillEllipse(brush,1,cy-4,8,8);
                } else {
                    using (var pen = new Pen(colors.Line,1.15f)) g.DrawEllipse(pen,1.5f,cy-3.5f,7,7);
                }
            }
        }
        sealed class ActionButton : Button
        {
            readonly ChromePalette colors;
            readonly string glyph;
            readonly ToolTip hint = new ToolTip();
            public float ScaleFactor = 1;
            string caption = "";
            bool hot, pressed;
            public ActionButton(ChromePalette colors,string glyph)
            {
                this.colors=colors;this.glyph=glyph;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer,true);
                FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;UseVisualStyleBackColor=false;
                BackColor=colors.Paper;Cursor=Cursors.Hand;AccessibleRole=AccessibleRole.PushButton;
            }
            public void SetLabel(string name,string visible)
            {
                AccessibleName = Text = name; caption = visible;
                hint.SetToolTip(this, name); Invalidate();
            }
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=pressed=false;Invalidate();}
            protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=true;Invalidate();}
            protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
            protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
            protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics; g.Clear(colors.Paper);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path=ChromePalette.Round(.5f,.5f,Width-1,Height-1,8*ScaleFactor))
                using (var fill=new SolidBrush(hot || pressed ? colors.Line : colors.Hover)) {
                    g.FillPath(fill,path);
                    if (Focused && ShowFocusCues)
                        using (var pen=new Pen(colors.ThemeInk,ScaleFactor)) g.DrawPath(pen,path);
                }
                Color ink = Enabled ? colors.Text : colors.Muted;
                bool withText = caption.Length>0;
                if (!withText)
                    ChromePalette.Glyph(g,glyph,Width/2f,Height/2f,.82f*ScaleFactor,ink);
                else {
                    Size textSize = TextRenderer.MeasureText(g,caption,Font,Size.Empty,
                        TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
                    int gap = (int)Math.Round(4*ScaleFactor), iw=(int)Math.Round(13*ScaleFactor);
                    int left=Math.Max(2,(Width-iw-gap-textSize.Width)/2);
                    ChromePalette.Glyph(g,glyph,left+iw/2f,Height/2f,.80f*ScaleFactor,ink);
                    TextRenderer.DrawText(g,caption,Font,new Rectangle(left+iw+gap,0,Width-left-iw-gap,Height),ink,
                        TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
                }
            }
            protected override void Dispose(bool disposing) { if (disposing) hint.Dispose(); base.Dispose(disposing); }
        }
    }
}
