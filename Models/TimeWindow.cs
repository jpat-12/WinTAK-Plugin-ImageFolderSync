using System;
using System.Collections.Generic;

namespace ImageFolderSync.Models
{
    /// <summary>
    /// A "show photos taken in the last N" filter for the dock pane's list and thumbnail strip.
    /// Pure logic (no WPF) so it can be unit-tested on any OS.
    /// </summary>
    public sealed class TimeWindow
    {
        public string    Label  { get; }

        /// <summary>Length of the window, or null for "All".</summary>
        public TimeSpan? Length { get; }

        private TimeWindow(string label, TimeSpan? length)
        {
            Label = label;
            Length = length;
        }

        /// <summary>Options shown in the dock pane, in display order. Index 0 is "All".</summary>
        public static IReadOnlyList<TimeWindow> Options { get; } = new[]
        {
            new TimeWindow("All photos",     null),
            new TimeWindow("Last 15 min",    TimeSpan.FromMinutes(15)),
            new TimeWindow("Last hour",      TimeSpan.FromHours(1)),
            new TimeWindow("Last 6 hours",   TimeSpan.FromHours(6)),
            new TimeWindow("Last 24 hours",  TimeSpan.FromHours(24)),
            new TimeWindow("Last 7 days",    TimeSpan.FromDays(7)),
        };

        /// <summary>Returns the option at <paramref name="index"/>, or "All" when out of range.</summary>
        public static TimeWindow At(int index) =>
            index >= 0 && index < Options.Count ? Options[index] : Options[0];

        /// <summary>
        /// True when a photo taken at <paramref name="photoTimeUtc"/> falls inside the window
        /// ending at <paramref name="nowUtc"/>. A photo with no known time is shown only under "All".
        /// Times slightly in the future (camera clock ahead) count as inside the window.
        /// </summary>
        public bool Contains(DateTime? photoTimeUtc, DateTime nowUtc)
        {
            if (Length == null) return true;
            if (photoTimeUtc == null) return false;
            return photoTimeUtc.Value >= nowUtc - Length.Value;
        }

        public override string ToString() => Label;
    }
}
