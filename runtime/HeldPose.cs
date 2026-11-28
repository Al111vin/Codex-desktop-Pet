using System;
using System.Drawing;

namespace QibaiDesktop
{
    sealed class HeldArtSpec
    {
        public string[] breath { get; set; }
        public string[] tail { get; set; }
        public int[] tailRect { get; set; }
    }

    // Both sets of drawings are registered to the same open-arm pose. The
    // tail patch is behind the stationary lower dress, below all breathing ink.
    sealed class HeldPose
    {
        readonly ArtSpec art;
        readonly FrameCache cache;
        readonly int tailCenter;
        Pixels composite;
        Rectangle tailArea;

        public HeldPose(ArtSpec art, FrameCache cache)
        {
            this.art = art;
            this.cache = cache;
            tailCenter = art.holdLife.tail.Length / 2;
        }
        public int BreathLevel(double value) { return (int)Math.Round(value * (art.holdLife.breath.Length - 1)); }
        public int TailLevel(double value) { return (int)Math.Round(value * tailCenter); }

        public Pixels Render(int breath, int tail)
        {
            if (tail == 0) return cache.Get(art.holdLife.breath[breath]);
            Pixels tailFrame = cache.Get(art.holdLife.tail[tailCenter + tail]);
            if (breath == 0) return tailFrame;
            Pixels body = cache.Get(art.holdLife.breath[breath]);
            int width = body.Width, height = body.Height;
            if (composite == null || composite.Width != width || composite.Height != height)
            {
                composite = new Pixels(new byte[body.Bgra.Length], width, height);
                int[] r = art.holdLife.tailRect;
                // Include the interpolation footprint of the scaled artwork.
                tailArea = Rectangle.FromLTRB(
                    Math.Max(0, width * r[0] / art.width - 2),
                    Math.Max(0, height * r[1] / art.height - 2),
                    Math.Min(width, (int)Math.Ceiling((double)width * r[2] / art.width) + 2),
                    Math.Min(height, (int)Math.Ceiling((double)height * r[3] / art.height) + 2));
            }
            Buffer.BlockCopy(body.Bgra, 0, composite.Bgra, 0, body.Bgra.Length);
            int offset = 4 * (tailArea.Top * width + tailArea.Left);
            for (int y = tailArea.Top; y < tailArea.Bottom; y++, offset += 4 * width)
                Buffer.BlockCopy(tailFrame.Bgra, offset, composite.Bgra, offset, 4 * tailArea.Width);
            return composite;
        }
        public void Prefetch(int breath, int tail, int breathDirection, int tailDirection)
        {
            if (!cache.CanPrefetch) return;
            for (int ahead = 1; ahead <= 3; ahead++)
            {
                int t = tailCenter + tail + ahead * tailDirection;
                if (t >= 0 && t < art.holdLife.tail.Length && !cache.Contains(art.holdLife.tail[t]))
                { cache.PrefetchFrame(art.holdLife.tail[t]); return; }
                int b = breath + ahead * breathDirection;
                if (b >= 0 && b < art.holdLife.breath.Length && !cache.Contains(art.holdLife.breath[b]))
                { cache.PrefetchFrame(art.holdLife.breath[b]); return; }
            }
        }
    }
}
