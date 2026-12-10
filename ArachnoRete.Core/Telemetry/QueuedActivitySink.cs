//-----------------------------------------------------------------------
// <copyright file="NullActivitySink.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// A sink that decouples the engine thread from the consumer. <see cref="OnActivity"/> only enqueues
    /// (never blocks and never calls consumer code); a consumer drains the queue at its own pace with
    /// <see cref="ReadAllAsync"/> or <see cref="TryRead"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The queue is limited by event count and by estimated bytes (see <see cref="QueuedActivitySinkOptions"/>).
    /// When a limit is reached, events are dropped according to <see cref="QueueOverflowPolicy"/>. Drops are
    /// reported by a counter and by coalesced <see cref="NetworkActivityKind.Dropped"/> marker events placed
    /// where the gap occurred, so a renderer knows its path data is incomplete there.
    /// </para>
    /// <para>
    /// Events keep references to live facts and tokens, so queued events keep those objects alive and a
    /// slow consumer may see their later state. Designed for one producer thread (the engine) and one consumer.
    /// </para>
    /// </remarks>
    public sealed class QueuedActivitySink : INetworkActivitySink, IDisposable
    {
        /// <summary>
        /// The queue holds either a real event or a gap marker. A gap marker is created when events are dropped 
        /// due to queue limits being reached.
        /// </summary>
        private readonly struct Entry
        {
            public Entry(NetworkActivityEvent evt, int bytes)
            {
                Event = evt;
                Bytes = bytes;
                Gap = null;
            }

            public Entry(DroppedEventsInfo gap)
            {
                Event = null;
                Bytes = 0;
                Gap = gap;
            }

            /// <summary>
            /// Returns the event, or null if this entry is a gap marker.
            /// </summary>
            public NetworkActivityEvent? Event { get; }
            /// <summary>
            /// Returns the estimated size of the event in bytes, or 0 if this entry is a gap marker.
            /// </summary>
            public int Bytes { get; }
            /// <summary>
            /// Returns the gap marker, or null if this entry is a real event.
            /// </summary>
            public DroppedEventsInfo? Gap { get; }
        }

        /// <summary>
        /// The accumulator for dropped events. It tracks the count and the first/last timestamps of a contiguous run of dropped events.
        /// </summary>
        private sealed class GapAccumulator
        {
            /// <summary>
            /// The number of dropped events in this contiguous run.
            /// </summary>
            public long Count;
            /// <summary>
            /// The timestamp of the first dropped event in this contiguous run. Initialized to <see cref="DateTimeOffset.MaxValue"/> so
            /// that the first added event will set it correctly.
            /// </summary>
            public DateTimeOffset First = DateTimeOffset.MaxValue;
            /// <summary>
            /// The timestamp of the last dropped event in this contiguous run. Initialized to <see cref="DateTimeOffset.MinValue"/> so
            /// that the first added event will set it correctly.
            /// </summary>
            public DateTimeOffset Last = DateTimeOffset.MinValue;

            /// <summary>
            /// Adds a dropped event to the accumulator, updating the count and first/last timestamps as needed.
            /// </summary>
            /// <param name="count">The number of dropped events.</param>
            /// <param name="first">The timestamp of the first dropped event.</param>
            /// <param name="last">The timestamp of the last dropped event.</param>
            public void Add(long count, DateTimeOffset first, DateTimeOffset last)
            {
                Count += count;
                if (first < First) First = first;
                if (last > Last) Last = last;
            }

            /// <summary>
            /// The <see cref="DroppedEventsInfo"/> that represents this contiguous run of dropped events, using the given overflow policy.
            /// </summary>
            /// <param name="policy">The overflow policy to use.</param>
            /// <returns>A <see cref="DroppedEventsInfo"/> representing this contiguous run of dropped events.</returns>
            public DroppedEventsInfo ToInfo(QueueOverflowPolicy policy) => new(Count, First, Last, policy);
        }

        /// <summary>
        /// The options that control the behavior of this sink, including limits and overflow policy.
        /// </summary>
        private readonly QueuedActivitySinkOptions _options;
        /// <summary>
        /// A lock that protects the queue and related state. All accesses to the queue, count, bytes, and dropped count must be done under this lock.
        /// </summary>
        private readonly object _gate = new();
        /// <summary>
        /// The queue of events and gap markers. It is protected by <see cref="_gate"/>. The queue is FIFO: events are dequeued in the order they were enqueued.
        /// </summary>
        private readonly Queue<Entry> _queue = new();
        /// <summary>
        /// A semaphore that signals when new events are available in the queue. It is used by the consumer to wait for events to arrive.
        /// </summary>
        private readonly SemaphoreSlim _signal = new(0, 1);
        /// <summary>
        /// The accumulator for dropped events at the head of the queue. It is used to coalesce multiple dropped events into a single gap marker when
        /// reading from the queue.
        /// </summary>
        private GapAccumulator? _headGap;
        /// <summary>
        /// The accumulator for dropped events at the tail of the queue. It is used to coalesce multiple dropped events into a single gap marker when 
        /// reading from the queue.
        /// </summary>
        private GapAccumulator? _tailGap;
        /// <summary>
        /// The number of events currently in the queue. It is protected by <see cref="_gate"/>. It does not include gap markers.
        /// </summary>
        private int _count;
        /// <summary>
        /// The estimated size, in bytes, of the events currently in the queue. It is protected by <see cref="_gate"/>. It does not include gap markers.
        /// </summary>
        private long _bytes;
        /// <summary>
        /// The total number of events dropped since the sink was created. It is updated atomically and can be read without locking.
        /// </summary>
        private long _dropped;
        /// <summary>
        /// A flag that indicates whether the sink has been marked complete. Once complete, no new events are accepted and the consumer can finish
        /// reading the queue. It is protected by <see cref="_gate"/>.
        /// </summary>
        private bool _completed;

        /// <summary>
        /// Creates a sink with the default limits (10,000 events, 2 MB estimated, drop-oldest).
        /// </summary>
        public QueuedActivitySink()
            : this(new QueuedActivitySinkOptions())
        {
        }

        /// <summary>
        /// Creates a sink with the given options.
        /// </summary>
        /// <param name="options">Limits and behavior.</param>
        public QueuedActivitySink(QueuedActivitySinkOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (options.MaxEventCount < 0) throw new ArgumentOutOfRangeException(nameof(options), "MaxEventCount cannot be negative.");
            if (options.MaxEstimatedBytes < 0) throw new ArgumentOutOfRangeException(nameof(options), "MaxEstimatedBytes cannot be negative.");
            if (options.EventBytes < 1) throw new ArgumentOutOfRangeException(nameof(options), "EventBytes must be at least 1.");
            _options = options;
        }

        /// <summary>
        /// Gets the fixed maximum number of queued events: the smaller of the count limit and the memory limit divided by
        /// <see cref="QueuedActivitySinkOptions.EventBytes"/>. Null when unbounded or when an <see cref="QueuedActivitySinkOptions.EstimateEventBytes"/> override is set.
        /// </summary>
        public long? EffectiveCapacity
        {
            get
            {
                if (_options.EstimateEventBytes != null) return null;
                long? cap = _options.MaxEventCount > 0 ? _options.MaxEventCount : null;
                if (_options.MaxEstimatedBytes > 0)
                {
                    long byBytes = _options.MaxEstimatedBytes / _options.EventBytes;
                    cap = cap is null ? byBytes : Math.Min(cap.Value, byBytes);
                }
                return cap;
            }
        }

        /// <summary>
        /// Gets the number of events currently queued (drop markers are not counted).
        /// </summary>
        public int QueuedCount { get { lock (_gate) { return _count; } } }

        /// <summary>
        /// Gets the estimated size, in bytes, of the queued events.
        /// </summary>
        public long EstimatedBytes { get { lock (_gate) { return _bytes; } } }

        /// <summary>
        /// Gets the total number of events dropped since the sink was created.
        /// </summary>
        public long DroppedCount => Volatile.Read(ref _dropped);

        /// <summary>
        /// Enqueues the event. Runs on the engine thread: it takes a short, almost always uncontended lock
        /// and never waits for the consumer.
        /// </summary>
        /// <param name="activity">The event.</param>
        public void OnActivity(NetworkActivityEvent activity)
        {
            int size = Math.Max(1, _options.EstimateEventBytes?.Invoke(activity) ?? _options.EventBytes);
            int maxCount = _options.MaxEventCount;            long maxBytes = _options.MaxEstimatedBytes;

            lock (_gate)
            {
                if (_completed)
                {
                    return;
                }

                // An event that can never fit is dropped regardless of policy.
                if (maxBytes > 0 && size > maxBytes)
                {
                    DropIncoming(activity);
                    return;
                }

                if (_options.OverflowPolicy == QueueOverflowPolicy.DropNewest)
                {
                    if (IsOver(maxCount, maxBytes, size))
                    {
                        DropIncoming(activity);
                        return;
                    }
                }
                else
                {
                    while (_count > 0 && IsOver(maxCount, maxBytes, size))
                    {
                        DropOldest();
                    }
                }

                if (_tailGap != null)
                {
                    _queue.Enqueue(new Entry(_tailGap.ToInfo(_options.OverflowPolicy)));
                    _tailGap = null;
                }

                _queue.Enqueue(new Entry(activity, size));
                _count++;
                _bytes += size;
            }

            Signal();
        }

        /// <summary>
        /// Tries to take the next event without waiting.
        /// </summary>
        /// <param name="activity">The next event, which may be a <see cref="NetworkActivityKind.Dropped"/> marker.</param>
        /// <returns>True if an event was available.</returns>
        public bool TryRead(out NetworkActivityEvent activity)
        {
            bool got = TryReadCore(out var evt, out _);
            activity = evt!;
            if (got)
            {
                NotifyIfDropped(activity);
            }
            return got;
        }

        /// <summary>
        /// Reads events as they arrive, in order, until <see cref="Complete"/> is called and the queue is empty.
        /// Supports a single consumer.
        /// </summary>
        /// <param name="cancellationToken">Cancels the wait.</param>
        public async IAsyncEnumerable<NetworkActivityEvent> ReadAllAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            while (true)
            {
                if (TryReadCore(out var evt, out bool finished))
                {
                    NotifyIfDropped(evt!);
                    yield return evt!;
                    continue;
                }

                if (finished)
                {
                    yield break;
                }

                await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Marks the sink complete. Events already queued can still be read; new events are ignored.
        /// </summary>
        public void Complete()
        {
            lock (_gate)
            {
                _completed = true;
            }
            Signal();
        }

        /// <summary>
        /// Disposes the sink, which is equivalent to calling <see cref="Complete"/>. After this is called, no further events will be accepted.
        /// </summary>
        public void Dispose() => Complete();

        /// <summary>
        /// Indicates whether adding the next event would exceed the configured limits. Does not modify the queue.
        /// </summary>
        /// <param name="maxCount">The maximum number of events allowed in the queue.</param>
        /// <param name="maxBytes">The maximum total size, in bytes, of events allowed in the queue.</param>
        /// <param name="incomingSize">The size, in bytes, of the incoming event.</param>
        /// <returns>True if adding the next event would exceed the limits; otherwise, false.</returns>
        private bool IsOver(int maxCount, long maxBytes, int incomingSize)
        {
            return (maxCount > 0 && _count + 1 > maxCount)
                || (maxBytes > 0 && _bytes + incomingSize > maxBytes);
        }

        /// <summary>
        /// Drop the incoming event and update the tail gap accumulator. This is called when the queue is full and the overflow policy is DropNewest.
        /// </summary>
        /// <param name="activity">The activity event being dropped.</param>
        private void DropIncoming(NetworkActivityEvent activity)
        {
            _dropped++;
            _tailGap ??= new GapAccumulator();
            _tailGap.Add(1, activity.Timestamp, activity.Timestamp);
        }

        /// <summary>
        /// Drop the oldest event in the queue and update the head gap accumulator. This is called when the queue is full and the overflow policy is DropOldest.
        /// </summary>
        private void DropOldest()
        {
            while (_queue.Count > 0)
            {
                var entry = _queue.Dequeue();
                if (entry.Gap != null)
                {
                    _headGap ??= new GapAccumulator();
                    _headGap.Add(entry.Gap.Count, entry.Gap.FirstDroppedAt, entry.Gap.LastDroppedAt);
                    continue;
                }

                _count--;
                _bytes -= entry.Bytes;
                _dropped++;
                _headGap ??= new GapAccumulator();
                _headGap.Add(1, entry.Event!.Timestamp, entry.Event.Timestamp);
                return;
            }
        }

        /// <summary>
        /// A safe core read that returns either an event or a gap marker, and indicates whether the queue is finished. It does not block.
        /// </summary>
        /// <param name="activity">The activity event or gap marker read from the queue.</param>
        /// <param name="finished">Indicates whether the queue is finished.</param>
        /// <returns>True if an activity or gap marker was read; otherwise, false.</returns>
        private bool TryReadCore(out NetworkActivityEvent? activity, out bool finished)
        {
            lock (_gate)
            {
                finished = false;

                if (_headGap != null)
                {
                    activity = MarkerFor(_headGap);
                    _headGap = null;
                    return true;
                }

                if (_queue.Count > 0)
                {
                    var entry = _queue.Dequeue();
                    if (entry.Gap != null)
                    {
                        activity = MarkerFor(entry.Gap);
                    }
                    else
                    {
                        _count--;
                        _bytes -= entry.Bytes;
                        activity = entry.Event;
                    }
                    return true;
                }

                if (_tailGap != null)
                {
                    activity = MarkerFor(_tailGap);
                    _tailGap = null;
                    return true;
                }

                activity = null;
                finished = _completed;
                return false;
            }
        }

        /// <summary>
        /// Marks the sink complete. Events already queued can still be read; new events are ignored.
        /// </summary>
        /// <param name="gap">The gap accumulator to create a marker for.</param>
        /// <returns>A network activity event representing the gap marker.</returns>
        private NetworkActivityEvent MarkerFor(GapAccumulator gap) => MarkerFor(gap.ToInfo(_options.OverflowPolicy));

        /// <summary>
        /// Marks the sink complete. Events already queued can still be read; new events are ignored.
        /// </summary>
        /// <param name="info">The dropped events information to create a marker for.</param>
        /// <returns>A network activity event representing the dropped events marker.</returns>
        private static NetworkActivityEvent MarkerFor(DroppedEventsInfo info) =>
            new(NetworkActivityKind.Dropped, null, Guid.Empty, info, info.LastDroppedAt);

        /// <summary>
        /// Notifies the consumer if the given activity is a dropped events marker. This is called after reading an event from the queue.
        /// </summary>
        /// <param name="activity">The activity event to check for a dropped events marker.</param>
        private void NotifyIfDropped(NetworkActivityEvent activity)
        {
            if (activity.Kind == NetworkActivityKind.Dropped && activity.Payload is DroppedEventsInfo info)
            {
                _options.OnDropped?.Invoke(info);
            }
        }

        /// <summary>
        /// Tells the consumer that a new event is available in the queue. This is called after enqueuing an event.
        /// </summary>
        private void Signal()
        {
            if (_signal.CurrentCount == 0)
            {
                try
                {
                    _signal.Release();
                }
                catch (SemaphoreFullException)
                {
                }
            }
        }
    }
}
