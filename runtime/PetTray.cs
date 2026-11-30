using System;
using System.Drawing;
using System.Windows.Forms;

namespace QibaiDesktop
{
    sealed partial class PetWindow
    {
        bool inTray;
        NotifyIcon trayIcon;
        Icon trayArtwork;
        ContextMenuStrip trayMenu;
        ToolStripMenuItem trayRestore, trayQuit;

        void HideToTray()
        {
            if (inTray || IsDisposed) return;
            if (trayIcon == null)
            {
                trayMenu = new ContextMenuStrip();
                trayRestore = new ToolStripMenuItem();
                trayQuit = new ToolStripMenuItem();
                trayMenu.Items.Add(trayRestore);
                trayMenu.Items.Add(trayQuit);
                trayRestore.Click += delegate { RestoreFromTray(); };
                trayQuit.Click += delegate { Close(); };
                trayArtwork = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                trayIcon = new NotifyIcon { Icon = trayArtwork ?? SystemIcons.Application, ContextMenuStrip = trayMenu };
                trayIcon.MouseClick += delegate(object sender, MouseEventArgs e) {
                    if (e.Button == MouseButtons.Left) RestoreFromTray();
                };
            }
            string restoreCaption = TextFor("显示","Show ") + PetDisplayName;
            trayRestore.Text = restoreCaption.Replace("&","&&");
            trayRestore.AccessibleName = restoreCaption;
            trayQuit.Text = TextFor("退出桌宠","Quit");
            trayIcon.Text = PetDisplayName + TextFor(" · 单击显示桌宠"," · Click to show");
            trayIcon.Visible = true;
            inTray = true;
            clock.Stop();
            HideHoverControls();
            response.Hide();
            Hide();
            Save();
            if (qa) Report(time.ElapsedMilliseconds);
        }

        public void RestoreFromTray()
        {
            if (!inTray || IsDisposed) return;
            long now = time.ElapsedMilliseconds;
            waveQueued = hasPointer = false;
            held = pressing = dragging = fromToolbar = trackPhysicalButton = false;
            lostAt = lookIndex = pendingTap = -1;
            lastHeldPixel = null;
            entryFrame = null;
            bubbleUntil = lookUntil = eventMessageUntil = 0;
            waveStart = poseStartedAt = -1;
            eventPose = null;
            if (activity != null) { activityView = activity.Snapshot; activitySequence = activityView.Sequence; }
            tap.Cancel();
            flight.Reset();
            renderedFlight = false;
            idleMotion.Reset();
            heldMotion.Reset();
            player.ResumeAtRest(now);
            // The display configuration may have changed while the pet was put away.
            SetHeight(sizeDip);
            inTray = false;
            Show();
            shown = null;
            TickPet();
            clock.Start();
            trayIcon.Visible = false;
        }
        void DisposeTray()
        {
            if (trayIcon != null) { trayIcon.Visible = false; trayIcon.Dispose(); }
            if (trayMenu != null) trayMenu.Dispose();
            if (trayArtwork != null) trayArtwork.Dispose();
        }
    }
}
