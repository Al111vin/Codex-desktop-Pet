using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace QibaiDesktop
{
    sealed class Settings
    {
        public int sizeDip { get; set; }
        public int left { get; set; }
        public int top { get; set; }
        public string language { get; set; }
        public object petName { get; set; }
        // Keep the original JSON key so existing personal colors carry through upgrades.
        public object statusButtonColor { get; set; }
    }

    sealed partial class PetWindow : Form
    {
        public const int DefaultHeight = 409, MinHeight = 160, MaxHeight = 800;
        readonly Art art;
        readonly string dataFolder;
        readonly bool qa, startInTray;
        readonly IdlePlayer player;
        readonly DragFlight flight = new DragFlight();
        readonly FlightPose flightPose = new FlightPose();
        readonly TapReaction tap;
        readonly FrameCache cache;
        readonly HeldMotion heldMotion;
        readonly HeldMotion idleMotion;
        readonly IdlePose idlePose = new IdlePose();
        readonly HeldPose heldPose;
        readonly Layer layer = new Layer();
        readonly Timer clock = new Timer { Interval = 16 };
        readonly Stopwatch time = Stopwatch.StartNew();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly Queue<string> pending = new Queue<string>();
        long lostAt = -1, saveAfter = -1, preloadAt, reportAt;
        int sizeDip, wheelRemainder, downZone, downButton;
        int breathLevel, tailLevel, breathDirection = 1, tailDirection = 1;
        int idleBreathLevel, idleTailLevel;
        bool held, pressing, dragging, started, renderedFlight;
        bool fromToolbar, trackPhysicalButton;
        long releasedAt = -1;
        Point downAt, originalAt, releasePoint;
        Point? qaPointer, lastHeldPixel;
        Pixels frame, entryFrame, openArms;
        string shown, previousStatus;

        public PetWindow(Art art, string dataFolder, bool qa, bool startInTray = false)
        {
            this.art = art; this.dataFolder = dataFolder; this.qa = qa; this.startInTray = startInTray;
            cache = new FrameCache(art);
            heldMotion = new HeldMotion(new Random(Guid.NewGuid().GetHashCode()));
            idleMotion = new HeldMotion(new Random(Guid.NewGuid().GetHashCode()));
            heldPose = new HeldPose(art.Spec, cache);
            player = new IdlePlayer(art, new Random(Guid.NewGuid().GetHashCode()));
            tap = new TapReaction(art);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);

            var settings = Program.ReadSettings(Path.Combine(dataFolder, "settings.json"));
            IsEnglish = settings != null && settings.language == "en";
            customPetName = CleanPetName(settings == null ? null : settings.petName as string);
            sizeDip = settings == null ? DefaultHeight : Clamp(settings.sizeDip, MinHeight, MaxHeight);
            var screen = Screen.FromPoint(settings == null ? Cursor.Position : new Point(settings.left, settings.top));
            var area = screen.WorkingArea;
            var size = PhysicalSize(sizeDip, area);
            var start = settings == null
                ? new Point(area.Right - size.Width - Math.Min(area.Width / 8, 230), area.Bottom - size.Height - 24)
                : new Point(settings.left, settings.top);
            Bounds = new Rectangle(KeepOnScreen(start, size, area), size);

            BuildPetControls();
            if (settings != null) SetThemeColor(ReadThemeColor(settings.statusButtonColor as string));
            clock.Tick += delegate { TickPet(); };
        }

        static int Clamp(int value, int low, int high) { return Math.Max(low, Math.Min(value, Math.Max(low, high))); }
        static Point KeepOnScreen(Point at, Size size, Rectangle screen)
        {
            double dpi = Native.DpiAt(new Point(screen.Left + screen.Width/2, screen.Top + screen.Height/2)) / 96.0;
            int withToolbar = (int)Math.Ceiling(size.Height*.958 + 45*dpi);
            return new Point(Clamp(at.X, screen.Left, screen.Right - size.Width),
                Clamp(at.Y, screen.Top, screen.Bottom - Math.Max(size.Height, withToolbar)));
        }
        Size PhysicalSize(int dip, Rectangle area)
        {
            var center = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
            int height = (int)Math.Round(dip * Native.DpiAt(center) / 96.0);
            height = Math.Min(height, Math.Max(64, area.Height - 12));
            height = Math.Min(height, (int)((long)Math.Max(64, area.Width - 12) * art.Spec.height / art.Spec.width));
            return new Size(Math.Max(1, (int)Math.Round((double)height * art.Spec.width / art.Spec.height)), height);
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80000 | 0x80; return p; }
        }
        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        void PrepareSize()
        {
            shown = null;
            entryFrame = null;
            lastHeldPixel = null;
            cache.SetSize(Size);
            frame = cache.Get(art.Spec.rest);
            openArms = cache.Get(art.Spec.hold);
            flightPose.SetLayers(cache.Get(Art.FlightWings), cache.Get(Art.FlightBody), frame);
            pending.Clear();
            foreach (string action in new[] { "hug", "tap-head", "tap-wing", "blink", "cuff", "flap", "tilt" })
                foreach (Cel cel in art.Clips[action])
                    if (!cache.Contains(cel.File) && !pending.Contains(cel.File)) pending.Enqueue(cel.File);
            foreach (string action in new[] { "wave", "look" })
            {
                string file = art.Clips[action][0].File;
                if (!cache.Contains(file) && !pending.Contains(file)) pending.Enqueue(file);
            }
            preloadAt = time.ElapsedMilliseconds + 70;
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            started = true;
            PrepareSize();
            if (startInTray) { HideToTray(); return; }
            TickPet();
            clock.Start();
        }

        Point PetPointer() { return qaPointer ?? Cursor.Position; }
        Point Local(Point screen) { return new Point(screen.X - Left, screen.Y - Top); }
        bool Hit(Point local)
        {
            return (frame != null && frame.Contains(local)) || (held &&
                ((entryFrame != null && entryFrame.Contains(local)) || openArms.Contains(local) || cache.Get(art.Spec.rest).Contains(local)));
        }

        void TickPet()
        {
            if (!started || inTray || IsDisposed || !IsHandleCreated) return;
            long now = time.ElapsedMilliseconds;
            ReadActivity(now);
            PollVisibleQuota(now);
            Point pointer = PetPointer();
            TrackPressedPointer(pointer, now);
            flight.Advance(now);
            bool airborne = flight.Active;
            if (renderedFlight && !airborne && player.State == "idle") player.ResumeAtRest(now);
            Point local = Local(pointer);
            bool inside = Hit(local);
            // A still pointer can rest on an inhaling shoulder or a moving
            // tail tip. Keep that contact until the pointer actually moves.
            if (held && !dragging && player.State == "hold")
            {
                if (frame != null && frame.Contains(local)) lastHeldPixel = local;
                else if (lastHeldPixel == local) inside = true;
                else lastHeldPixel = null;
            }
            else lastHeldPixel = null;
            if (inside || pressing || menu.Visible)
            {
                lostAt = -1;
                if (!held) { entryFrame = frame; held = true; }
            }
            else if (held)
            {
                if (lostAt < 0) lostAt = now;
                if (now - lostAt >= 75) { held = false; entryFrame = null; lostAt = -1; }
            }
            bool fullyOpen = player.State == "hold";
            if (airborne) heldMotion.Reset();
            else heldMotion.Advance(now, fullyOpen && held && pendingTap < 0 && tap.State == null);
            // Close from the original open-arm drawing once breathing, a tail
            // sway, or a touch reaction has returned to that shared endpoint.
            bool finishingPose = fullyOpen && !heldMotion.Settled;
            if (airborne) player.ReturnForFlight(now);
            else player.Advance(now, held || pendingTap >= 0 || tap.State != null || finishingPose);
            string front = airborne && player.File == art.Spec.rest
                ? flight.BlinkFile(now, art.Clips["blink"], art.Spec.rest) : player.File;
            string nextFile = airborne ? front : ChooseInteractionFrame(front, now, pointer, held);
            bool animateHold = !airborne && player.State == "hold" && nextFile == art.Spec.hold;
            int breath = animateHold ? heldPose.BreathLevel(heldMotion.Breath) : 0;
            int tail = animateHold ? heldPose.TailLevel(heldMotion.Tail) : 0;
            bool idleFamily = !airborne && tap.State == null && !player.Greeting &&
                (nextFile == player.File || nextFile.StartsWith("look-",StringComparison.Ordinal));
            // The idle clock spans the whole shuffle. Blinking, tilting and
            // moving a sleeve change the source drawing without restarting it.
            if (airborne) idleMotion.Reset();
            else idleMotion.Advance(now, idleFamily && !held && !pressing);
            bool idleOverlay = !airborne && (idleFamily || (player.Greeting && !animateHold && nextFile == player.File));
            int ib = idleOverlay ? IdlePose.BreathLevel(idleMotion.Breath) : 0;
            int it = idleOverlay ? IdlePose.TailLevel(idleMotion.Tail) : 0;
            if (airborne || renderedFlight || shown != nextFile || breath != breathLevel || tail != tailLevel || ib != idleBreathLevel || it != idleTailLevel)
            {
                if (breath != breathLevel) breathDirection = Math.Sign(breath - breathLevel);
                if (tail != tailLevel) tailDirection = Math.Sign(tail - tailLevel);
                breathLevel = breath;
                tailLevel = tail;
                idleBreathLevel = ib;
                idleTailLevel = it;
                frame = animateHold ? heldPose.Render(breath, tail) : cache.Get(nextFile);
                if (airborne) frame = flightPose.Render(frame, flight.Amount, flight.Phase);
                if (ib != 0 || it != 0) frame = idlePose.Render(frame, ib, it);
                layer.Present(Handle, Location, frame);
                shown = nextFile;
                renderedFlight = airborne;
            }
            if (animateHold) heldPose.Prefetch(breath, tail, breath == 0 ? 1 : breathDirection, tail == 0 ? 1 : tailDirection);
            if (tap.State == null) player.PrefetchNext(cache);
            if (!pressing && (player.State == "idle" || player.State == "hold") && pending.Count != 0 && cache.HasRoom && now >= preloadAt && cache.CanPrefetch)
            {
                cache.PrefetchFrame(pending.Dequeue());
                preloadAt = now + 35;
            }
            if (saveAfter >= 0 && now >= saveAfter) Save();
            if (qa && now >= reportAt) Report(now);
            UpdatePetControls(now);
        }

        void ResizeBy(int steps)
        {
            SetHeight(Clamp((int)Math.Round(sizeDip * Math.Pow(1.10, steps)), MinHeight, MaxHeight));
        }
        void SetHeight(int value)
        {
            var center = new Point(Left + Width / 2, Top + Height / 2);
            var area = Screen.FromPoint(center).WorkingArea;
            var size = PhysicalSize(value, area);
            var next = new Point(Left + (Width - size.Width) / 2, Top + Height - size.Height);
            sizeDip = value;
            Bounds = new Rectangle(KeepOnScreen(next, size, area), size);
            if (started) { PrepareSize(); TickPet(); }
            saveAfter = time.ElapsedMilliseconds + 240;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Hit(e.Location)) return;
            downZone = frame != null && frame.Contains(e.Location) ? art.TapZoneAt(e.Location, Size) : -1;
            BeginPress(this, e.Location);
        }
        void BeginPress(Control source, Point local)
        {
            if (pressing || menu.Visible) return;
            fromToolbar = source == toolbar;
            if (!fromToolbar) CloseTaskPanel();
            downButton = fromToolbar ? toolbar.ButtonAt(local) : -1;
            downAt = qaPointer ?? source.PointToScreen(local);
            originalAt = Location;
            pressing = true;
            dragging = false;
            releasedAt = -1;
            trackPhysicalButton = !qaPointer.HasValue && Native.PrimaryButtonDown();
            source.Capture = true;
        }
        void MovePress(Point at)
        {
            int dx = at.X - downAt.X, dy = at.Y - downAt.Y;
            if (!dragging)
            {
                if (Math.Abs(dx) + Math.Abs(dy) < 5) return;
                dragging = true;
                CloseTaskPanel();
                flight.SetCarrying(true, time.ElapsedMilliseconds);
                pendingTap = -1;
                tap.Cancel();
                waveQueued = false;
                waveStart = -1;
                lookUntil = 0;
            }
            Point next = KeepOnScreen(new Point(originalAt.X + dx, originalAt.Y + dy), Size, Screen.FromPoint(at).WorkingArea);
            if (next == Location) return;
            Location = next;
        }
        void TrackPressedPointer(Point at, long now)
        {
            // A background layered window can stop receiving mouse moves once the
            // pointer leaves its painted pixels. Only track a press that began here.
            if (!pressing || qaPointer.HasValue) return;
            if (trackPhysicalButton && Native.PrimaryButtonDown())
            {
                releasedAt = -1;
                MovePress(at);
                return;
            }
            if (!trackPhysicalButton && (fromToolbar ? toolbar.Capture : Capture)) return;
            // Prefer the queued up event and its precise release coordinates.
            if (releasedAt < 0) { releasedAt = now; releasePoint = at; }
            if (now - releasedAt >= 50) EndPress(releasePoint);
        }
        void EndPress(Point at)
        {
            if (!pressing) return;
            MovePress(at);
            bool moved = dragging, bar = fromToolbar;
            pressing = dragging = fromToolbar = trackPhysicalButton = false;
            if (Capture) Capture = false;
            if (bar && toolbar.Capture) toolbar.Capture = false;
            if (moved)
            {
                flight.SetCarrying(false, time.ElapsedMilliseconds);
                held = Hit(Local(at));
                if (!held) entryFrame = null;
                var area = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).WorkingArea;
                if (PhysicalSize(sizeDip, area) != Size) SetHeight(sizeDip);
                saveAfter = time.ElapsedMilliseconds + 180;
            }
            else if (bar)
            {
                if (downButton >= 0 && toolbar.ButtonAt(toolbar.PointToClient(at)) == downButton)
                    toolbar.Choose(downButton);
            }
            else if (downZone >= 0 && Hit(Local(at))) HandlePetTap(downZone);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            PointerMoved();
        }
        void PointerMoved()
        {
            if (pressing && (!trackPhysicalButton || Native.PrimaryButtonDown())) MovePress(PetPointer());
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) EndPress(qaPointer ?? PointToScreen(e.Location));
        }
        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84, WM_MOUSEACTIVATE = 0x21, WM_MOUSEWHEEL = 0x20A, WM_CONTEXTMENU = 0x7B;
            if (m.Msg == 0x100 && m.WParam.ToInt32() == (int)Keys.Escape && panelRequested)
            { CloseTaskPanel(); m.Result = IntPtr.Zero; return; }
            if (m.Msg == WM_NCHITTEST && started)
            {
                long pos = m.LParam.ToInt64();
                var local = Local(new Point((short)(pos & 65535), (short)((pos >> 16) & 65535)));
                m.Result = new IntPtr(Hit(local) ? 1 : -1);
                return;
            }
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = new IntPtr(3); return; }
            if (m.Msg == WM_MOUSEWHEEL && started)
            {
                int delta = (short)((m.WParam.ToInt64() >> 16) & 65535);
                wheelRemainder += delta;
                int steps = wheelRemainder / 120;
                if (steps != 0) { wheelRemainder %= 120; ResizeBy(steps); }
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == WM_CONTEXTMENU && started)
            {
                long pos = m.LParam.ToInt64();
                var at = pos == -1 ? new Point(Left + Width / 2, Top + Height / 2)
                    : new Point((short)(pos & 65535), (short)((pos >> 16) & 65535));
                ShowPetMenu(at);
                m.Result = IntPtr.Zero;
                return;
            }
            if (qa && (m.Msg == 0x8051 || m.Msg == 0x8052))
            {
                qaPointer = m.Msg == 0x8051 ? (Point?)new Point(m.WParam.ToInt32(), m.LParam.ToInt32()) : null;
                TickPet();
                return;
            }
            base.WndProc(ref m);
        }
        void Report(long now)
        {
            reportAt = now + 48;
            string text = Program.Json.Serialize(new { state = flight.State ?? tap.State ?? player.State, frame = shown,
                hugMs = player.HugMs, hugDurationMs = player.HugDurationMs,
                breathLevel = breathLevel, tailLevel = tailLevel,
                idleBreathLevel = idleBreathLevel, idleTailLevel = idleTailLevel,
                idleBreath = idleMotion.Breath, idleTail = idleMotion.Tail, inTray = inTray,
                pressing = pressing, dragging = dragging, flightPhase = flight.Phase, flightAmount = flight.Amount, left = Left, top = Top,
                  width = Width, height = Height, sizeDip = sizeDip, visible = Visible, hovered = held,
                  codexAvailable = activityView!=null && activityView.Available,
                  codexActive = activityView==null?0:activityView.ActiveCount,
                  codexEvent = activityView==null?"":activityView.Kind, codexMessage = ActivityMessage(now),
                  remoteState=remoteView.State,remoteOnline=remoteView.Online,remoteSummary=remoteView.Summary,remoteAlerts=remoteAlerts,remoteTransport=remoteView.Transport,
                  language = IsEnglish?"en":"zh-CN" });
            if (text == previousStatus) return;
            previousStatus = text;
            Program.WriteAtomic(Path.Combine(dataFolder, "status.json"), text);
        }
        void Save()
        {
            saveAfter = -1;
            Program.WriteAtomic(Path.Combine(dataFolder, "settings.json"), Program.Json.Serialize(
                new Settings { sizeDip = sizeDip, left = Left, top = Top, language = IsEnglish?"en":"zh-CN", petName = customPetName,
                    statusButtonColor = customThemeColor.HasValue ? "#" + (customThemeColor.Value.ToArgb() & 0xffffff).ToString("X6") : null }));
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            Save();
            base.OnFormClosed(e);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { started = false; clock.Dispose(); DisposePetControls(); menu.Dispose(); layer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
