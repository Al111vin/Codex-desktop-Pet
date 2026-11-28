using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace QibaiDesktop
{
    sealed class ArtSpec
    {
        public int width { get; set; }
        public int height { get; set; }
        public string rest { get; set; }
        public string hold { get; set; }
        public HeldArtSpec holdLife { get; set; }
        public Dictionary<string, object[][]> actions { get; set; }
    }

    sealed class Cel
    {
        public readonly string File;
        public readonly int Until;
        public Cel(string file, int until) { File = file; Until = until; }
    }

    sealed class Art
    {
        readonly string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "art");
        readonly bool embedded;
        readonly MotionAtlas motionAtlas;
        public readonly ArtSpec Spec;
        readonly byte[] tapZones;
        public readonly Dictionary<string, Cel[]> Clips = new Dictionary<string, Cel[]>();
        public readonly HashSet<string> Files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static readonly string[] Actions = { "blink", "cuff", "flap", "tilt" };
        public const string FlightWings = "flight-wings.png", FlightBody = "flight-body.png";

        public Art()
        {
            embedded = Assembly.GetExecutingAssembly().GetManifestResourceInfo("Qibai.Art.art.json") != null;
            motionAtlas = new MotionAtlas(Assembly.GetExecutingAssembly());
            using (Stream stream = Open("art.json"))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                Spec = new JavaScriptSerializer().Deserialize<ArtSpec>(reader.ReadToEnd());
            if (Spec == null || Spec.width < 100 || Spec.width > 4096 || Spec.height < 100 || Spec.height > 4096)
                throw new InvalidDataException("图像尺寸无效。");
            AddFile(Spec.rest);
            AddFile(Spec.hold);
            AddFile(FlightBody);
            AddFile(FlightWings);
            var life = Spec.holdLife;
            if (life == null || life.breath == null || life.breath.Length < 2 || life.breath[0] != Spec.hold ||
                life.tail == null || life.tail.Length < 3 || life.tail.Length % 2 != 1 ||
                life.tail[life.tail.Length / 2] != Spec.hold || life.tailRect == null || life.tailRect.Length != 4)
                throw new InvalidDataException("拥抱姿势图层不完整。");
            var rect = life.tailRect;
            if (rect[0] < 0 || rect[1] < 0 || rect[2] > Spec.width || rect[3] > Spec.height ||
                rect[2] <= rect[0] || rect[3] <= rect[1]) throw new InvalidDataException("尾巴绘制区域无效。");
            foreach (string name in life.breath) AddFile(name);
            foreach (string name in life.tail) AddFile(name);
            tapZones = ReadTapZones();
            foreach (string action in new[] { "blink", "cuff", "flap", "tilt", "hug", "look", "wave", "tap-head", "tap-wing", "codex-work" })
            {
                object[][] sequence;
                if (Spec.actions == null || !Spec.actions.TryGetValue(action, out sequence) ||
                    sequence == null || sequence.Length < 1 || sequence.Length > 120)
                    throw new InvalidDataException("缺少动作 " + action);
                var cels = new List<Cel>();
                int duration = 0;
                foreach (object[] row in sequence)
                {
                    if (row == null || row.Length != 2) throw new InvalidDataException(action);
                    string file = row[0] as string;
                    AddFile(file);
                    int ms = Convert.ToInt32(row[1]);
                    if (ms < 1 || ms > 10000) throw new InvalidDataException(action);
                    duration = checked(duration + ms);
                    cels.Add(new Cel(file, duration));
                }
                Clips.Add(action, cels.ToArray());
            }
            if (Clips["look"].Length != 16) throw new InvalidDataException("视线序列无效。");
            Cel[] hug = Clips["hug"];
            if (hug.Length < 4 || hug[0].File != Spec.rest || hug[hug.Length - 1].File != Spec.hold)
                throw new InvalidDataException("拥抱动作的首尾姿势不完整。");
        }

        void AddFile(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("无效图像文件。");
            Files.Add(name);
        }

        Stream Open(string name)
        {
            if (!embedded) return File.OpenRead(Path.Combine(directory, name));
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Qibai.Art." + name);
            if (stream == null) throw new FileNotFoundException("找不到图像 " + name);
            return stream;
        }

        byte[] ReadTapZones()
        {
            using (Stream stream = Open("tap-zones.png"))
            using (var source = new Bitmap(stream))
            using (var rgb = new Bitmap(Spec.width, Spec.height, PixelFormat.Format24bppRgb))
            {
                if (source.Size != rgb.Size) throw new InvalidDataException("点击区域和动作画布尺寸不一致。");
                using (Graphics g = Graphics.FromImage(rgb)) g.DrawImageUnscaled(source, 0, 0);
                var data = rgb.LockBits(new Rectangle(Point.Empty, rgb.Size),
                    ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    int w = rgb.Width, h = rgb.Height;
                    var map = new byte[w * h];
                    var row = new byte[w * 3];
                    for (int y = 0; y < h; y++)
                    {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                        for (int x = 0; x < w; x++)
                        {
                            byte zone = row[x * 3 + 2];
                            if (zone > 3) throw new InvalidDataException("未知的点击区域。");
                            map[y * w + x] = zone;
                        }
                    }
                    return map;
                }
                finally { rgb.UnlockBits(data); }
            }
        }

        public int TapZoneAt(Point point, Size rendered)
        {
            if (point.X < 0 || point.Y < 0 || point.X >= rendered.Width || point.Y >= rendered.Height) return 3;
            int x = (int)((2L * point.X + 1) * Spec.width / (rendered.Width * 2L));
            int y = (int)((2L * point.Y + 1) * Spec.height / (rendered.Height * 2L));
            return tapZones[y * Spec.width + x];
        }

        public Pixels Rasterize(string file, Size size)
        {
            Bitmap packed = motionAtlas.TryGetBitmap(file);
            using (Stream stream = packed == null ? Open(file) : null)
            using (var master = packed ?? new Bitmap(stream))
            using (var canvas = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
            {
                if (master.Width != Spec.width || master.Height != Spec.height)
                    throw new InvalidDataException("画布尺寸不一致：" + file);
                using (Graphics g = Graphics.FromImage(canvas))
                using (var edges = new ImageAttributes())
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    edges.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(master, new Rectangle(Point.Empty, size),
                        0, 0, master.Width, master.Height, GraphicsUnit.Pixel, edges);
                }
                var area = new Rectangle(Point.Empty, size);
                var locked = canvas.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    var bytes = new byte[size.Width * size.Height * 4];
                    if (locked.Stride == size.Width * 4)
                        Marshal.Copy(locked.Scan0, bytes, 0, bytes.Length);
                    else for (int y = 0; y < size.Height; y++)
                        Marshal.Copy(IntPtr.Add(locked.Scan0, y * locked.Stride), bytes, y * size.Width * 4, size.Width * 4);
                    return new Pixels(bytes, size.Width, size.Height);
                }
                finally { canvas.UnlockBits(locked); }
            }
        }
    }

    sealed class Pixels
    {
        public readonly byte[] Bgra;
        public readonly int Width, Height;
        public Pixels(byte[] bytes, int width, int height) { Bgra = bytes; Width = width; Height = height; }
        public bool Contains(Point point)
        {
            return point.X >= 0 && point.X < Width && point.Y >= 0 && point.Y < Height
                && Bgra[(point.Y * Width + point.X) * 4 + 3] >= 16;
        }
    }

    sealed class FrameCache
    {
        readonly Art art;
        readonly Dictionary<string, Pixels> pictures = new Dictionary<string, Pixels>();
        readonly LinkedList<string> recentlyUsed = new LinkedList<string>();
        Size size;
        int maxFrames;
        sealed class Prefetch
        {
            public string Name;
            public Size Size;
            public Pixels Frame;
            public volatile bool Finished;
        }
        Prefetch pending;
        public FrameCache(Art art) { this.art = art; }
        public void SetSize(Size target)
        {
            if (size == target) return;
            size = target;
            pictures.Clear();
            recentlyUsed.Clear();
            maxFrames = Math.Max(4, 128 * 1024 * 1024 / (target.Width * target.Height * 4));
        }
        public Pixels Get(string file)
        {
            Collect();
            Pixels frame;
            if (pictures.TryGetValue(file, out frame)) recentlyUsed.Remove(file);
            else
            {
                frame = art.Rasterize(file, size);
                Store(file,frame);
                return frame;
            }
            recentlyUsed.AddLast(file);
            return frame;
        }
        void Store(string name, Pixels pixels)
        {
            if (pictures.Count >= maxFrames)
            {
                pictures.Remove(recentlyUsed.First.Value);
                recentlyUsed.RemoveFirst();
            }
            pictures.Add(name,pixels);
            recentlyUsed.AddLast(name);
        }
        void Collect()
        {
            if (pending == null || !pending.Finished) return;
            if (pending.Frame != null && pending.Size == size && !pictures.ContainsKey(pending.Name))
                Store(pending.Name,pending.Frame);
            pending=null;
        }
        public bool CanPrefetch { get { Collect(); return pending == null; } }
        public void PrefetchFrame(string name)
        {
            if (!CanPrefetch || pictures.ContainsKey(name)) return;
            var job = new Prefetch { Name=name, Size=size };
            pending=job;
            ThreadPool.QueueUserWorkItem(delegate {
                try { job.Frame=art.Rasterize(job.Name,job.Size); }
                catch (IOException) { } // A foreground request can retry a failed preload.
                catch (ArgumentException) { }
                finally { job.Finished=true; }
            });
        }
        public bool HasRoom { get { return pictures.Count < maxFrames; } }
        public bool Contains(string file) { return pictures.ContainsKey(file); }
    }

    sealed class IdlePlayer
    {
        readonly Art art;
        readonly Random random;
        readonly string[] order = (string[])Art.Actions.Clone();
        int nextAction = Art.Actions.Length;
        long began, nextAt, lastUpdate;
        bool wasHovered, settling;
        int settleFrom, settleTo, settleDuration;
        long settleStart;
        int currentCel;
        public string State { get; private set; }
        public string File { get; private set; }
        public int HugMs { get; private set; }
        public int HugDurationMs { get; private set; }
        public bool Greeting { get { return State == "hug-open" || State == "hug-close" || State == "hold"; } }

        public IdlePlayer(Art art, Random random)
        {
            this.art = art;
            this.random = random;
            Cel[] hug = art.Clips["hug"];
            HugDurationMs = hug[hug.Length - 1].Until;
            Rest(0);
        }
        void Rest(long now)
        {
            State = "idle";
            File = art.Spec.rest;
            nextAt = now + random.Next(2300, 6701);
        }
        public void ResumeAtRest(long now)
        {
            settling = wasHovered = false;
            HugMs = 0;
            lastUpdate = now;
            Rest(now);
        }

        public void ReturnForFlight(long now)
        {
            // Close the painted hug in order while the feet lift. A pickup
            // partway through an idle gesture follows its usual return cels.
            if (Greeting)
            {
                long dt = Math.Max(0, now - lastUpdate);
                HugMs = (int)Math.Max(0, HugMs - dt * 3);
                wasHovered = false;
                lastUpdate = now;
                if (HugMs == 0) { ResumeAtRest(now); return; }
                State = "hug-close";
                File = FrameAt(art.Clips["hug"], HugMs);
                return;
            }
            if (State == "idle") { lastUpdate = now; return; }
            if (!settling)
            {
                Settle(now);
                if (!settling) { ResumeAtRest(now); return; }
            }
            Advance(now, false);
        }
        string NextAction()
        {
            if (nextAction == order.Length)
            {
                string previous = order[order.Length - 1];
                for (int i = order.Length - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    string temp = order[i]; order[i] = order[j]; order[j] = temp;
                }
                if (began > 0 && order[0] == previous)
                {
                    int other = random.Next(1, order.Length);
                    order[0] = order[other]; order[other] = previous;
                }
                nextAction = 0;
            }
            return order[nextAction++];
        }
        string FrameAt(Cel[] clip, long position)
        {
            for (currentCel = 0; currentCel < clip.Length - 1; currentCel++)
                if (position < clip[currentCel].Until) break;
            return clip[currentCel].File;
        }
        public void PrefetchNext(FrameCache cache)
        {
            if (!cache.CanPrefetch || (State != "tilt" && State != "hug-open" && State != "hug-close")) return;
            Cel[] clip = art.Clips[Greeting ? "hug" : State];
            int step = State == "hug-close" || (settling && settleTo < settleFrom) ? -1 : 1;
            for (int n=1; n<=6; n++)
            {
                int i=currentCel+n*step;
                if (i<0 || i>=clip.Length) break;
                if (!cache.Contains(clip[i].File)) { cache.PrefetchFrame(clip[i].File); break; }
            }
        }
        void Settle(long now)
        {
            Cel[] clip = art.Clips[State];
            int end = clip[clip.Length - 1].Until;
            int first = clip[0].File == art.Spec.rest ? clip[0].Until : 0;
            int last = clip[clip.Length - 1].File == art.Spec.rest ? clip[clip.Length - 2].Until : end;
            settleFrom = Math.Max(first, Math.Min(last, (int)(now - began)));
            settleTo = settleFrom - first < last - settleFrom ? first : last;
            settleStart = now;
            settleDuration = Math.Min(280, Math.Abs(settleTo - settleFrom));
            settling = settleDuration > 0;
        }
        public void Advance(long now, bool hover)
        {
            long dt = Math.Max(0, now - lastUpdate);
            lastUpdate = now;
            if (hover != wasHovered)
            {
                if (hover && !Greeting && !settling && State != "idle" && File != art.Spec.rest) Settle(now);
                wasHovered = hover;
                dt = 0;
            }
            if (settling)
            {
                long age = now - settleStart;
                if (age < settleDuration)
                {
                    long position = settleFrom + (settleTo - settleFrom) * age / settleDuration;
                    File = FrameAt(art.Clips[State], position);
                    return;
                }
                settling = false;
                dt = 0;
                Rest(now);
            }
            if (hover || Greeting)
            {
                long position = HugMs + (hover ? dt : -dt);
                HugMs = (int)Math.Max(0, Math.Min(HugDurationMs, position));
                if (!hover && HugMs == 0) { Rest(now); return; }
                State = hover ? (HugMs == HugDurationMs ? "hold" : "hug-open") : "hug-close";
                File = FrameAt(art.Clips["hug"], HugMs);
                return;
            }
            if (State == "idle")
            {
                if (now < nextAt) return;
                State = NextAction();
                began = now;
            }
            Cel[] active = art.Clips[State];
            if (now - began < active[active.Length-1].Until)
            { File = FrameAt(active,now-began); return; }
            Rest(now);
        }
    }
}
