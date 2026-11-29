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
        public readonly Color Paper, Text, Muted, Line, Hover, Accent;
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
            Accent = dark ? Color.FromArgb(211,184,233) : Color.FromArgb(118,83,136);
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
        bool english, expanded, weeklyGauge;
        int percent=-1;
        string status="";
        readonly Font bubbleFont=new Font("Microsoft YaHei UI",12,FontStyle.Regular,GraphicsUnit.Pixel);
        readonly Font statusFont=new Font("Microsoft YaHei UI",11.5f,FontStyle.Bold,GraphicsUnit.Pixel);
        readonly Font gaugeFont=new Font("Segoe UI",9.8f,FontStyle.Bold,GraphicsUnit.Pixel);
        readonly Font gaugeUnitFont=new Font("Microsoft YaHei UI",8f,FontStyle.Regular,GraphicsUnit.Pixel);
        static readonly Rectangle[] buttons={new Rectangle(4,5,31,31),new Rectangle(39,5,92,31),new Rectangle(135,5,31,31)};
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
            if(hot>=0)tip.SetToolTip(this,Hint(hot));
        }
        string Hint(int index)
        {
            if(index==0)return english?"Open Codex":"打开 Codex";
            if(index==1)return expanded?(english?"Collapse task panel":"收起任务面板"):(english?"Expand task panel":"展开任务面板");
            string v=percent<0?(english?"Unavailable":"暂无数据"):percent+"%";
            string which=weeklyGauge?(english?"Weekly allowance remaining":"周额度剩余"):
                (english?"5-hour allowance remaining":"5 小时额度剩余");
            return percent<0?(english?"Allowance unavailable":"暂无额度数据"):which+" · "+v;
        }
        public void SetStatus(string caption,int remaining,bool fromWeek,bool isExpanded)
        {
            if(status==caption && percent==remaining && weeklyGauge==fromWeek && expanded==isExpanded)return;
            status=caption;percent=remaining;weeklyGauge=fromWeek;expanded=isExpanded;
            AccessibleDescription=status+" · "+Hint(2);
            if(hot>=0)tip.SetToolTip(this,Hint(hot));
            if(Visible)Render();
        }
        protected override bool ShowWithoutActivation { get{return true;} }
        sealed class ButtonAccess : AccessibleObject
        {
            readonly PetPill bar;
            readonly int index;
            public ButtonAccess(PetPill bar,int index){this.bar=bar;this.index=index;}
            public override string Name {get{return bar.Hint(index);}set{}}
            public override string DefaultAction {get{return bar.english?"Press":"按下";}}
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
            float w=toolbar?170:Math.Max(78,52+textWidth);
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
            if(n==hot)return;hot=n;Cursor=n>=0?Cursors.Hand:Cursors.Default;tip.SetToolTip(this,n<0?"":Hint(n));Render();
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);if(hot>=0){hot=-1;Render();}}
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);if(!toolbar)return;
            if(e.Button==MouseButtons.Right)Choose(3);
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==0x21){m.Result=new IntPtr(3);return;}
            if(!toolbar && m.Msg==0x84){m.Result=new IntPtr(-1);return;}
            base.WndProc(ref m);
        }
        void DrawTaskbar(Graphics g)
        {
            bool dark=colors.Paper.GetBrightness()<.5f;
            Color violet=dark?Color.FromArgb(78,66,103):Color.FromArgb(88,72,116);
            Color ink=Color.FromArgb(255,251,255);
            for(int i=0;i<buttons.Length;i++){
                var r=buttons[i];
                for(int n=2;n>=0;n--)
                using(var shadow=ChromePalette.Round(r.X-n,r.Y+1.8f-n,r.Width+2*n,r.Height+2*n,17+n))
                using(var b=new SolidBrush(Color.FromArgb(8+n*2,24,16,37)))g.FillPath(b,shadow);
                Color face=i==1?(hot==1?ControlPaint.Light(violet,.13f):violet):(hot==i?colors.Hover:colors.Paper);
                using(var p=ChromePalette.Round(r.X+.5f,r.Y+.5f,r.Width-1,r.Height-1,16))
                using(var b=new SolidBrush(face))
                using(var edge=new Pen(i==1?Color.FromArgb(130,115,152):colors.Line,.9f)){g.FillPath(b,p);g.DrawPath(edge,p);}
            }
            ChromePalette.Glyph(g,"codex",19.5f,20.5f,.86f,colors.Accent);
            // Four dots echo the pet's status indicator and stay readable at small sizes.
            for(int j=0;j<4;j++){
                double a=j*Math.PI*.5;
                float x=52+(float)Math.Sin(a)*3.3f,y=20.5f-(float)Math.Cos(a)*3.3f;
                using(var b=new SolidBrush(Color.FromArgb(250-j*43,ink)))g.FillEllipse(b,x-1.25f,y-1.25f,2.5f,2.5f);
            }
            using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
                FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})
            using(var white=new SolidBrush(ink))
            using(var text=new SolidBrush(colors.Text)){
                g.DrawString(status,statusFont,white,new RectangleF(58,4,56,32),fmt);
                if(percent<0)g.DrawString("—",gaugeFont,text,new RectangleF(135,5,31,31),fmt);
                else {
                    g.DrawString(percent+"%",gaugeFont,text,new RectangleF(136,8,29,16),fmt);
                    g.DrawString(weeklyGauge?(english?"week":"周"):"5h",gaugeUnitFont,text,new RectangleF(137,21,27,10),fmt);
                }
            }
            using(var p=new Pen(ink,1.35f)){p.LineJoin=LineJoin.Round;p.StartCap=p.EndCap=LineCap.Round;
                float dir=expanded?-1:1;
                g.DrawLines(p,new[]{new PointF(116.5f,20-dir*1.4f),new PointF(119.5f,20+dir*1.4f),new PointF(122.5f,20-dir*1.4f)});}
            using(var track=new Pen(dark?Color.FromArgb(80,72,88):Color.FromArgb(229,222,236),1.9f))
                g.DrawEllipse(track,137.8f,7.8f,25.4f,25.4f);
            if(percent>0)using(var meter=new Pen(dark?Color.FromArgb(204,180,231):Color.FromArgb(151,128,178),1.9f)){
                meter.StartCap=meter.EndCap=LineCap.Round;g.DrawArc(meter,137.8f,7.8f,25.4f,25.4f,-90,percent*3.6f);}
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
                        ChromePalette.Glyph(g,symbol,23,21,.9f,colors.Accent);
                        using(var fill=new SolidBrush(colors.Text))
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
        protected override void Dispose(bool disposing){if(disposing){tip.Dispose();surface.Dispose();bubbleFont.Dispose();statusFont.Dispose();gaugeFont.Dispose();gaugeUnitFont.Dispose();}base.Dispose(disposing);}
    }
}
