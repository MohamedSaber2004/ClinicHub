namespace ClinicHub.Domain.Common
{
    /// <summary>
    /// Egypt wall-clock date/time helper. Always resolves the current time in
    /// Cairo / Egypt timezone regardless of the hosting server's local timezone.
    /// </summary>
    public static class EgyptTime
    {
        private static readonly TimeZoneInfo EgyptTimeZone = ResolveEgyptTimeZone();

        private static TimeZoneInfo ResolveEgyptTimeZone()
        {
            foreach (var id in new[] { "Africa/Cairo", "Egypt Standard Time" })
            {
                if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz))
                    return tz;
            }

            return TimeZoneInfo.Local;
        }

        /// <summary>Current wall-clock time in Egypt timezone.</summary>
        public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, EgyptTimeZone);

        /// <summary>Current calendar date in Egypt timezone as Unspecified midnight.</summary>
        public static DateTime Today
        {
            get
            {
                var now = Now;
                return new DateTime(now.Year, now.Month, now.Day, 0, 0, 0, DateTimeKind.Unspecified);
            }
        }
    }
}
