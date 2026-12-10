//-----------------------------------------------------------------------
// <copyright file="NetworkSnapshot.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using ArachnoRete.Core.Telemetry;

namespace ArachnoRete.Core.Visualization
{
    /// <summary>Controls what a snapshot captures and how much memory it may use.</summary>
    public sealed class NetworkSnapshotOptions
    {
        /// <summary>Gets whether the facts and tokens held in each memory node are copied. Default true.</summary>
        public bool IncludeItems { get; init; } = true;

        /// <summary>Gets the maximum number of items copied per node (0 = none). Default 100.</summary>
        public int MaxItemsPerNode { get; init; } = 100;

        /// <summary>Gets the maximum number of recent events copied (0 = none). Default 1,000.</summary>
        public int MaxEvents { get; init; } = 1000;

        /// <summary>Gets the nesting depth used when copying an item's contents. Default 3.</summary>
        public int DescribeDepth { get; init; } = 3;

        /// <summary>Gets the describer used to copy payloads into plain data. Null uses <see cref="DefaultPayloadDescriber"/>.</summary>
        public IActivityPayloadDescriber? Describer { get; init; }
    }

    /// <summary>A copied item (fact or token) held by a node at capture time.</summary>
    /// <param name="Summary">One-line description.</param>
    /// <param name="Detail">Detail tree copied at capture time.</param>
    public sealed record SnapshotItem(string Summary, PayloadDetail Detail);

    /// <summary>The copied contents of one memory node.</summary>
    /// <param name="NodeId">The graph node id.</param>
    /// <param name="TotalCount">Number of items actually held by the node.</param>
    /// <param name="Items">Copied items, at most <see cref="NetworkSnapshotOptions.MaxItemsPerNode"/>.</param>
    public sealed record SnapshotNodeItems(string NodeId, int TotalCount, IReadOnlyList<SnapshotItem> Items)
    {
        /// <summary>Gets whether some items were not copied because of the per-node limit.</summary>
        public bool IsTruncated => Items.Count < TotalCount;
    }

    /// <summary>
    /// A copied activity event with plain-data fields only. The <see cref="Summary"/> is a one-line description of the event,
    /// and the <see cref="Kind"/> is the type of activity (e.g. <see cref="NetworkActivityKind.FactAdded"/>). The <see cref="NodeId"/>
    /// is the graph node id where the event occurred, or null for events that are not node-specific. The <see cref="CorrelationId"/>
    /// is a unique identifier for the event, and <see cref="CausedBy"/> is the correlation id of the event that caused this event
    /// (or Guid.Empty if none). The <see cref="Timestamp"/> is when the event occurred. The <see cref="IsEntry"/> and <see cref="IsExit"/>
    /// flags indicate whether the event is an entry or exit point in the network, and <see cref="IsMatchWithdrawn"/> indicates whether the
    /// event represents a match being withdrawn.
    /// </summary>
    /// <param name="Sequence">The sequence number of the event.</param>
    /// <param name="Kind">The type of activity.</param>
    /// <param name="NodeId">The graph node id where the event occurred, or null for events that are not node-specific.</param>
    /// <param name="CorrelationId">A unique identifier for the event.</param>
    /// <param name="CausedBy">The correlation id of the event that caused this event (or Guid.Empty if none).</param>
    /// <param name="Timestamp">When the event occurred.</param>
    /// <param name="IsEntry">Indicates whether the event is an entry point in the network.</param>
    /// <param name="IsExit">Indicates whether the event is an exit point in the network.</param>
    /// <param name="IsMatchWithdrawn">Indicates whether the event represents a match being withdrawn.</param>
    /// <param name="Summary">A one-line description of the event.</param>
    public sealed record SnapshotEvent(
        long Sequence,
        NetworkActivityKind Kind,
        string? NodeId,
        Guid CorrelationId,
        Guid CausedBy,
        DateTimeOffset Timestamp,
        bool IsEntry,
        bool IsExit,
        bool IsMatchWithdrawn,
        string Summary);

    /// <summary>
    /// A frozen, self-contained capture of the network at one moment (a Memento). It holds copies of the data
    /// only, so it can be explored at leisure without the live engine.
    /// </summary>
    /// <param name="CapturedAt">When the capture was taken (UTC).</param>
    /// <param name="Graph">Structure and statistics at capture time.</param>
    /// <param name="NodeItems">Copied memory contents keyed by node id.</param>
    /// <param name="Events">Recent activity, oldest first (empty if activity tracking is off).</param>
    public sealed record NetworkSnapshot(
        DateTimeOffset CapturedAt,
        ReteGraphModel Graph,
        IReadOnlyDictionary<string, SnapshotNodeItems> NodeItems,
        IReadOnlyList<SnapshotEvent> Events)
    {
        /// <summary>Gets the first event sequence number included, or 0 when there are no events.</summary>
        public long FirstSequence => Events.Count == 0 ? 0 : Events[0].Sequence;

        /// <summary>Gets the last event sequence number included, or 0 when there are no events.</summary>
        public long LastSequence => Events.Count == 0 ? 0 : Events[^1].Sequence;
    }
}
