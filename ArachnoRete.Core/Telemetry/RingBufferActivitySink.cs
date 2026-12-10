//-----------------------------------------------------------------------
// <copyright file="RingBufferActivitySink.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// A sink that keeps only the most recent events in a fixed-size ring, used as the history for snapshots.
    /// Enqueue is O(1) and allocation-free after construction.
    /// </summary>
    /// <remarks>
    /// Designed for lightweight snapshot history capture:
    /// <list type="bullet">
    /// <item><description><see cref="OnActivity"/> is O(1) and allocation-free after construction.</description></item>
    /// <item><description><see cref="ToList"/> returns a stable copy ordered from oldest to newest.</description></item>
    /// </list>
    /// Thread-safety: writes and reads are synchronized with a private lock.
    /// </remarks>
    public sealed class RingBufferActivitySink : INetworkActivitySink
    {
        /// <summary>
        /// Circular storage for retained events. Slots are null only before they are first filled.
        /// </summary>
        private readonly NetworkActivityEvent?[] _ring;

        /// <summary>
        /// Synchronizes concurrent writers/readers over <see cref="_ring"/>, <see cref="_next"/>, and <see cref="_count"/>.
        /// </summary>
        private readonly object _gate = new();

        /// <summary>
        /// Index of the next slot to write. Advances modulo <see cref="_ring"/> length.
        /// </summary>
        private int _next;

        /// <summary>
        /// Number of valid events currently retained (never exceeds <see cref="_ring"/> length).
        /// </summary>
        private int _count;

        /// <summary>
        /// Creates a ring buffer sink with the specified retention capacity.
        /// </summary>
        /// <param name="capacity">
        /// Maximum number of events to retain. Must be at least 1.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="capacity"/> is less than 1.
        /// </exception>
        public RingBufferActivitySink(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
            _ring = new NetworkActivityEvent?[capacity];
        }

        /// <summary>
        /// Gets the maximum number of events this sink can retain.
        /// </summary>
        public int Capacity => _ring.Length;

        /// <summary>
        /// Appends one activity event to the ring.
        /// </summary>
        /// <param name="activity">The event to retain.</param>
        /// <remarks>
        /// If the ring is full, this call overwrites the oldest retained event.
        /// </remarks>
        public void OnActivity(NetworkActivityEvent activity)
        {
            lock (_gate)
            {
                _ring[_next] = activity;
                _next = (_next + 1) % _ring.Length;
                if (_count < _ring.Length) _count++;
            }
        }

        /// <summary>
        /// Returns a snapshot copy of retained events ordered from oldest to newest.
        /// </summary>
        /// <returns>
        /// A list containing up to <see cref="Capacity"/> events in chronological ring order.
        /// </returns>
        public IReadOnlyList<NetworkActivityEvent> ToList()
        {
            lock (_gate)
            {
                var list = new List<NetworkActivityEvent>(_count);
                int start = _count < _ring.Length ? 0 : _next;
                for (int i = 0; i < _count; i++)
                {
                    list.Add(_ring[(start + i) % _ring.Length]!);
                }
                return list;
            }
        }
    }
}
