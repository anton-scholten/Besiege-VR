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
        // Each section's garbage too (`BESIEGEVR_PROFILE=alloc`): the heap is read at every mark,
        // and with those reads on the game crashed about one level load in five (a SIGSEGV in
        // Unity's own loop, again on loading the level editor), so plain profiling leaves them out.
        public static readonly bool Heap = On && System.Environment.GetEnvironmentVariable("BESIEGEVR_PROFILE") == "alloc";
        static readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        static readonly System.Collections.Generic.List<string> names = new System.Collections.Generic.List<string>();
        static readonly System.Collections.Generic.List<double> totals = new System.Collections.Generic.List<double>();
        static readonly System.Collections.Generic.List<double> frame = new System.Collections.Generic.List<double>();
        static readonly System.Collections.Generic.List<long> allocs = new System.Collections.Generic.List<long>();
        static double last;
        static long lastHeap;
        static int gcSeen = -1;
        static int spikesLogged;

        /// <summary>Starts timing from now (the start of a run of sections).</summary>
        public static void Start()
        {
            if (!On) return;
            last = watch.Elapsed.TotalMilliseconds;
            if (Heap) lastHeap = System.GC.GetTotalMemory(false);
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
                allocs.Add(0);
                i = names.Count - 1;
            }
            totals[i] += now - last;
            // Bytes allocated in the section: the heap's growth, unless a collection shrank it.
            if (Heap)
            {
                long heap = System.GC.GetTotalMemory(false);
                if (heap > lastHeap) allocs[i] += heap - lastHeap;
                lastHeap = heap;
            }
            while (frame.Count < names.Count) frame.Add(0);
            frame[i] += now - last;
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
            long keepHeap = lastHeap;
            last = since;
            Mark(name);
            last = keep;
            lastHeap = keepHeap;
        }

        /// <summary>
        /// Once a frame, at the start of the mod's update: `seconds` is how long the frame before
        /// took. One over `longer` seconds is logged with its sections over 1 ms and whether a
        /// garbage collection ran in it (the stutter: docs/STUTTER.md). At most 200 a run.
        /// </summary>
        public static void EndFrame(float seconds, float longer)
        {
            if (!On) return;
            int gc = System.GC.CollectionCount(0);
            if (longer > 0f && seconds > longer && gcSeen >= 0 && spikesLogged < 200)
            {
                spikesLogged++;
                string s = "";
                double sum = 0;
                for (int i = 0; i < frame.Count; i++)
                {
                    if (!names[i].StartsWith("fa.")) sum += frame[i];  // fa.* are inside fan.apply
                    if (frame[i] >= 1.0) s += " " + names[i] + "=" + frame[i].ToString("F1");
                }
                VrLog.Info("spike: frame " + (seconds * 1000f).ToString("F1") + " ms, mod " + sum.ToString("F1") + " ms"
                           + (gc != gcSeen ? ", garbage collected" : "") + ":" + s);
            }
            gcSeen = gc;
            for (int i = 0; i < frame.Count; i++) frame[i] = 0;
        }

        /// <summary>Each section's ms a frame over `frames`, then cleared.</summary>
        public static string Take(int frames)
        {
            if (!On || names.Count == 0) return "";
            string s = "";
            for (int i = 0; i < names.Count; i++)
            {
                s += " " + names[i] + "=" + (totals[i] / System.Math.Max(frames, 1)).ToString("F2");
                long kb = allocs[i] / 1024 / System.Math.Max(frames, 1);
                if (kb > 0) s += "/" + kb + "k";
                totals[i] = 0;
                allocs[i] = 0;
            }
            return s;
        }
    }
}
