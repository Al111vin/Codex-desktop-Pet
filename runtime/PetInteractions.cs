using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace QibaiDesktop
{
    sealed partial class PetWindow
    {
        ChromePalette palette;
        PetPill toolbar, response;
        Font menuFont, titleFont;
        ToolStripLabel menuTitle;
        ToolStripMenuItem largerItem, smallerItem, startWithCodexItem;
        Point lastPetLocation=new Point(int.MinValue,0), lastPointer;
        bool hasPointer, waveQueued;
        long lookUntil, waveStart=-1, bubbleUntil;
        const int PanelHoverDelay = 280, ControlsLeaveDelay = 500;
        long hideControlsAt = -1, expandPanelAt = -1;
        int lookIndex=-1, lastTapZone=-1, tapVariant;
        int pendingTap=-1;
        float controlsScale=1;
        string reaction="", reactionSymbol="";

        ToolStripMenuItem Command(string chinese,string english,string icon,PetMenuRenderer render,Action action)
        {
            var item=new ToolStripMenuItem{AutoSize=false,Size=menuRow,Tag=icon};
            RegisterCaption(item,chinese,english);
            item.Paint+=render.Icon;item.Click+=delegate {action();};menu.Items.Add(item);return item;
        }
        void BuildPetControls()
        {
            palette=new ChromePalette();var render=new PetMenuRenderer(palette);
            toolbar=new PetPill(palette,true);response=new PetPill(palette,false);
            BuildTaskPanel();
            toolbar.MouseDown+=delegate(object sender,MouseEventArgs e){
                if(e.Button==MouseButtons.Left)BeginPress(toolbar,e.Location);
            };
            toolbar.MouseMove+=delegate { if(fromToolbar)PointerMoved(); };
            toolbar.MouseUp+=delegate(object sender,MouseEventArgs e){
                if(e.Button==MouseButtons.Left && fromToolbar)EndPress(qaPointer ?? toolbar.PointToScreen(e.Location));
                if(e.Button==MouseButtons.Right)ShowPetMenu(new Point(toolbar.Left+toolbar.Width-10,toolbar.Top+3),true);
            };
            if(qa){
                toolbar.QaImageFile=System.IO.Path.Combine(dataFolder,"toolbar.png");
                response.QaImageFile=System.IO.Path.Combine(dataFolder,"response.png");
            }
            toolbar.Chosen+=delegate(int button) {
                if(button==0)OpenCodexApp();
                else if(button==1)ToggleTaskPanel();
            };
            menuFont=new Font("Microsoft YaHei UI",9f);titleFont=new Font(menuFont,FontStyle.Bold);
            menu.Font=menuFont;menu.ForeColor=palette.Text;menu.BackColor=palette.Paper;
            menu.Padding=new Padding(5,6,5,6);menu.ShowImageMargin=false;menu.ShowCheckMargin=false;
            menu.Renderer=render;menu.DropShadowEnabled=true;
            menuTitle=new ToolStripLabel{Font=titleFont,ForeColor=palette.Muted,AutoSize=false,
                Size=new Size(menuRow.Width,29),TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(12,0,0,0)};
            menu.Items.Add(menuTitle);
            Command("任务面板","Task panel","codex",render,ToggleTaskPanel);
            Command("挥挥手","Wave","wave",render,RequestWave);
            ConnectActivity();
            menu.Items.Add(new ToolStripSeparator());
            largerItem=Command("放大","Enlarge","plus",render,delegate {ResizeBy(1);});
            smallerItem=Command("缩小","Shrink","minus",render,delegate {ResizeBy(-1);});
            Command("恢复默认大小","Reset size","reset",render,delegate {SetHeight(DefaultHeight);});
            Command("更改名字…","Rename pet…","rename",render,RenamePet);
            AddThemeColorMenu(render);
            AddLanguageMenu(render);
            startWithCodexItem=Command("随 Codex 启动","Start with Codex","codex-start",render,ToggleStartWithCodex);
            AddActivityStatus();
            menu.Items.Add(new ToolStripSeparator());
            Command("隐藏到托盘","Hide to tray","tray",render,HideToTray);
            Command("退出桌宠","Quit","exit",render,delegate {Close();});
            RefreshLocalizedMenu();
            menu.SizeChanged+=delegate {
                if(menu.Width<=10 || menu.Height<=10)return;
                var previous=menu.Region;
                using(var path=ChromePalette.Round(0,0,menu.Width,menu.Height,render.Px(10)))menu.Region=new Region(path);
                if(previous!=null)previous.Dispose();
            };
            if(qa)menu.Opened+=delegate {
                menu.BeginInvoke(new Action(delegate {
                    if(!menu.Visible || menu.IsDisposed)return;
                    using(var b=new Bitmap(menu.Width,menu.Height)){
                        menu.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                        b.Save(System.IO.Path.Combine(dataFolder,"menu.png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                }));
            };
        }
        void DisposePetControls()
        {
            DisposeTray();
            if(weeklyUsage!=null)weeklyUsage.Dispose();
            if(activity!=null)activity.Dispose();
            if(remote!=null)remote.Dispose();
            if(toolbar!=null)toolbar.Dispose();
            if(taskPanel!=null)taskPanel.Dispose();
            if(response!=null)response.Dispose();
            if(menuFont!=null)menuFont.Dispose();
            if(titleFont!=null)titleFont.Dispose();
        }
        void ShowPetMenu(Point at,bool above=false)
        {
            CloseTaskPanel();
            hideControlsAt = time.ElapsedMilliseconds + ControlsLeaveDelay;
            SizeMenuForDisplay(at);
            RefreshStartWithCodex();
            UpdateActivityItem();
            OpenQuotaHeader();
            largerItem.Enabled=sizeDip<MaxHeight;smallerItem.Enabled=sizeDip>MinHeight;
            var area=Screen.FromPoint(at).WorkingArea;
            var wanted=menu.GetPreferredSize(Size.Empty);
            if(above)at.Offset(-wanted.Width,-wanted.Height);
            at.X=Math.Max(area.Left,Math.Min(at.X,area.Right-wanted.Width));
            at.Y=Math.Max(area.Top,Math.Min(at.Y,area.Bottom-wanted.Height));
            menu.Show(at);
        }
        void RefreshStartWithCodex()
        {
            if (qa) return;
            try {
                startWithCodexItem.CheckState=StartWithCodex.IsEnabled(Application.ExecutablePath) ? CheckState.Checked : CheckState.Unchecked;
            } catch (InvalidOperationException) {
                startWithCodexItem.CheckState=CheckState.Indeterminate;
            }
        }
        void ToggleStartWithCodex()
        {
            if (qa) {
                startWithCodexItem.Checked=!startWithCodexItem.Checked;
                return;
            }
            try {
                bool enabled=StartWithCodex.IsEnabled(Application.ExecutablePath);
                StartWithCodex.SetEnabled(Application.ExecutablePath,!enabled);
                startWithCodexItem.CheckState=enabled ? CheckState.Unchecked : CheckState.Checked;
            } catch (InvalidOperationException error) {
                RefreshStartWithCodex();
                string message=TextFor("Windows 无法更改这项启动设置。","Windows could not change this startup setting.");
                MessageBox.Show(this,message+Environment.NewLine+Environment.NewLine+error.Message,
                    TextFor("随 Codex 启动","Start with Codex"),MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
        void RequestWave(){pendingTap=-1;tap.Cancel();waveQueued=true;waveStart=-1;lookUntil=0;}
        string ChooseInteractionFrame(string proposedFile,long now,Point pointer,bool isHeld)
        {
            Point local=Local(pointer);
            bool moved=!hasPointer || Math.Abs(pointer.X-lastPointer.X)+Math.Abs(pointer.Y-lastPointer.Y)>=3;
            if(moved){lastPointer=pointer;hasPointer=true;}
            if(pendingTap>=0 && player.State=="hold" && heldMotion.Settled){
                tap.Start(pendingTap,now);pendingTap=-1;
            }
            string reactionFrame=tap.Advance(now);
            if(reactionFrame!=null)return reactionFrame;
            if(isHeld || player.Greeting || pressing || menu.Visible){waveStart=-1;lookUntil=0;return proposedFile;}
            if(waveQueued){waveQueued=false;waveStart=now;}
            if(waveStart>=0){
                foreach(var cel in art.Clips["wave"])
                    if(now-waveStart<cel.Until)return cel.File;
                waveStart=-1;
            }
            string taskFrame=ActivityFrame(now);
            if(taskFrame!=null)return taskFrame;
            var near=new Rectangle(-Width/2,-Height/3,Width*2,Height*5/3);
            if(!near.Contains(local) || (toolbar.Visible && toolbar.Bounds.Contains(pointer))) {
                lookUntil=0;lookIndex=-1;return proposedFile;
            }
            if(moved){
                double dx=local.X-Width*.5, dy=local.Y-Height*.32;
                double angle=(Math.Atan2(dx,-dy)*180/Math.PI+360)%360;
                double distance=lookIndex<0?180:Math.Abs(((angle-lookIndex*22.5+540)%360)-180);
                if(distance>14)lookIndex=(int)Math.Floor(angle/22.5+.5)%16;
                lookUntil=now+820;
            }
            if(now<lookUntil && lookIndex>=0 && player.State=="idle")return art.Clips["look"][lookIndex].File;
            return proposedFile;
        }
        static readonly string[][] tapLines={
            new[]{"再摸一下。","嗯，好舒服。","我在呢。"},
            new[]{"翅膀有点痒。","轻轻碰一下。","翼尖也感觉到了。"},
            new[]{"被你发现啦。","尾巴也要打招呼。"},
            new[]{"抱一下。","你来啦。","陪你一会儿。"}
        };
        static readonly string[][] englishTapLines={
            new[]{"One more pat?","That feels nice.","I'm right here."},
            new[]{"That tickles!","Gently, now.","I felt that at my wingtip."},
            new[]{"You found my tail!","My tail says hi, too."},
            new[]{"Have a hug.","There you are!","I'll keep you company."}
        };
        string CurrentTapLine(){return (IsEnglish?englishTapLines:tapLines)[lastTapZone][tapVariant];}
        void HandlePetTap(int zone)
        {
            long now=time.ElapsedMilliseconds;
            if(player.State=="hold" && heldMotion.Settled){pendingTap=-1;tap.Start(zone,now);}
            else pendingTap=(zone==0 || zone==1)?zone:-1;
            waveQueued=false;waveStart=-1;lookUntil=0;
            tapVariant=zone==lastTapZone?(tapVariant+1)%tapLines[zone].Length:0;
            lastTapZone=zone;reaction=CurrentTapLine();
            reactionSymbol=(zone==0 || zone==3)?"heart":"spark";
            bubbleUntil=now+1550;
        }
        void UpdatePetControls(long now)
        {
            if(inTray || editingPetName || IsDisposed || toolbar==null || toolbar.IsDisposed)return;
            if(lastPetLocation!=Location){lastPetLocation=Location;controlsScale=Native.DpiAt(new Point(Left+Width/2,Top+Height/2))/96f;}
            Point pointer=PetPointer();
            bool showControls = UpdateControlsHover(now, pointer);
            if(dragging){reaction="";bubbleUntil=0;}
            if(pressing && !fromToolbar){
                if(dragging && toolbar.Visible)toolbar.Hide();
                string update=now<eventMessageUntil || now<remoteMessageUntil?ActivityMessage(now):"";
                if(update.Length>0)ShowResponse(update,"codex",Screen.FromPoint(pointer).WorkingArea);
                else if(response.Visible)response.Hide();
                return;
            }
            bool tapped=showControls && now<bubbleUntil && reaction.Length>0;
            string bubble=showControls ? ActivityMessage(now) : WorkingMessage();
            if (tapped) bubble = reaction;
            if (showControls || bubble.Length > 0) {
                var area=Screen.FromPoint(new Point(Left+Width/2,Top+Height/2)).WorkingArea;
                if (showControls) PlaceTaskbar(now,area,pointer);
                if (!panelRequested && bubble.Length > 0) {
                    ShowResponse(bubble,tapped?reactionSymbol:"codex",area);
                    return;
                }
            }
            if (response.Visible) response.Hide();
        }

        bool UpdateControlsHover(long now, Point pointer)
        {
            Point local = Local(pointer);
            bool onPet = Hit(local) || lastHeldPixel == local;
            bool onControls = (toolbar.Visible && toolbar.Bounds.Contains(pointer)) ||
                (taskPanel.Visible && taskPanel.Bounds.Contains(pointer)) ||
                (hideControlsAt >= 0 && response.Visible && response.Bounds.Contains(pointer)) ||
                PointerInMenu(menu, pointer);

            if (onPet || onControls || pressing) {
                if (hideControlsAt < 0 && onPet && !pressing)
                    expandPanelAt = now + PanelHoverDelay;
                hideControlsAt = now + ControlsLeaveDelay;
            } else {
                if (hideControlsAt < 0) return false;
                if (now >= hideControlsAt) {
                    HideHoverControls();
                    return false;
                }
            }
            if (expandPanelAt >= 0 && now >= expandPanelAt && (onPet || onControls) && !pressing && !menu.Visible)
                OpenTaskPanel();
            return true;
        }

        void HideHoverControls()
        {
            hideControlsAt = -1;
            CloseTaskPanel();
            if (menu.Visible) menu.Close();
            if (toolbar.Visible) toolbar.Hide();
        }
        static bool PointerInMenu(ToolStripDropDown popup, Point pointer)
        {
            if (!popup.Visible) return false;
            if (popup.Bounds.Contains(pointer)) return true;
            foreach (ToolStripItem item in popup.Items) {
                var group = item as ToolStripDropDownItem;
                if (group != null && group.HasDropDownItems && PointerInMenu(group.DropDown, pointer)) return true;
            }
            return false;
        }
        void ShowResponse(string text,string symbol,Rectangle area)
        {
            int x=Left+Width/2+(int)(Width*.18),y=Top+(int)(Height*.047-20*controlsScale);
            if(toolbar.Visible && Math.Abs(y-(toolbar.Top+toolbar.Height/2))<42*controlsScale)
                x=Left+Width+(int)(36*controlsScale);
            response.Place(this,new Point(x,y),controlsScale,area,text,symbol);
        }
    }
}
