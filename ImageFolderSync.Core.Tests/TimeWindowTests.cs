using System;
using ImageFolderSync.Models;
using Xunit;

namespace ImageFolderSync.Core.Tests
{
    public class TimeWindowTests
    {
        private static readonly DateTime Now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void All_IsFirst_AndShowsEverything_IncludingUnknownTimes()
        {
            var all = TimeWindow.Options[0];
            Assert.Null(all.Length);
            Assert.True(all.Contains(null, Now));
            Assert.True(all.Contains(Now.AddYears(-5), Now));
        }

        [Fact]
        public void LastHour_IncludesBoundary_ExcludesOlder()
        {
            var hour = Find(TimeSpan.FromHours(1));
            Assert.True(hour.Contains(Now.AddMinutes(-59), Now));
            Assert.True(hour.Contains(Now.AddHours(-1), Now));
            Assert.False(hour.Contains(Now.AddMinutes(-61), Now));
        }

        [Fact]
        public void Windowed_HidesUnknownTimes_ButShowsSlightlyFutureTimes()
        {
            var w = Find(TimeSpan.FromMinutes(15));
            Assert.False(w.Contains(null, Now));
            Assert.True(w.Contains(Now.AddMinutes(3), Now));   // camera clock a bit ahead
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(99)]
        public void At_OutOfRange_FallsBackToAll(int index)
        {
            Assert.Same(TimeWindow.Options[0], TimeWindow.At(index));
        }

        [Fact]
        public void Options_AreOrderedByLength()
        {
            for (int i = 2; i < TimeWindow.Options.Count; i++)
                Assert.True(TimeWindow.Options[i].Length > TimeWindow.Options[i - 1].Length);
        }

        private static TimeWindow Find(TimeSpan length)
        {
            foreach (var o in TimeWindow.Options)
                if (o.Length == length) return o;
            throw new InvalidOperationException("No option of length " + length);
        }
    }
}
