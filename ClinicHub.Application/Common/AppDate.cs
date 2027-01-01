using ClinicHub.Domain.Common;

namespace ClinicHub.Application.Common
{
    /// <summary>
    /// Egypt wall-clock date/time helper. Always resolves the current time in
    /// Cairo / Egypt timezone regardless of the hosting server's local timezone.
    /// </summary>
    public static class AppDate
    {
        public static DateTime ToUnzonedDate(DateTime value)
            => new(value.Year, value.Month, value.Day, 0, 0, 0, DateTimeKind.Unspecified);

        public static DateTime? ToUnzonedDate(DateTime? value)
            => value.HasValue ? ToUnzonedDate(value.Value) : null;

        /// <summary>Current wall-clock time in Egypt timezone.</summary>
        public static DateTime Now => EgyptTime.Now;

        /// <summary>Current calendar date in Egypt timezone as Unspecified midnight.</summary>
        public static DateTime Today => EgyptTime.Today;
    }
}
