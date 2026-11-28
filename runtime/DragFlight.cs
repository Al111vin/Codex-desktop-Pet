using System;

namespace QibaiDesktop
{
    sealed class DragFlight
    {
        const int LiftMs = 360, LandMs = 560, BeatMs = 1120;
        double lift;
        long lastTick, began;
        bool carrying;
        public double Amount { get { return lift * lift * (3 - 2 * lift); } }
        public double Phase { get; private set; }
        public bool Active { get { return carrying || lift > 0; } }
        public string State { get { return carrying ? "fly-front" : lift > 0 ? "fly-land" : null; } }

        public void SetCarrying(bool value, long now)
        {
            if (carrying == value) return;
            Advance(now);
            if (!Active)
            {
                began = lastTick = now;
                Phase = 0;
            }
            carrying = value;
        }

        public void Advance(long now)
        {
            if (!Active) return;
            long elapsed = Math.Max(0, now - lastTick);
            lastTick = now;
            lift = carrying ? Math.Min(1, lift + (double)elapsed / LiftMs)
                            : Math.Max(0, lift - (double)elapsed / LandMs);
            Phase = ((now - began) % BeatMs) / (double)BeatMs;
        }

        public string BlinkFile(long now, Cel[] blink, string rest)
        {
            if (!carrying || lift < 1 || now - began < 2300) return rest;
            long age = (now - began - 2300) % 4600;
            foreach (Cel cel in blink) if (age < cel.Until) return cel.File;
            return rest;
        }

        public void Reset() { carrying = false; lift = Phase = 0; }
    }
}
