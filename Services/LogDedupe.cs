/*
 * CrimsonX - source available software.
 * Copyright (C) 2026 RichTiTAN. All rights reserved.
 * Licensed under the PolyForm Strict License 1.0.0.
 * https://polyformproject.org/licenses/strict/1.0.0
 * Licensing: CrimsonVPN.Support@proton.me
 */

using System;

namespace CrimsonX.Services
{
    public static class LogDedupe
    {
        public const int SummaryEvery = 25;

        public const int MaxKeys = 256;

        public sealed class WindowCounter
        {
            public int Count;
            public DateTime First;
            public DateTime Last;
        }

        public static bool ShouldLog(string key, IDictionary<string, int> counters, out bool summary, out int repeats)
        {
            summary = false;
            repeats = 0;
            if (counters == null) return true;
            key = key ?? "";
            if (counters.Count >= MaxKeys && !counters.ContainsKey(key)) counters.Clear();
            if (!counters.TryGetValue(key, out int seen))
            {
                counters[key] = 1;
                return true;
            }
            seen++;
            counters[key] = seen;
            repeats = seen;
            if (seen % SummaryEvery != 0) return false;
            summary = true;
            return true;
        }

        public static bool ShouldLogWindowed(
            string key, IDictionary<string, WindowCounter> counters, DateTime now,
            TimeSpan window, int summaryEvery, out bool summary, out int repeats, out int windowSeconds)
        {
            summary = false;
            repeats = 0;
            windowSeconds = 0;
            if (counters == null) return true;
            key = key ?? "";
            if (!counters.TryGetValue(key, out var counter) || now < counter.Last || now - counter.Last > window)
            {
                if (counters.Count >= MaxKeys && !counters.ContainsKey(key)) counters.Clear();
                counters[key] = new WindowCounter { Count = 1, First = now, Last = now };
                return true;
            }
            counter.Count++;
            counter.Last = now;
            repeats = counter.Count;
            if (summaryEvery <= 0 || counter.Count % summaryEvery != 0) return false;
            summary = true;
            windowSeconds = Math.Max(1, (int)Math.Round((now - counter.First).TotalSeconds));
            return true;
        }
    }
}
