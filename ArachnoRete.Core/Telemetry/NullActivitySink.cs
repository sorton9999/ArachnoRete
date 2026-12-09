namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// A sink that ignores every event (Null Object). It is the default so callers never null-check.
    /// </summary>
    public sealed class NullActivitySink : INetworkActivitySink
    {
        /// <summary>The shared instance.</summary>
        public static readonly NullActivitySink Instance = new();

        private NullActivitySink()
        {
        }

        /// <inheritdoc />
        public void OnActivity(NetworkActivityEvent activity)
        {
        }
    }
}
