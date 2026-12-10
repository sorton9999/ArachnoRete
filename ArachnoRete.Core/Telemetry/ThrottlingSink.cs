//-----------------------------------------------------------------------
// <copyright file="ThrottlingSinkOptions.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// Configuration for <see cref="ThrottlingSink"/>.
    /// </summary>
    public sealed class ThrottlingSinkOptions
    {
        /// <summary>
        /// Maximum number of non-<see cref="NetworkActivityKind.Dropped"/> events forwarded per one-second
        /// window. Must be at least 1. Default 200.
        /// </summary>
        public int MaxEventsPerSecond { get; init; } = 200;

        /// <summary>
        /// Optional callback invoked when a coalesced drop marker is forwarded downstream.
        /// </summary>
        public Action<DroppedEventsInfo>? OnDropped { get; init; }
    }

    /// <summary>
    /// A decorator sink that forwards at most <see cref="ThrottlingSinkOptions.MaxEventsPerSecond"/> events per
    /// second to an inner sink, smoothing a burst instead of letting every event through.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Unlike <see cref="QueuedActivitySink"/>, which buffers up to a hard count/byte limit and lets a consumer
    /// drain it at its own pace, this sink never buffers: once the per-second allowance is used, excess events
    /// are dropped immediately and reported, the same as a queue's overflow policy. The two can be combined by
    /// wrapping a <see cref="QueuedActivitySink"/> in a <see cref="ThrottlingSink"/>, or the reverse, depending on
    /// whether the rate cap or the buffer should apply first.
    /// </para>
    /// <para>
    /// <see cref="NetworkActivityKind.Dropped"/> markers from an upstream sink are always forwarded unthrottled,
    /// so gap information is never itself dropped.
    /// </para>
    /// </remarks>
    public sealed class ThrottlingSink : INetworkActivitySink
    {
        private readonly INetworkActivitySink _next;
        private readonly ThrottlingSinkOptions _options;
        private readonly object _gate = new();

        private long _windowSecond = long.MinValue;
        private int _windowCount;
        private long _dropped;

        private bool _hasGap;
        private long _gapCount;
        private DateTimeOffset _gapFirst;
        private DateTimeOffset _gapLast;

        /// <summary>Creates a throttling decorator over <paramref name="next"/>.</summary>
        /// <param name="next">The sink events are forwarded to once allowed.</param>
        /// <param name="options">Rate limit and drop reporting; null uses the defaults.</param>
        public ThrottlingSink(INetworkActivitySink next, ThrottlingSinkOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(next);
            _next = next;
            _options = options ?? new ThrottlingSinkOptions();
            if (_options.MaxEventsPerSecond < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxEventsPerSecond must be at least 1.");
            }
        }

        /// <summary>
        /// Gets the total number of events dropped by the rate limit since this sink was created.
        /// </summary>
        public long DroppedCount => Volatile.Read(ref _dropped);

        /// <summary>
        /// The number of events forwarded to the inner sink in the current one-second window. This is thread-safe and can be called from any thread.
        /// </summary>
        /// <param name="activity">The activity event to process.</param>
        public void OnActivity(NetworkActivityEvent activity)
        {
            if (activity.Kind == NetworkActivityKind.Dropped)
            {
                FlushGapIfAny();
                _next.OnActivity(activity);
                return;
            }

            bool allow;
            lock (_gate)
            {
                long second = activity.Timestamp.ToUnixTimeSeconds();
                if (second != _windowSecond)
                {
                    _windowSecond = second;
                    _windowCount = 0;
                }

                if (_windowCount < _options.MaxEventsPerSecond)
                {
                    _windowCount++;
                    allow = true;
                }
                else
                {
                    allow = false;
                    _dropped++;
                    if (!_hasGap)
                    {
                        _hasGap = true;
                        _gapCount = 0;
                        _gapFirst = activity.Timestamp;
                    }
                    _gapCount++;
                    _gapLast = activity.Timestamp;
                }
            }

            if (allow)
            {
                FlushGapIfAny();
                _next.OnActivity(activity);
            }
        }

        /// <summary>
        /// Flushes any accumulated gap information to the inner sink as a <see cref="NetworkActivityKind.Dropped"/> marker. This is called when a new
        /// event is allowed through, or when a dropped marker is received from upstream.
        /// </summary>
        private void FlushGapIfAny()
        {
            DroppedEventsInfo? info = null;
            lock (_gate)
            {
                if (_hasGap)
                {
                    info = new DroppedEventsInfo(_gapCount, _gapFirst, _gapLast, QueueOverflowPolicy.DropNewest);
                    _hasGap = false;
                }
            }

            if (info != null)
            {
                _options.OnDropped?.Invoke(info);
                _next.OnActivity(new NetworkActivityEvent(NetworkActivityKind.Dropped, null, Guid.Empty, info, info.LastDroppedAt));
            }
        }
    }
}
