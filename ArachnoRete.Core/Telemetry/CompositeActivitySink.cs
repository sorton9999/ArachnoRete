//-----------------------------------------------------------------------
// <copyright file="CompositeActivitySink.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// Fans each event out to several sinks (Composite). Add and remove are thread-safe;
    /// dispatch reads an immutable snapshot and takes no lock.
    /// </summary>
    public sealed class CompositeActivitySink : INetworkActivitySink
    {
        private readonly object _gate = new();
        private INetworkActivitySink[] _sinks = Array.Empty<INetworkActivitySink>();

        /// <summary>Gets the number of registered sinks.</summary>
        public int Count => _sinks.Length;

        /// <summary>Adds a sink if it is not already registered.</summary>
        /// <param name="sink">The sink to add.</param>
        public void Add(INetworkActivitySink sink)
        {
            ArgumentNullException.ThrowIfNull(sink);
            lock (_gate)
            {
                if (Array.IndexOf(_sinks, sink) >= 0)
                {
                    return;
                }
                var next = new INetworkActivitySink[_sinks.Length + 1];
                _sinks.CopyTo(next, 0);
                next[^1] = sink;
                _sinks = next;
            }
        }

        /// <summary>Removes a sink.</summary>
        /// <param name="sink">The sink to remove.</param>
        /// <returns>True if it was registered.</returns>
        public bool Remove(INetworkActivitySink sink)
        {
            lock (_gate)
            {
                int index = Array.IndexOf(_sinks, sink);
                if (index < 0)
                {
                    return false;
                }
                var next = new INetworkActivitySink[_sinks.Length - 1];
                Array.Copy(_sinks, 0, next, 0, index);
                Array.Copy(_sinks, index + 1, next, index, _sinks.Length - index - 1);
                _sinks = next;
                return true;
            }
        }

        /// <inheritdoc />
        public void OnActivity(NetworkActivityEvent activity)
        {
            foreach (var sink in _sinks)
            {
                sink.OnActivity(activity);
            }
        }
    }
}
