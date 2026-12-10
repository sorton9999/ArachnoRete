//-----------------------------------------------------------------------
// <copyright file="NetworkActivity.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// Static access point (ambient context) used by nodes to report activity.
    /// It is a thin accessor in front of <see cref="INetworkActivitySink"/>; no logic lives here beyond
    /// the enabled check, so it can later be replaced by an injected sink without touching sinks or consumers.
    /// </summary>
    public static class NetworkActivity
    {
        /// <summary>
        /// The sink that receives all network activity events. Defaults to <see cref="NullActivitySink.Instance"/> (no-op).
        /// </summary>
        private static volatile INetworkActivitySink _sink = NullActivitySink.Instance;
        /// <summary>
        /// A flag indicating whether reporting is enabled. Nodes check this before building any event so the disabled
        /// cost is a single volatile read.
        /// </summary>
        private static volatile bool _enabled;
        /// <summary>
        /// A sequence number used to order events. Incremented atomically on each event published.
        /// </summary>
        private static long _sequence;
        /// <summary>
        /// A thread-static correlation id used to tag events with the fact that caused them. Nodes set this when a fact is
        /// propagated from the root, and it is inherited by all events published on the same thread until the scope is disposed.
        /// </summary>
        [ThreadStatic]
        private static Guid _cause;
        /// <summary>
        /// A thread-static engine id used to tag events with the engine instance that published them. Nodes set this when a 
        /// <c>ReteEngine</c> begins an operation, and it is inherited by all events published on the same thread until the scope is disposed.
        /// </summary>
        [ThreadStatic]
        private static Guid _engineId;

        /// <summary>
        /// Restores the previous cause when disposed.
        /// </summary>
        public readonly struct CauseScope : IDisposable
        {
            private readonly Guid _previous;
            private readonly bool _active;

            internal CauseScope(Guid previous, bool active)
            {
                _previous = previous;
                _active = active;
            }

            /// <summary>
            /// Restores the previous cause.
            /// </summary>
            public void Dispose()
            {
                if (_active) _cause = _previous;
            }
        }

        /// <summary>
        /// Restores the previous ambient engine id when disposed.
        /// </summary>
        public readonly struct EngineScope : IDisposable
        {
            /// <summary>
            /// A thread-static engine id used to tag events with the engine instance that published them.
            /// Nodes set this when a <c>ReteEngine</c> begins an operation, and it is inherited by all
            /// events published on the same thread until the scope is disposed.
            /// </summary>
            private readonly Guid _previous;
            /// <summary>
            /// A flag indicating whether the scope is active. If false, disposing the scope does nothing.
            /// </summary>
            private readonly bool _active;

            /// <summary>
            /// Constructs a new scope that restores the previous ambient engine id when disposed.
            /// </summary>
            /// <param name="previous">The previous engine id.</param>
            /// <param name="active">A flag indicating whether the scope is active.</param>
            internal EngineScope(Guid previous, bool active)
            {
                _previous = previous;
                _active = active;
            }

            /// <summary>
            /// Restores the previous ambient engine id.
            /// </summary>
            public void Dispose()
            {
                if (_active) _engineId = _previous;
            }
        }

        /// <summary>
        /// Tags every event published on this thread with <paramref name="engineId"/> until the scope is disposed.
        /// A <c>ReteEngine</c> wraps each public operation (Assert, Retract, Refresh, Update, FireAll, FireGroup) in
        /// this scope so a shared sink can tell events from multiple concurrent engine instances apart. Does nothing
        /// (and costs a single volatile read) when reporting is disabled. Scopes nest: the previous value, if any, is
        /// restored when the inner scope is disposed, so re-entrant calls on the same engine's thread behave correctly.
        /// </summary>
        /// <param name="engineId">The engine instance identifier to tag published events with.</param>
        public static EngineScope BeginEngine(Guid engineId)
        {
            if (!_enabled)
            {
                return default;
            }

            var previous = _engineId;
            _engineId = engineId;
            return new EngineScope(previous, true);
        }

        /// <summary>
        /// Marks <paramref name="fact"/> as the cause of every event published on this thread until the scope is disposed.
        /// Does nothing when reporting is disabled.
        /// </summary>
        /// <param name="fact">The fact being propagated from the root.</param>
        public static CauseScope BeginCause(object fact)
        {
            if (!_enabled || fact == null)
            {
                return default;
            }

            var previous = _cause;
            _cause = CorrelationTracker.GetOrAssign(fact);
            return new CauseScope(previous, true);
        }

        /// <summary>
        /// Gets whether a sink is installed. Nodes check this before building any event so the
        /// disabled cost is a single volatile read.
        /// </summary>
        public static bool Enabled => _enabled;

        /// <summary>
        /// Gets or sets the active sink. Setting null (or <see cref="NullActivitySink.Instance"/>) disables reporting.
        /// </summary>
        public static INetworkActivitySink Sink
        {
            get => _sink;
            set
            {
                _sink = value ?? NullActivitySink.Instance;
                _enabled = !ReferenceEquals(_sink, NullActivitySink.Instance);
            }
        }

        /// <summary>
        /// Gives <paramref name="derived"/> the correlation id of <paramref name="origin"/> without publishing an event.
        /// Used when a node creates a new token from an incoming fact or token.
        /// </summary>
        /// <param name="origin">The object the new item was derived from.</param>
        /// <param name="derived">The newly created fact or token.</param>
        public static void Link(object origin, object derived)
        {
            if (_enabled)
            {
                CorrelationTracker.Propagate(origin, derived);
            }
        }

        /// <summary>
        /// Reports an activity step. The correlation id is taken from <paramref name="payload"/>
        /// (assigned on first sight), or inherited from <paramref name="origin"/> when given.
        /// </summary>
        /// <param name="kind">What happened.</param>
        /// <param name="node">The node where it happened.</param>
        /// <param name="payload">The fact or token involved.</param>
        /// <param name="origin">Optional object the payload was derived from, whose correlation id is inherited.</param>
        public static void Publish(NetworkActivityKind kind, IReteNode node, object? payload, object? origin = null)
        {
            if (!_enabled)
            {
                return;
            }

            Guid id;
            if (payload == null)
            {
                id = Guid.Empty;
            }
            else if (origin != null)
            {
                id = CorrelationTracker.Propagate(origin, payload);
            }
            else
            {
                id = CorrelationTracker.GetOrAssign(payload);
            }

            var causedBy = _cause == id ? Guid.Empty : _cause;
            _sink.OnActivity(new NetworkActivityEvent(kind, node, id, payload, DateTimeOffset.UtcNow, Interlocked.Increment(ref _sequence), causedBy, _engineId));
        }
    }
}
