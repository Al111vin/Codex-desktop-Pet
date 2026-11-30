using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QibaiDesktop
{
    sealed class ChromePalette
    {
        public readonly Color Paper, Text, Muted, Line, Hover, DefaultThemeColor;
        public Color ThemeColor { get; private set; }
        public Color ThemeInk { get; private set; }
        public Color ThemeMeter { get; private set; }
        public Color ThemeTrack { get; private set; }
        public ChromePalette()
        {
            bool dark = false;
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    dark = key != null && Convert.ToInt32(key.GetValue("AppsUseLightTheme", 1)) == 0;
            } catch (System.Security.SecurityException) { } catch (UnauthorizedAccessException) { }
            Paper = dark ? Color.FromArgb(41,41,40) : Color.FromArgb(253,252,250);
            Text  = dark ? Color.FromArgb(246,245,240) : Color.FromArgb(41,40,37);
            Muted = dark ? Color.FromArgb(179,177,171) : Color.FromArgb(106,103,98);
            Line  = dark ? Color.FromArgb(75,73,70) : Color.FromArgb(224,221,215);
            Hover = dark ? Color.FromArgb(64,62,59) : Color.FromArgb(239,237,233);
            DefaultThemeColor = dark ? Color.FromArgb(78,66,103) : Color.FromArgb(88,72,116);
            SetTheme(DefaultThemeColor);
        }
        public void SetTheme(Color color)
        {
            ThemeColor = color;
            ThemeInk = ReadableShade(color, Paper, 4.5);
            ThemeTrack = Blend(Paper, ThemeInk, .15);
            ThemeMeter = ReadableShade(color, ThemeTrack, 3.0);
        }
        static Color Blend(Color from, Color to, double amount)
        {
            return Color.FromArgb((int)Math.Round(from.R+(to.R-from.R)*amount),
                (int)Math.Round(from.G+(to.G-from.G)*amount), (int)Math.Round(from.B+(to.B-from.B)*amount));
        }
        static double LinearChannel(byte channel)
        {
            double s = channel / 255.0;
            return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4);
        }
        static double Luminance(Color color)
        {
            return .2126*LinearChannel(color.R) + .7152*LinearChannel(color.G) + .0722*LinearChannel(color.B);
        }
        public static Color InkOn(Color background)
        {
            return Luminance(background) > .17913 ? Color.Black : Color.White;
        }
        static Color ReadableShade(Color color, Color surface, double minimum)
        {
            double background = Luminance(surface) + .05;
            Color end = InkOn(surface);
            for (int step=0; step<20; step++) {
                Color shade = Blend(color, end, step/20.0);
                double ink = Luminance(shade) + .05;
                if (Math.Max(ink, background) / Math.Min(ink, background) >= minimum) return shade;
            }
            return end;
        }
        public static GraphicsPath Round(float x,float y,float width,float height,float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius*2,Math.Min(height,width));
            path.AddArc(x,y,d,d,180,90); path.AddArc(x+width-d,y,d,d,270,90);
            path.AddArc(x+width-d,y+height-d,d,d,0,90); path.AddArc(x,y+height-d,d,d,90,90);
            path.CloseFigure(); return path;
        }
        public static void Glyph(Graphics g,string id,float cx,float cy,float scale,Color color)
        {
            var save=g.Save(); g.TranslateTransform(cx,cy); g.ScaleTransform(scale,scale);
            using(var pen=new Pen(color,1.55f))
            using(var brush=new SolidBrush(color)) {
                pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
                if(id=="minus" || id=="plus") {
                    g.DrawLine(pen,-5.4f,0,5.4f,0);
                    if(id=="plus")g.DrawLine(pen,0,-5.4f,0,5.4f);
                } else if(id=="more") {
                    for(int i=-1;i<=1;i++)g.FillEllipse(brush,i*4.8f-1.2f,-1.2f,2.4f,2.4f);
                } else if(id=="wave") {
                    using(var p=new GraphicsPath()) {
                        p.StartFigure(); p.AddBezier(-5,1,-7,-1,-8,0,-7,2);
                        p.AddLine(-7,2,-3,6);p.AddBezier(-3,6,0,10,6,6,6,2);
                        p.AddLine(6,2,6,-2);p.AddBezier(6,-2,6,-4,4,-4,4,-2);
                        p.AddLine(4,-2,3,-5);p.AddBezier(3,-5,2,-7,1,-7,1,-5);
                        p.AddLine(1,-5,0,-6);p.AddBezier(0,-6,-1,-8,-3,-7,-2,-5);
                        p.AddLine(-2,-5,-1,-2);p.AddLine(-1,-2,-4,-5);
                        p.AddBezier(-4,-5,-6,-7,-7,-5,-6,-3);p.AddLine(-6,-3,-3,1);
                        g.DrawPath(pen,p);
                    }
                    g.DrawArc(pen,5,-8,5,7,275,72);
                } else if(id=="rename") {
                    g.DrawPolygon(pen,new[]{new PointF(-5.5f,5.5f),new PointF(-4.5f,1.5f),new PointF(2.5f,-5.5f),new PointF(5.5f,-2.5f),new PointF(-1.5f,4.5f)});
                    g.DrawLine(pen,1,-4,4,-1);
                } else if(id=="reset") {
                    g.DrawArc(pen,-5.5f,-5.5f,11,11,213,289);g.DrawLines(pen,new[]{new PointF(-6,-5),new PointF(-6,-1),new PointF(-2,-1)});
                } else if(id=="tray") {
                    g.DrawLine(pen,0,-6,0,2);g.DrawLines(pen,new[]{new PointF(-3,-1),new PointF(0,2),new PointF(3,-1)});
                    g.DrawLines(pen,new[]{new PointF(-6,2),new PointF(-6,5),new PointF(6,5),new PointF(6,2)});
                } else if(id=="exit") {
                    g.DrawLine(pen,-4.4f,-4.4f,4.4f,4.4f);g.DrawLine(pen,4.4f,-4.4f,-4.4f,4.4f);
                } else if(id=="language") {
                    g.DrawEllipse(pen,-6,-6,12,12); g.DrawEllipse(pen,-2.7f,-6,5.4f,12);
                    g.DrawLine(pen,-5.6f,-1,5.6f,-1);
                } else if(id=="check") {
                    g.DrawLines(pen,new[]{new PointF(-4.5f,0),new PointF(-1.5f,3.2f),new PointF(5,-4)});
                } else if(id=="codex") {
                    g.DrawLines(pen,new[]{new PointF(-6,-4),new PointF(-2,0),new PointF(-6,4)});
                    g.DrawLine(pen,0,4,5,4);
                } else if(id=="heart") {
                    using(var p=new GraphicsPath()){
                        p.AddBezier(0,6,-10,-1,-5,-8,0,-4);p.AddBezier(0,-4,5,-8,10,-1,0,6);g.FillPath(brush,p);
                    }
                } else {
                    g.FillPolygon(brush,new[]{new PointF(0,-7),new PointF(2,-2),new PointF(6,0),new PointF(2,2),new PointF(0,7),new PointF(-2,2),new PointF(-6,0),new PointF(-2,-2)});
                }
            }
            g.Restore(save);
        }
    }

    sealed class PetMenuRenderer : ToolStripRenderer
    {
        readonly ChromePalette c;
        public float Scale { get; set; }
        public PetMenuRenderer(ChromePalette colors) { c=colors;Scale=1; }
        public int Px(int logical) { return (int)Math.Round(logical*Scale); }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        { e.Graphics.Clear(c.Paper); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var p=ChromePalette.Round(.5f,.5f,e.ToolStrip.Width-1,e.ToolStrip.Height-1,Px(11)))
            using(var pen=new Pen(c.Line))g.DrawPath(pen,p);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if(!e.Item.Selected || !e.Item.Enabled)return;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var p=ChromePalette.Round(1,1,e.Item.Width-3,e.Item.Height-2,Px(6)))
            using(var b=new SolidBrush(c.Hover))e.Graphics.FillPath(b,p);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if(e.Item.Tag is string) {
                var box=new Rectangle(Px(40),0,e.Item.Width-Px(47),e.Item.Height);
                TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,box,e.Item.Enabled?c.Text:c.Muted,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
            } else base.OnRenderItemText(e);
        }
        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e) { }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        { e.ArrowColor=c.Muted;base.OnRenderArrow(e); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        { using(var p=new Pen(c.Line))e.Graphics.DrawLine(p,Px(9),e.Item.Height/2,e.Item.Width-Px(10),e.Item.Height/2); }
        public void Icon(object sender,PaintEventArgs e)
        {
            var item=(ToolStripItem)sender;var id=item.Tag as string;
            if(id==null)return;
            if(id=="choice"){
                if(!((ToolStripMenuItem)item).Checked)return;
                id="check";
            }
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            if(id=="codex-start"){
                float box=Px(15),x=Px(20)-box/2,y=(item.Height-box)/2;
                using(var outline=ChromePalette.Round(x,y,box,box,Px(3)))
                using(var pen=new Pen(c.Muted,Scale))e.Graphics.DrawPath(pen,outline);
                var state=((ToolStripMenuItem)item).CheckState;
                if(state==CheckState.Unchecked)return;
                id=state==CheckState.Checked?"check":"minus";
            }
            ChromePalette.Glyph(e.Graphics,id,Px(20),item.Height/2f,.95f*Scale,item.Enabled?c.Text:c.Muted);
        }
    }

    // A separate per-pixel-alpha surface keeps controls clear of the character artwork.
    sealed class PetPill : Form
    {
        readonly ChromePalette colors;
        readonly bool toolbar;
        readonly Layer surface=new Layer();
        readonly ToolTip tip=new ToolTip { InitialDelay=550,ReshowDelay=150,ShowAlways=true };
        bool english, expanded;
        string status="";
        readonly Font bubbleFont=new Font("Microsoft YaHei UI",12,FontStyle.Regular,GraphicsUnit.Pixel);
        static readonly Rectangle[] buttons={new Rectangle(4,5,31,31),new Rectangle(39,5,66,31)};
        public event Action<int> Chosen;
        public string QaImageFile;
        int hot=-1;
        float dpi=1;
        float textWidth;
        string message="",symbol="heart";
        public PetPill(ChromePalette colors,bool toolbar)
        {
            this.colors=colors;this.toolbar=toolbar;FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;TopMost=true;AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
            AccessibleRole=toolbar?AccessibleRole.ToolBar:AccessibleRole.ToolTip;
        }
        public void SetLanguage(bool english)
        {
            this.english=english;
            Text=toolbar ? (english?"Qibai · Toolbar":"绮白 · 工具条")
                         : (english?"Qibai · Response":"绮白 · 回应");
            AccessibleName=Text;
            UpdateTooltip();
        }
        void UpdateTooltip()
        {
            tip.SetToolTip(this, hot < 0 || hot == 1 ? null : Hint(hot));
        }
        string Hint(int index)
        {
            if(index==0)return english?"Open Codex":"打开 Codex";
            return expanded?(english?"Collapse task panel":"收起任务面板"):(english?"Expand task panel":"展开任务面板");
        }
        public void SetStatus(string caption,bool isExpanded)
        {
            if(status==caption && expanded==isExpanded)return;
            status=caption;expanded=isExpanded;
            AccessibleDescription=status;
            UpdateTooltip();
            if(Visible)Render();
        }
        public void RefreshTheme()
        {
            if (Visible) Render();
        }
        protected override bool ShowWithoutActivation { get{return true;} }
        sealed class ButtonAccess : AccessibleObject
        {
            readonly PetPill bar;
            readonly int index;
            public ButtonAccess(PetPill bar,int index){this.bar=bar;this.index=index;}
            public override string Name {get{return bar.Hint(index);}set{}}
            public override string Description {get{return index==1 ? bar.status : base.Description;}}
            public override string DefaultAction {get{return index==1 ? bar.Hint(index) : (bar.english?"Press":"按下");}}
            public override AccessibleStates State {get{return index==1 ? (bar.expanded ? AccessibleStates.Expanded : AccessibleStates.Collapsed) : base.State;}}
            public override AccessibleRole Role {get{return AccessibleRole.PushButton;}}
            public override Rectangle Bounds {get{return bar.ButtonBounds(index);}}
            public override AccessibleObject Parent {get{return bar.AccessibilityObject;}}
            public override void DoDefaultAction(){if(bar.Chosen!=null)bar.Chosen(index);}
        }
        sealed class PillAccess : ControlAccessibleObject
        {
            readonly PetPill bar;
            public PillAccess(PetPill bar):base(bar){this.bar=bar;}
            public override int GetChildCount(){return bar.toolbar?buttons.Length:0;}
            public override AccessibleObject GetChild(int index){
                return bar.toolbar && index>=0 && index<buttons.Length?new ButtonAccess(bar,index):null;
            }
        }
        protected override AccessibleObject CreateAccessibilityInstance(){return new PillAccess(this);}
        protected override CreateParams CreateParams {
            get {var p=base.CreateParams;p.ExStyle|=0x80000|0x80|0x08000000;if(!toolbar)p.ExStyle|=0x20;return p;}
        }
        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        public void Place(Form owner,Point center,float scale,Rectangle limits,string text,string icon)
        {
            if(!toolbar && (text!=message || textWidth==0)){
                using(var bm=new Bitmap(1,1))
                using(var g=Graphics.FromImage(bm))
                    textWidth=g.MeasureString(text,bubbleFont).Width;
            }
            float w=toolbar?buttons[buttons.Length-1].Right+buttons[0].Left:Math.Max(78,52+textWidth);
            int width=(int)Math.Ceiling(w*scale),height=(int)Math.Ceiling((toolbar?42:46)*scale);
            int x=Math.Max(limits.Left,Math.Min(limits.Right-width,center.X-width/2));
            int y=Math.Max(limits.Top,Math.Min(limits.Bottom-height,center.Y-height/2));
            var next=new Rectangle(x,y,width,height);
            bool draw=!Visible || next.Size!=Size || scale!=dpi || text!=message || symbol!=icon;
            if(!draw){if(Location!=next.Location)Location=next.Location;return;}
            message=text;symbol=icon;dpi=scale;Bounds=next;
            if(!toolbar)AccessibleDescription=text;
            if(!Visible)Show(owner);
            Render();
        }
        public Rectangle ButtonBounds(int i)
        {
            var r=buttons[i];
            return new Rectangle(Left+(int)(r.X*dpi),Top+(int)(r.Y*dpi),(int)(r.Width*dpi),(int)(r.Height*dpi));
        }
        public int ButtonAt(Point at)
        {
            for(int i=0;i<buttons.Length;i++)if(buttons[i].Contains((int)(at.X/dpi),(int)(at.Y/dpi)))return i;
            return -1;
        }
        public void Choose(int index) { if(Chosen!=null)Chosen(index); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);int n=toolbar?ButtonAt(e.Location):-1;
            if(n==hot)return;hot=n;Cursor=n>=0?Cursors.Hand:Cursors.Default;UpdateTooltip();Render();
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);if(hot>=0){hot=-1;UpdateTooltip();Render();}}
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x21){m.Result=new IntPtr(3);return;}
            if(!toolbar && m.Msg==0x84){m.Result=new IntPtr(-1);return;}
            base.WndProc(ref m);
        }
        void DrawTaskbar(Graphics g)
        {
            for(int i=0;i<buttons.Length;i++){
                var r=buttons[i];
                for(int n=2;n>=0;n--)
                using(var shadow=ChromePalette.Round(r.X-n,r.Y+1.8f-n,r.Width+2*n,r.Height+2*n,17+n))
                using(var b=new SolidBrush(Color.FromArgb(8+n*2,24,16,37)))g.FillPath(b,shadow);
                bool toggleButton = i == 1;
                Color face = toggleButton ? Color.White : (hot == i ? colors.Hover : colors.Paper);
                Color border = toggleButton ? colors.ThemeColor : colors.Line;
                float stroke = toggleButton ? (hot == i ? 2.5f : 2f) : .9f;
                float inset = stroke / 2f;
                using(var p=ChromePalette.Round(r.X+inset,r.Y+inset,r.Width-stroke,r.Height-stroke,16))
                using(var b=new SolidBrush(face))
                using(var edge=new Pen(border,stroke)){g.FillPath(b,p);g.DrawPath(edge,p);}
            }
            ChromePalette.Glyph(g,"codex",19.5f,20.5f,.86f,colors.ThemeInk);
            var toggle=buttons[1];
            float cx=toggle.Left+toggle.Width*.5f, cy=toggle.Top+toggle.Height*.5f;
            float tip=expanded ? 2.5f : -2.5f;
            using(var pen=new Pen(Color.FromArgb(41,40,37),1.9f)){
                pen.StartCap=pen.EndCap=LineCap.Round; pen.LineJoin=LineJoin.Round;
                g.DrawLines(pen,new[]{new PointF(cx-5,cy-tip),new PointF(cx,cy+tip),new PointF(cx+5,cy-tip)});
            }
        }
        void Render()
        {
            if(!IsHandleCreated || Width<2 || Height<2)return;
            using(var b=new Bitmap(Width,Height,PixelFormat.Format32bppPArgb))
            {
                using(var g=Graphics.FromImage(b)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(dpi,dpi);
                    float w=Width/dpi;
                    if(toolbar)DrawTaskbar(g);
                    else {
                    for(int n=4;n>=1;n--){
                        using(var shadow=ChromePalette.Round(5-n,6-n,w-10+2*n,34+2*n,17+n))
                        using(var fill=new SolidBrush(Color.FromArgb(4+n,0,0,0)))g.FillPath(fill,shadow);
                    }
                    using(var p=ChromePalette.Round(5,4,w-10,34,17))
                    using(var fill=new SolidBrush(colors.Paper))
                    using(var border=new Pen(colors.Line,.85f)){g.FillPath(fill,p);g.DrawPath(border,p);}
                        ChromePalette.Glyph(g,symbol,23,21,.9f,colors.ThemeInk);
                        using(var fill=new SolidBrush(symbol=="codex"?colors.ThemeInk:colors.Text))
                        using(var fmt=new StringFormat{LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
                            g.DrawString(message,bubbleFont,fill,new RectangleF(37,4,w-47,34),fmt);
                    }
                }
                if(QaImageFile!=null)b.Save(QaImageFile,ImageFormat.Png);
                var data=b.LockBits(new Rectangle(Point.Empty,b.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                try {
                    var buf=new byte[Width*Height*4];Marshal.Copy(data.Scan0,buf,0,buf.Length);
                    surface.Present(Handle,Location,new Pixels(buf,Width,Height));
                } finally {b.UnlockBits(data);}
            }
        }
        protected override void Dispose(bool disposing){if(disposing){tip.Dispose();surface.Dispose();bubbleFont.Dispose();}base.Dispose(disposing);}
    }
}
