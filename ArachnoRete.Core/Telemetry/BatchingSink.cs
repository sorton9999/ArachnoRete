//-----------------------------------------------------------------------
// <copyright file="BatchingSink.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// Configuration for <see cref="BatchingSink"/>.
    /// </summary>
    public sealed class BatchingSinkOptions
    {
        /// <summary>
        /// Maximum number of events to accumulate before an immediate flush, regardless of
        /// <see cref="FlushInterval"/>. Must be at least 1. Default 50.
        /// </summary>
        public int MaxBatchSize { get; init; } = 50;

        /// <summary>
        /// Maximum time to wait before flushing a non-empty, under-sized batch. Must be positive.
        /// Default 250ms.
        /// </summary>
        public TimeSpan FlushInterval { get; init; } = TimeSpan.FromMilliseconds(250);
    }

    /// <summary>
    /// A decorator sink that accumulates events and delivers them in batches, either when
    /// <see cref="BatchingSinkOptions.MaxBatchSize"/> is reached or on a <see cref="BatchingSinkOptions.FlushInterval"/>
    /// timer, whichever comes first. Intended for consumers (such as a SignalR hub) where one call per batch is
    /// far cheaper than one call per event.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="ThrottlingSink"/>, which caps and drops events to limit the rate, this sink never drops
    /// anything: every event is eventually delivered, just grouped. The two can be combined, typically with
    /// <see cref="ThrottlingSink"/> closer to the producer and <see cref="BatchingSink"/> closer to the consumer.
    /// This sink does not implement <see cref="INetworkActivitySink"/> downstream chaining like the other
    /// decorators because its natural output is a batch, not a single event; instead it delivers batches to an
    /// <see cref="BatchingSinkOptions"/>-supplied callback. Dispose flushes any remaining events and stops the timer.
    /// </remarks>
    public sealed class BatchingSink : INetworkActivitySink, IDisposable
    {
        private readonly Action<IReadOnlyList<NetworkActivityEvent>> _onBatch;
        private readonly BatchingSinkOptions _options;
        private readonly object _gate = new();
        private readonly Timer _timer;

        private List<NetworkActivityEvent> _pending;
        private bool _disposed;

        /// <summary>Creates a batching decorator that delivers batches to <paramref name="onBatch"/>.</summary>
        /// <param name="onBatch">Callback invoked with each non-empty batch. Must not be null.</param>
        /// <param name="options">Batch size and flush interval; null uses the defaults.</param>
        public BatchingSink(Action<IReadOnlyList<NetworkActivityEvent>> onBatch, BatchingSinkOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(onBatch);
            _onBatch = onBatch;
            _options = options ?? new BatchingSinkOptions();
            if (_options.MaxBatchSize < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxBatchSize must be at least 1.");
            }
            if (_options.FlushInterval <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "FlushInterval must be positive.");
            }

            _pending = new List<NetworkActivityEvent>(_options.MaxBatchSize);
            _timer = new Timer(_ => Flush(), null, _options.FlushInterval, _options.FlushInterval);
        }

        /// <summary>
        /// Gets the number of events currently buffered and waiting to be flushed. This is thread-safe and can be called from any thread.
        /// </summary>
        public int PendingCount
        {
            get
            {
                lock (_gate)
                {
                    return _pending.Count;
                }
            }
        }

        /// <summary>
        /// The activity handler that receives events from the network. This implementation accumulates them in a buffer and 
        /// delivers batches to the callback when the batch size or flush interval is reached.
        /// </summary>
        /// <param name="activity">The network activity event to handle.</param>
        public void OnActivity(NetworkActivityEvent activity)
        {
            List<NetworkActivityEvent>? toFlush = null;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                _pending.Add(activity);
                if (_pending.Count >= _options.MaxBatchSize)
                {
                    toFlush = _pending;
                    _pending = new List<NetworkActivityEvent>(_options.MaxBatchSize);
                }
            }

            if (toFlush != null)
            {
                _onBatch(toFlush);
            }
        }

        /// <summary>
        /// Flushes any buffered events to the callback immediately, even if the batch is under-sized. This is called automatically
        /// by the flush timer, but can also be called manually if desired.
        /// </summary>
        public void Flush()
        {
            List<NetworkActivityEvent>? toFlush = null;
            lock (_gate)
            {
                if (_pending.Count > 0)
                {
                    toFlush = _pending;
                    _pending = new List<NetworkActivityEvent>(_options.MaxBatchSize);
                }
            }

            if (toFlush != null)
            {
                _onBatch(toFlush);
            }
        }

        /// <summary>
        /// Implements <see cref="IDisposable"/>. Flushes any remaining events and stops the flush timer. After this is called,
        /// no further events will be accepted.
        /// </summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
            }

            _timer.Dispose();
            Flush();
        }
    }
}
