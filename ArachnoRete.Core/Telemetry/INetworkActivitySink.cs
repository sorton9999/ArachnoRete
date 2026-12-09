namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// Receives network activity events. Implementations are the pluggable behavior (Strategy):
    /// logging, recording, transport to a UI, test spies, etc.
    /// </summary>
    /// <remarks>
    /// Sinks are invoked synchronously on the thread running the engine, so they should return quickly
    /// (queue or batch rather than doing slow work) and should not throw.
    /// </remarks>
    public interface INetworkActivitySink
    {
        /// <summary>
        /// Called for every observed network activity event.
        /// </summary>
        /// <param name="activity">The event.</param>
        void OnActivity(NetworkActivityEvent activity);
    }
}
