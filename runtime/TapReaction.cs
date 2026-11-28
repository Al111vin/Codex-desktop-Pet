namespace QibaiDesktop
{
    sealed class TapReaction
    {
        readonly Art art;
        Cel[] frames;
        long began;
        public string State { get; private set; }

        public TapReaction(Art art) { this.art = art; }

        public void Start(int zone, long now)
        {
            string name = zone == 0 ? "tap-head" : zone == 1 ? "tap-wing" : null;
            if (name == null) { Cancel(); return; }
            // A second touch of the same part lets that motion finish;
            // touching a different part changes her response immediately.
            if (State == name && now - began < frames[frames.Length - 1].Until) return;
            State = name;
            frames = art.Clips[name];
            began = now;
        }

        public string Advance(long now)
        {
            if (frames == null) return null;
            foreach (Cel frame in frames)
                if (now - began < frame.Until) return frame.File;
            Cancel();
            return null;
        }

        public void Cancel()
        {
            frames = null;
            State = null;
        }
    }
}
