namespace HCGF.Template.LiveOps
{
    /// <summary>Timezone-aware daily boundary calculator (e.g. UTC+8 at 00:00 or 05:00 local time).</summary>
    public static class DayKeyUtility
    {
        public static long GetDayIndex(long utcNowSeconds, int utcOffsetHours = 0, int resetHourOfDay = 0)
        {
            var shifted = utcNowSeconds + (utcOffsetHours - resetHourOfDay) * 3600L;
            // Floor-divide so negative shifted timestamps (e.g. unit tests near epoch) still step cleanly per day.
            return shifted >= 0 ? shifted / 86400L : ((shifted + 1) / 86400L) - 1;
        }
    }
}
