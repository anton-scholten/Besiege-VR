namespace BesiegeVR
{
    /// <summary>
    /// Where the mod's frame time goes, by section, for `BESIEGEVR_PROFILE=1`: each section's
    /// milliseconds a frame, logged with the stats (`BESIEGEVR_STATS_EVERY`). Off, it costs a
    /// static bool test per mark.
    /// </summary>
    public static class VrProf
    {
        public static readonly bool On = (System.Environment.GetEnvironmentVariable("BESIEGEVR_PROFILE") ?? "").Length > 0;
        static readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        static readonly System.Collections.Generic.List<string> names = new System.Collections.Generic.List<string>();
        static readonly System.Collections.Generic.List<double> totals = new System.Collections.Generic.List<double>();
        static double last;

        /// <summary>Starts timing from now (the start of a run of sections).</summary>
        public static void Start()
        {
            if (On) last = watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>The time since the last mark goes to `name`.</summary>
        public static void Mark(string name)
        {
            if (!On) return;
            double now = watch.Elapsed.TotalMilliseconds;
            int i = names.IndexOf(name);
            if (i < 0)
            {
                names.Add(name);
                totals.Add(0);
                i = names.Count - 1;
            }
            totals[i] += now - last;
            last = now;
        }

        /// <summary>For sections timed on their own (camera callbacks): now, in ms.</summary>
        public static double Now()
        {
            return On ? watch.Elapsed.TotalMilliseconds : 0;
        }

        /// <summary>The time since `since` (from Now) goes to `name`; the run of marks is untouched.</summary>
        public static void Add(string name, double since)
        {
            if (!On) return;
            double keep = last;
            last = since;
            Mark(name);
            last = keep;
        }

        /// <summary>Each section's ms a frame over `frames`, then cleared.</summary>
        public static string Take(int frames)
        {
            if (!On || names.Count == 0) return "";
            string s = "";
            for (int i = 0; i < names.Count; i++)
            {
                s += " " + names[i] + "=" + (totals[i] / System.Math.Max(frames, 1)).ToString("F2");
                totals[i] = 0;
            }
            return s;
        }
    }
}
