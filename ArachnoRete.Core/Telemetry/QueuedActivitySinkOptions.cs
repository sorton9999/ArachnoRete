//-----------------------------------------------------------------------
// <copyright file="QueuedActivitySinkOptions.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// What a queueing sink does when a limit is reached. Blocking is deliberately not offered,
    /// because it would couple the engine thread to the consumer.
    /// </summary>
    public enum QueueOverflowPolicy
    {
        /// <summary>Discard the oldest queued events to make room for the new one.</summary>
        DropOldest,
        /// <summary>Discard the incoming event and keep what is already queued.</summary>
        DropNewest
    }

    /// <summary>
    /// Limits and behavior for <see cref="QueuedActivitySink"/>.
    /// </summary>
    public sealed class QueuedActivitySinkOptions
    {
        /// <summary>
        /// The default size, in bytes, charged for each queued event. It covers the event record
        /// (about 72 bytes on 64-bit: object header, kind, node reference, Guid, payload reference, timestamp)
        /// plus its queue slot (about 24 bytes).
        /// </summary>
        public const int DefaultEventBytes = 96;

        /// <summary>
        /// Maximum number of queued events. Zero disables the count limit. Default 10,000.
        /// </summary>
        public int MaxEventCount { get; init; } = 10_000;

        /// <summary>
        /// Maximum size of the queued events, in bytes. Zero disables the memory limit. Default 2 MB.
        /// This bounds event overhead only; the facts and tokens the events reference are not counted.
        /// </summary>
        public long MaxEstimatedBytes { get; init; } = 2 * 1024 * 1024;

        /// <summary>
        /// The fixed size, in bytes, charged for every queued event. Must be at least 1. Default
        /// <see cref="DefaultEventBytes"/>. With this fixed size and no <see cref="EstimateEventBytes"/> override,
        /// queue memory never exceeds capacity times this value, where capacity is the smaller of
        /// <see cref="MaxEventCount"/> and <see cref="MaxEstimatedBytes"/> divided by this value.
        /// </summary>
        public int EventBytes { get; init; } = DefaultEventBytes;

        /// <summary>
        /// Optional override that returns the size of each event instead of using <see cref="EventBytes"/>,
        /// for callers who want to charge more for events they know are expensive. Null (the default) uses the fixed size.
        /// Runs on the engine thread for every event, so it must be fast. When set, the capacity is no longer fixed.
        /// </summary>
        public Func<NetworkActivityEvent, int>? EstimateEventBytes { get; init; }

        /// <summary>What to discard when a limit is reached. Default drop-oldest.</summary>
        public QueueOverflowPolicy OverflowPolicy { get; init; } = QueueOverflowPolicy.DropOldest;

        /// <summary>
        /// Optional callback invoked on the consumer side (never on the engine thread) when a drop marker is delivered.
        /// </summary>
        public Action<DroppedEventsInfo>? OnDropped { get; init; }
    }

    /// <summary>
    /// Describes a gap in the event stream caused by a queue limit. Delivered as the payload of a
    /// <see cref="NetworkActivityKind.Dropped"/> event.
    /// </summary>
    /// <param name="Count">How many events were discarded in this gap.</param>
    /// <param name="FirstDroppedAt">Timestamp of the first discarded event.</param>
    /// <param name="LastDroppedAt">Timestamp of the last discarded event.</param>
    /// <param name="Policy">The policy that discarded them.</param>
    public sealed record DroppedEventsInfo(
        long Count,
        DateTimeOffset FirstDroppedAt,
        DateTimeOffset LastDroppedAt,
        QueueOverflowPolicy Policy);
}
