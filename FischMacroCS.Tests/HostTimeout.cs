using System.Globalization;

namespace FischMacroCS.Tests;

/// <summary>
/// Wall-clock hang guards for worker replays. The replays run on a virtual clock, so these limits
/// never change what a test asserts; they only bound a hung host. Coverage instrumentation makes
/// the worker several times slower, so Test-WithCoverage.ps1 widens them with
/// FISCH_TEST_HOST_TIMEOUT_SCALE. Real-time latency gates are tagged Category=Latency and run
/// in a separate pass without instrumentation.
/// </summary>
internal static class HostTimeout
{
    private static readonly double Scale =
        double.TryParse(Environment.GetEnvironmentVariable("FISCH_TEST_HOST_TIMEOUT_SCALE"),
            NumberStyles.Float, CultureInfo.InvariantCulture, out double scale) && scale >= 1 ? scale : 1;

    public static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds * Scale);
}
