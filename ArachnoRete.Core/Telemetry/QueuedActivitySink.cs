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

            public NetworkActivityEvent? Event { get; }
            public int Bytes { get; }
            public DroppedEventsInfo? Gap { get; }
        }

        private sealed class GapAccumulator
        {
            public long Count;
            public DateTimeOffset First = DateTimeOffset.MaxValue;
            public DateTimeOffset Last = DateTimeOffset.MinValue;

            public void Add(long count, DateTimeOffset first, DateTimeOffset last)
            {
                Count += count;
                if (first < First) First = first;
                if (last > Last) Last = last;
            }

            public DroppedEventsInfo ToInfo(QueueOverflowPolicy policy) => new(Count, First, Last, policy);
        }

        private readonly QueuedActivitySinkOptions _options;
        private readonly object _gate = new();
        private readonly Queue<Entry> _queue = new();
        private readonly SemaphoreSlim _signal = new(0, 1);

        private GapAccumulator? _headGap;
        private GapAccumulator? _tailGap;
        private int _count;
        private long _bytes;
        private long _dropped;
        private bool _completed;

        /// <summary>Creates a sink with the default limits (10,000 events, 2 MB estimated, drop-oldest).</summary>
        public QueuedActivitySink()
            : this(new QueuedActivitySinkOptions())
        {
        }

        /// <summary>Creates a sink with the given options.</summary>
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

        /// <summary>Gets the number of events currently queued (drop markers are not counted).</summary>
        public int QueuedCount { get { lock (_gate) { return _count; } } }

        /// <summary>Gets the estimated size, in bytes, of the queued events.</summary>
        public long EstimatedBytes { get { lock (_gate) { return _bytes; } } }

        /// <summary>Gets the total number of events dropped since the sink was created.</summary>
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

        /// <inheritdoc />
        public void Dispose() => Complete();

        private bool IsOver(int maxCount, long maxBytes, int incomingSize)
        {
            return (maxCount > 0 && _count + 1 > maxCount)
                || (maxBytes > 0 && _bytes + incomingSize > maxBytes);
        }

        private void DropIncoming(NetworkActivityEvent activity)
        {
            _dropped++;
            _tailGap ??= new GapAccumulator();
            _tailGap.Add(1, activity.Timestamp, activity.Timestamp);
        }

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

        private NetworkActivityEvent MarkerFor(GapAccumulator gap) => MarkerFor(gap.ToInfo(_options.OverflowPolicy));

        private static NetworkActivityEvent MarkerFor(DroppedEventsInfo info) =>
            new(NetworkActivityKind.Dropped, null, Guid.Empty, info, info.LastDroppedAt);

        private void NotifyIfDropped(NetworkActivityEvent activity)
        {
            if (activity.Kind == NetworkActivityKind.Dropped && activity.Payload is DroppedEventsInfo info)
            {
                _options.OnDropped?.Invoke(info);
            }
        }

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
