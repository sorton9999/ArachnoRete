// <copyright file="ReteEngineOptions.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
namespace ArachnoRete.Engine
{
    /// <summary>
    /// Configures behavior of a ReteEngine instance.
    /// </summary>
    public sealed class ReteEngineOptions
    {
        /// <summary>
        /// Gets or sets whether compatible beta nodes may be shared across rules.
        /// </summary>
        public bool EnableBetaNodeSharing { get; init; } = true;

        /// <summary>
        /// Gets or sets whether condition trace logging is enabled.
        /// </summary>
        public bool EnableConditionTraceLogging { get; set; } = false;

        /// <summary>
        /// Gets or sets whether the beta-node registry collects aggregate and per-node cache
        /// hit/miss statistics (used by <see cref="ReteEngine.GetBetaNodeRegistryStatistics"/> and the
        /// network visualizer). Disabled by default; enable it when you want cache hit/miss
        /// diagnostics, at the cost of a small amount of bookkeeping per node lookup.
        /// </summary>
        public bool EnableBetaNodeStatisticsTracking { get; init; } = false;

        /// <summary>
        /// Gets or sets whether the engine reports network activity (fact travel through nodes) to a sink.
        /// Disabled by default. The sink is process-wide, so the most recently created engine
        /// with this enabled owns it.
        /// </summary>
        public bool EnableLiveActivityTracking { get; init; } = false;

        /// <summary>
        /// Gets or sets the sink used when <see cref="EnableLiveActivityTracking"/> is true.
        /// When null, a <see cref="ArachnoRete.Core.Telemetry.QueuedActivitySink"/> with default limits is created.
        /// </summary>
        public ArachnoRete.Core.Telemetry.INetworkActivitySink? LiveActivitySink { get; init; }

        /// <summary>
        /// Gets or sets how many recent events are retained for snapshots when live activity tracking is on. Default 1,000.
        /// </summary>
        public int SnapshotHistoryCapacity { get; init; } = 1000;

        /// <summary>
        /// Gets or sets whether <c>CaptureSnapshot</c> and <c>RequestSnapshotAsync</c> are available. Disabled by default.
        /// Nothing is locked in either case; a request is served by the engine thread at its next operation.
        /// </summary>
        public bool EnableSnapshots { get; init; } = false;

        /// <summary>
        /// Gets or sets whether the engine subscribes to INotifyPropertyChanged facts
        /// and refreshes the network automatically when those facts change.
        /// When disabled, callers must explicitly call Update or Refresh after a change.
        /// This setting does not prevent the fact object itself from being mutated.
        /// </summary>
        public bool AutoRefreshOnPropertyChanged { get; init; } = true;

        /// <summary>
        /// Gets or sets the rollback boundary mode used by the engine.
        /// The current boundary limits rollback eligibility to explicitly published fact changes.
        /// </summary>
        public RollbackBoundaryMode RollbackBoundaryMode { get; init; } = RollbackBoundaryMode.PublishedFactChangesOnly;

        /// <summary>
        /// Gets or sets the conflict policy used during rollback processing.
        /// </summary>
        public RollbackConflictPolicy RollbackConflictPolicy { get; init; } = RollbackConflictPolicy.FailFast;

        /// <summary>
        /// Gets or sets the idempotency guarantee mode for rollback operations.
        /// </summary>
        public RollbackIdempotencyMode RollbackIdempotencyMode { get; init; } = RollbackIdempotencyMode.Idempotent;
    }
}
