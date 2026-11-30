using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace QibaiDesktop
{
    sealed partial class PetWindow
    {
        TaskPanel taskPanel;
        bool panelRequested, outsideWasDown, escapeWasDown;
        CodexActivity.View panelActivity;
        RemoteChannel.View panelRemote;
        WeeklyUsage.View panelQuota;
        bool panelEnglish;
        int panelSize = -1;
        long panelMinute = -1;

        void BuildTaskPanel()
        {
            taskPanel = new TaskPanel(palette);
            if (qa) taskPanel.QaImageFile = System.IO.Path.Combine(dataFolder, "task-panel.png");
            taskPanel.Chosen += delegate(string action) {
                switch (action) {
                    case "smaller": ResizeBy(-1); break;
                    case "larger": ResizeBy(1); break;
                    case "hide": HideToTray(); break;
                    case "menu":
                        ShowPetMenu(new Point(toolbar.Right, toolbar.Top), true);
                        break;
                    case "dismiss": CloseTaskPanel(); break;
                }
            };
        }

        void CloseTaskPanel()
        {
            expandPanelAt = -1;
            panelRequested = false;
            if (taskPanel != null && taskPanel.Visible) taskPanel.Hide();
        }

        void OpenTaskPanel()
        {
            expandPanelAt = -1;
            panelRequested = true;
            outsideWasDown = Control.MouseButtons != MouseButtons.None;
            escapeWasDown = Native.EscapeDown();
            OpenQuotaHeader();
            panelSize = -1;
        }

        void ToggleTaskPanel()
        {
            if (panelRequested) CloseTaskPanel();
            else OpenTaskPanel();
            UpdatePetControls(time.ElapsedMilliseconds);
        }

        void OpenCodexApp()
        {
            CloseTaskPanel();
            try {
                using (Process.Start(new ProcessStartInfo("explorer.exe",
                    @"shell:AppsFolder\OpenAI.Codex_2p2nqsd0c76g0!App") { UseShellExecute = true })) { }
            }
            catch (Win32Exception) {
                reaction = TextFor("无法打开 Codex", "Could not open Codex");
                reactionSymbol = "codex";
                bubbleUntil = time.ElapsedMilliseconds + 2400;
            }
        }

        string BarCaption(long now)
        {
            if(now<remoteMessageUntil)return TextFor("已完成","Done");
            if (activityView != null && activityView.ActiveCount > 0) return TextFor("处理中","Working");
            if (remoteView.Online && remoteView.State=="working") return TextFor("Mac 忙","Mac busy");
            if (activityView == null || !activityView.Available) return TextFor("未连接","Offline");
            if (now < eventMessageUntil) {
                if (activityView.Kind == "completed") return TextFor("已完成","Done");
                if (activityView.Kind == "interrupted") return TextFor("已中断","Stopped");
            }
            return TextFor("待命","Ready");
        }

        void PlaceTaskbar(long now, Rectangle area, Point pointer)
        {
            if (panelRequested) {
                bool down = Control.MouseButtons != MouseButtons.None, escape = Native.EscapeDown();
                if ((escape && !escapeWasDown) || (down && !outsideWasDown &&
                    !taskPanel.Bounds.Contains(pointer) && !toolbar.Bounds.Contains(pointer)))
                    CloseTaskPanel();
                outsideWasDown = down;
                escapeWasDown = escape;
            }
            var usage = displayedUsage;
            bool fromWeek = usage != null && usage.FiveHourRemainingPercent < 0 && usage.RemainingPercent >= 0;
            int remaining = usage == null ? -1 : fromWeek ? usage.RemainingPercent : usage.FiveHourRemainingPercent;
            toolbar.SetStatus(BarCaption(now), remaining, fromWeek, panelRequested);
            int cx = Left + Width / 2;
            int cy = Top + (int)Math.Round(Height * .958 + 24 * controlsScale);
            toolbar.Place(this, new Point(cx,cy), controlsScale, area, "", "");
            if (!panelRequested) return;
            if(panelRemote!=remoteView){
                panelRemote=remoteView;
                taskPanel.SetRemote(channel == null ? null : channel.displayName,remoteView.State,remoteView.Summary,remoteView.Observed,remoteView.Online,remoteView.Transport);
            }
            long minute = DateTimeOffset.Now.Ticks / TimeSpan.TicksPerMinute;
            if (!Object.ReferenceEquals(activityView, panelActivity) || !Object.ReferenceEquals(usage, panelQuota) ||
                panelEnglish != IsEnglish || panelSize != sizeDip || panelMinute != minute) {
                panelActivity = activityView; panelQuota = usage;
                panelEnglish = IsEnglish; panelSize = sizeDip; panelMinute = minute;
                taskPanel.SetData(IsEnglish, activityView, usage, sizeDip > MinHeight, sizeDip < MaxHeight);
            }
            taskPanel.Place(this, Rectangle.Union(Bounds, toolbar.Bounds), area, controlsScale);
        }
    }
}
