using System;

namespace QibaiDesktop
{
    sealed class HeldMotion
    {
        enum Mode { Rest, Held, Releasing }

        const int BlendMs = 200;
        const int SwayMs = 1260;
        readonly Random random;
        Mode mode;
        long began, changedAt, nextSway;
        int breathPeriod;
        double weightAtChange, rawBreath, rawTail;

        public double Breath { get; private set; }
        public double Tail { get; private set; }
        public bool Settled { get { return mode == Mode.Rest; } }

        public HeldMotion(Random random) { this.random = random; }

        public void Reset()
        {
            mode = Mode.Rest;
            Breath = Tail = rawBreath = rawTail = 0;
        }

        public void Advance(long now, bool active)
        {
            if (mode == Mode.Releasing && now - changedAt >= BlendMs) Reset();
            if (mode == Mode.Rest)
            {
                if (!active) return;
                mode = Mode.Held;
                changedAt = began = now;
                weightAtChange = 1;
                breathPeriod = random.Next(3400, 3951);
                nextSway = random.Next(2500, 6001);
            }

            bool wasHeld = mode == Mode.Held;
            double amount = Math.Min(1.0, (double)(now - changedAt) / BlendMs);
            double weight = Mix(weightAtChange, wasHeld ? 1 : 0, amount);
            if (wasHeld) Sample(now - began);
            if (active != wasHeld)
            {
                // Freeze the actual body and tail phases while returning to the
                // original artwork. On reversal resume exactly those two phases.
                if (active) began += now - changedAt;
                mode = active ? Mode.Held : Mode.Releasing;
                changedAt = now;
                weightAtChange = weight;
                if (!active && rawBreath == 0 && rawTail == 0) { Reset(); return; }
            }
            Breath = rawBreath * weight;
            Tail = rawTail * weight;
        }

        static double Mix(double a, double b, double t)
        {
            double s = t * t * (3 - 2 * t);
            return a + (b - a) * s;
        }

        void Sample(long elapsed)
        {
            double cycle = (double)(elapsed % breathPeriod) / breathPeriod;
            const double inhale = .42;
            rawBreath = cycle < inhale ? Mix(0, 1, cycle / inhale)
                                       : Mix(1, 0, (cycle - inhale) / (1 - inhale));

            // Do not replay a backlog of sways after sleep or a suspended UI.
            if (elapsed - nextSway > 60000)
                nextSway = elapsed + random.Next(5000, 10001);
            while (elapsed - nextSway >= SwayMs)
                nextSway += SwayMs + random.Next(5000, 10001);

            long age = elapsed - nextSway;
            if (age <= 0) rawTail = 0;
            else if (age < 490) rawTail = Mix(0, 1, age / 490.0);
            else if (age < 930) rawTail = Mix(1, -.35, (age - 490) / 440.0);
            else rawTail = Mix(-.35, 0, (age - 930) / (double)(SwayMs - 930));
        }
    }
}
