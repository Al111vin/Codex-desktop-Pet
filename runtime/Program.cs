using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Reflection;

[assembly: AssemblyTitle("绮白桌宠")]
[assembly: AssemblyProduct("绮白桌宠")]
[assembly: AssemblyDescription("绮白独立桌宠")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace QibaiDesktop
{
    static class Program
    {
        internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static Settings ReadSettings(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                var data = Json.Deserialize<Settings>(File.ReadAllText(file, Utf8));
                return data != null && data.sizeDip >= PetWindow.MinHeight && data.sizeDip <= PetWindow.MaxHeight ? data : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
        public static void WriteAtomic(string file, string content)
        {
            string temp = file + ".new";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
                File.WriteAllText(temp, content, Utf8);
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }
        static object CheckDragFlight(Art art, Size size)
        {
            var flight = new DragFlight();
            flight.SetCarrying(true, 0);
            flight.Advance(160);
            double lift = flight.Amount;
            Require(lift > 0 && lift < 1, "起飞没有渐入。");
            flight.Advance(1200);
            double firstPhase = flight.Phase;
            flight.Advance(1480);
            Require(flight.State == "fly-front" && flight.Amount == 1 && flight.Phase != firstPhase,
                "悬停时没有继续振翅。");
            var cache = new FrameCache(art);
            cache.SetSize(size);
            var rest = cache.Get(art.Spec.rest);
            var rig = new FlightPose();
            rig.SetLayers(cache.Get(Art.FlightWings), cache.Get(Art.FlightBody), rest);
            Require(rig.Render(rest, 0, .5) == rest, "着地没有还原正面原画。");
            var first = (byte[])rig.Render(rest, 1, .15).Bgra.Clone();
            var second = rig.Render(rest, 1, .65).Bgra;
            int changed = 0;
            for (int i = 3; i < first.Length; i += 4)
                if (Math.Abs(first[i] - second[i]) > 32) changed++;
            Require(changed > 80, "悬空时轮廓没有随振翅变化。");
            flight.SetCarrying(false, 1480);
            flight.Advance(1700);
            double landing = flight.Amount;
            Require(landing < 1 && landing > 0 && flight.State == "fly-land", "松手没有逐渐着地。");
            flight.SetCarrying(true, 1700);
            Require(flight.Amount == landing, "再次拖起时姿势跳变。");
            flight.Advance(1800);
            Require(flight.Amount > landing, "再次拖起没有衔接。");
            flight.SetCarrying(false, 1800);
            flight.Advance(2500);
            Require(!flight.Active && flight.Amount == 0, "落稳后仍悬空。");
            return new { frontFacing = true, wingSilhouetteChanges = changed, landingCanReverse = true };
        }
        static object CheckTaps(Art art)
        {
            var display = new Size(378, 409);
            int head = art.TapZoneAt(new Point(189, 114), display);
            int wing = art.TapZoneAt(new Point(72, 249), display);
            Require(head == 0 && wing == 1 && art.TapZoneAt(new Point(189, 297), display) == 3,
                "头顶、翅膀或裙装的点击区域偏移。");

            var tap = new TapReaction(art);
            var nod = art.Clips["tap-head"];
            var beat = art.Clips["tap-wing"];
            int nodMs = nod[nod.Length - 1].Until, beatMs = beat[beat.Length - 1].Until;
            tap.Start(head, 0);
            var headFrames = new HashSet<string>();
            foreach (var cel in nod)
            {
                int t = cel.Until - 1;
                tap.Start(head, t);
                string frame = tap.Advance(t);
                Require(frame == cel.File, "连续摸头中断了正在播放的动作。");
                headFrames.Add(frame);
            }
            Require(headFrames.Count >= 3 && tap.Advance(nodMs) == null, "摸头动作没有完整收回。");
            tap.Start(head, 10000);
            tap.Start(wing, 10016);
            var wingFrames = new HashSet<string>();
            foreach (var cel in beat)
            {
                string frame = tap.Advance(10016 + cel.Until - 1);
                Require(tap.State == "tap-wing" && frame == cel.File, "触碰翅膀未切换到相应动作。");
                wingFrames.Add(frame);
            }
            Require(wingFrames.Count >= 3 && tap.Advance(10016 + beatMs) == null, "扇翅动作没有完整收回。");
            tap.Start(head, 20000); tap.Cancel();
            Require(tap.Advance(20016) == null, "拖动后仍播放点击动作。");
            return new { headMs = nodMs, wingMs = beatMs, uniqueHeadFrames = headFrames.Count,
                uniqueWingFrames = wingFrames.Count };
        }

        static void CheckHeldLayers(Art art, Size size)
        {
            var cache = new FrameCache(art);
            cache.SetSize(size);
            var pose = new HeldPose(art.Spec,cache);
            var neutral = cache.Get(art.Spec.hold).Bgra;
            var inhale = pose.Render(pose.BreathLevel(1),0).Bgra;
            foreach (int direction in new[] { -1, 1 })
            {
                int level = pose.TailLevel(direction);
                var tail = pose.Render(0,level).Bgra;
                var both = pose.Render(pose.BreathLevel(1),level).Bgra;
                int bodyChanges=0, tailChanges=0;
                for (int i=0; i<both.Length; i++)
                {
                    bool bodyMoves=inhale[i]!=neutral[i], tailMoves=tail[i]!=neutral[i];
                    Require(!(bodyMoves && tailMoves) && both[i]==(tailMoves ? tail[i] : inhale[i]),
                        "呼吸或尾摆图层的缩放接缝不一致。");
                    if (bodyMoves) bodyChanges++;
                    if (tailMoves) tailChanges++;
                }
                Require(bodyChanges>100 && tailChanges>20,"拥抱时呼吸或尾摆的画面没有变化。");
            }
        }
        static void SelfTest(string file)
        {
            var art = new Art();
            var size = new Size(192, (int)Math.Round(192.0 * art.Spec.height / art.Spec.width));
            Pixels neutral = art.Rasterize(art.Spec.rest, size);
            Pixels hug = art.Rasterize(art.Spec.hold, size);
            int changed = 0, added = 0;
            for (int i = 0; i < neutral.Bgra.Length; i += 4)
            {
                if (Math.Abs(neutral.Bgra[i + 3] - hug.Bgra[i + 3]) > 32) changed++;
                if (neutral.Bgra[i + 3] <= 8 && hug.Bgra[i + 3] >= 64) added++;
            }
            Require(!neutral.Contains(Point.Empty) && changed > 60 && added > 50, "悬停轮廓或透明底异常。");
            foreach (string name in art.Files)
            {
                var frame = art.Rasterize(name, size);
                Require(!frame.Contains(Point.Empty) && (name == Art.FlightWings || frame.Contains(new Point(size.Width / 2, size.Height / 2))),
                    "空白或不透明背景：" + name);
            }
            var player = new IdlePlayer(art, new Random(1327));
            var seen = new HashSet<string>();
            var transitions = new List<string>();
            string before = "idle";
            for (long ms = 0; ms < 200000; ms += 16)
            {
                player.Advance(ms, false);
                if (player.State != before && player.State != "idle")
                {
                    seen.Add(player.State);
                    Require(transitions.Count == 0 || transitions[transitions.Count - 1] != player.State, "重复待机动作。");
                    transitions.Add(player.State);
                }
                before = player.State;
            }
            Require(seen.SetEquals(Art.Actions) && transitions.Count > 15, "随机动作不全。");
            player = new IdlePlayer(art, new Random(1327));
            int openMs = player.HugDurationMs;
            player.Advance(0, true);
            player.Advance(openMs / 2, true);
            string midway = player.File;
            Require(midway != art.Spec.rest && midway != art.Spec.hold, "张臂中间动作缺失。");
            player.Advance(openMs / 2, false);
            Require(player.File == midway, "移开鼠标时姿势跳变。");
            player.Advance(openMs / 2 + 80, false);
            Require(player.HugMs == openMs / 2 - 80, "收臂未从当前姿势开始。");
            string returning = player.File;
            player.Advance(openMs / 2 + 80, true);
            Require(player.File == returning, "再次移入时姿势跳变。");
            player.Advance(5000000, true);
            Require(player.State == "hold" && player.File == art.Spec.hold, "悬停提前结束。");
            player.Advance(5000016, false);
            player.Advance(5000016 + openMs, false);
            Require(player.State == "idle" && player.File == art.Spec.rest, "移开后没有恢复。");
            object flightCheck = CheckDragFlight(art, size);
            CheckHeldLayers(art,new Size(148,160));
            CheckHeldLayers(art,new Size(378,409));
            File.WriteAllText(file, Json.Serialize(new { ok = true, artwork = art.Files.Count,
                actions = Art.Actions, heldAfterMs = 4800000, randomizedSample = transitions, gainedHugPixels = added,
                dragFlight = flightCheck, tapReactions = CheckTaps(art) }), Utf8);
        }
        static string InstanceName(string folder)
        {
            using (var sha = SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Utf8.GetBytes(Path.GetFullPath(folder).ToUpperInvariant()));
                return @"Local\QibaiPet." + BitConverter.ToString(digest, 0, 10).Replace("-", "");
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QibaiPet");
            bool test = args.Length == 2 && args[0] == "--self-test";
            bool qa = args.Length == 2 && args[0] == "--qa";
            bool startInTray = args.Length == 1 && args[0] == "--tray";
            bool fromCodex = args.Length == 1 && args[0] == StartWithCodex.LaunchArgument;
            try
            {
                if (test)
                {
                    SelfTest(Path.GetFullPath(args[1]));
                    return 0;
                }
                if (args.Length != 0 && !qa && !startInTray && !fromCodex) throw new ArgumentException("启动参数无效。");
                if (qa) data = Path.GetFullPath(args[1]);
                bool first;
                string instance = InstanceName(data);
                using (var restore = new EventWaitHandle(false,EventResetMode.AutoReset,instance+".Restore"))
                using (var mutex = new Mutex(true, instance, out first))
                {
                    if (!first) { if (!startInTray && !fromCodex) restore.Set(); return 0; }
                    try
                    {
                        Native.EnableDpi();
                        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        using (var pet = new PetWindow(new Art(), data, qa, startInTray))
                        {
                            // Relaunching the same shortcut can bring a hidden pet back.
                            // Wait without polling while both the pet and tray are idle.
                            RegisteredWaitHandle listener = null;
                            pet.Shown += delegate {
                                listener = ThreadPool.RegisterWaitForSingleObject(restore,delegate {
                                    try { pet.BeginInvoke(new Action(pet.RestoreFromTray)); }
                                    catch (InvalidOperationException) { } // The window has closed.
                                },null,Timeout.Infinite,false);
                            };
                            try { Application.Run(pet); }
                            finally { if(listener != null)listener.Unregister(null); }
                        }
                    }
                    finally { mutex.ReleaseMutex(); }
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (test)
                {
                    try { File.WriteAllText(args[1], Json.Serialize(new { ok = false, error = ex.ToString() }), Utf8); }
                    catch (IOException) { }
                }
                else
                {
                    string errorLog=Path.Combine(data,"error.txt");
                    WriteAtomic(errorLog,ex.ToString());
                    if(!qa){
                        var preferences=ReadSettings(Path.Combine(data,"settings.json"));
                        bool en=preferences!=null && preferences.language=="en";
                        string reason=en?"Qibai could not start. You can find the details in":"绮白暂时无法启动。详细信息已保存到";
                        MessageBox.Show(reason+"\n"+errorLog,en?"Qibai Desktop Pet":"绮白桌宠",MessageBoxButtons.OK,MessageBoxIcon.Information);
                    }
                }
                return 1;
            }
        }
    }
}
