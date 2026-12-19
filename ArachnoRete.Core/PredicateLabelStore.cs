using System.Collections.Generic;

namespace ArachnoRete.Core
{
    /// <summary>
    /// Thread-safe, de-duplicating label list used by nodes that implement <see cref="IPredicateLabeled"/>.
    /// </summary>
    internal sealed class PredicateLabelStore
    {
        private readonly List<string> _labels = new();
        private readonly object _gate = new();

        /// <summary>
        /// Returns a copy of the labels recorded so far.
        /// </summary>
        public IReadOnlyList<string> Snapshot()
        {
            lock (_gate) return _labels.ToArray();
        }

        /// <summary>
        /// Adds a label unless it is null, blank or already present.
        /// </summary>
        public void Add(string? label)
        {
            if (string.IsNullOrWhiteSpace(label)) return;
            lock (_gate)
            {
                if (!_labels.Contains(label)) _labels.Add(label);
            }
        }
    }
}
