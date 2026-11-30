using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace QibaiDesktop
{
    sealed partial class PetWindow
    {
        CodexActivity activity;
        CodexActivity.View activityView;
        RemoteChannel remote;
        ChannelSettings channel;
        RemoteChannel.View remoteView=new RemoteChannel.View();
        int remoteAlerts;
        long remoteMessageUntil;
        string remoteMessage;
        ToolStripLabel activityItem;
        string eventPose=null;
        bool eventHadOtherChats;
        long eventMessageUntil, poseRequestedAt, poseStartedAt=-1, activitySequence;

        void ConnectActivity()
        {
            activity=qa?new CodexActivity(Path.Combine(dataFolder,"sessions")):new CodexActivity();
            activityView=activity.Snapshot;
            // Create the poller after the window has a handle, including when
            // the pet starts in the tray. Its UI callback stays on this thread.
            channel = ChannelSettings.Load(dataFolder);
            if (channel == null) return;
            Shown+=delegate {
                remote=new RemoteChannel(dataFolder,channel,qa,delegate(RemoteChannel.View view,int count){
                    if(IsDisposed || Disposing)return;
                    try {BeginInvoke(new Action(delegate {RemoteUpdate(view,count);}));}
                    catch(InvalidOperationException){}
                });
            };
        }
        void RemoteUpdate(RemoteChannel.View view,int count)
        {
            if(IsDisposed || Disposing)return;
            remoteView=view;
            long now=time.ElapsedMilliseconds;
            if(count>0){
                remoteAlerts+=count;
                string title = "Mac · " + channel.displayName;
                remoteMessage = title + " · " + (count == 1 ? TextFor("任务已完成", "Task finished") :
                    String.Format(TextFor("{0} 项任务已完成", "{0} tasks finished"), count));
                if(inTray && trayIcon!=null){
                    trayIcon.ShowBalloonTip(5000,title,remoteMessage,ToolTipIcon.Info);
                } else {
                    remoteMessageUntil=now+7500;
                    eventPose="wave";poseRequestedAt=now;poseStartedAt=-1;
                }
            }
            if(qa)Report(now);
        }
        void AddActivityStatus()
        {
            menu.Items.Add(new ToolStripSeparator());
            activityItem=new ToolStripLabel {
                ForeColor=palette.Muted,AutoSize=false,Size=new Size(menuRow.Width,29),
                TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(12,0,0,0)
            };
            menu.Items.Add(activityItem);
            UpdateActivityItem();
        }
        void UpdateActivityItem()
        {
            if(activityItem==null)return;
            string status=activityView==null || !activityView.Available?TextFor("等待连接","Waiting for a connection"):
                (activityView.ActiveCount==0?TextFor("空闲","Idle"):activityView.ActiveCount==1?TextFor("处理中","Working"):
                    String.Format(TextFor("{0} 个对话处理中","{0} active chats"),activityView.ActiveCount));
            string caption="Codex · "+status;
            if(activityItem.Text!=caption){activityItem.Text=caption;activityItem.AccessibleName=caption;}
        }
        void ReadActivity(long now)
        {
            if(activity==null)return;
            activityView=activity.Snapshot;
            if(menu.Visible)UpdateActivityItem();
            if(activityView.Sequence==0 || activityView.Sequence==activitySequence)return;
            activitySequence=activityView.Sequence;
            eventHadOtherChats=activityView.ActiveCount>0;
            switch(activityView.Kind){
                case "start":
                    eventPose="codex-work";break;
                case "completed":
                    eventPose="wave";break;
                case "interrupted":
                    eventPose=null;break;
                default:return;
            }
            eventMessageUntil=now+4100;poseRequestedAt=now;poseStartedAt=-1;
        }
        string ActivityMessage(long now)
        {
            if(now<remoteMessageUntil)return remoteMessage;
            if(activityView!=null && now<eventMessageUntil){
                if(activityView.Kind=="completed")return eventHadOtherChats?TextFor("一项已完成","One task finished"):TextFor("Codex 已完成","Codex finished");
                if(activityView.Kind=="interrupted")return eventHadOtherChats?TextFor("一项已中断","One task was interrupted"):TextFor("Codex 已中断","Codex was interrupted");
            }
            return WorkingMessage();
        }
        string WorkingMessage()
        {
            int active = activityView != null && activityView.Available ? activityView.ActiveCount : 0;
            if (active == 1) return TextFor("Codex 正在处理","Codex is working");
            if (active > 1)
                return String.Format(TextFor("Codex 正在处理 {0} 个对话","Codex is working on {0} chats"),active);
            if (remoteView.Online && remoteView.State == "working")
                return TextFor("Mac 上的 Codex 正在处理","Codex is working on Mac");
            return "";
        }
        string ActivityFrame(long now)
        {
            if(eventPose==null)return null;
            if(poseStartedAt<0){
                if(now-poseRequestedAt>2300){eventPose=null;return null;}
                poseStartedAt=now;
            }
            foreach(var cel in art.Clips[eventPose])
                if(now-poseStartedAt<cel.Until)return cel.File;
            eventPose=null;
            return null;
        }
    }
}
