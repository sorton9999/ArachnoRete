//-----------------------------------------------------------------------
// <copyright file="NetworkSnapshotBuilder.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using ArachnoRete.Core.Telemetry;

namespace ArachnoRete.Core.Visualization
{
    /// <summary>
    /// Copies the live network state into an immutable <see cref="NetworkSnapshot"/>.
    /// </summary>
    /// <remarks>The caller must make sure the network is not changing while this runs.</remarks>
    public static class NetworkSnapshotBuilder
    {
        /// <summary>Builds a snapshot.</summary>
        /// <param name="root">Network root.</param>
        /// <param name="graph">Graph model built from the same moment.</param>
        /// <param name="history">Recent events, oldest first (may be empty).</param>
        /// <param name="options">Capture options.</param>
        public static NetworkSnapshot Build(
            RootNode root,
            ReteGraphModel graph,
            IReadOnlyList<NetworkActivityEvent> history,
            NetworkSnapshotOptions? options = null)
        {
            options ??= new NetworkSnapshotOptions();
            var describer = options.Describer ?? DefaultPayloadDescriber.Instance;
            var ids = ReteGraphWalker.BuildNodeIdMap(root);

            var items = new Dictionary<string, SnapshotNodeItems>();
            if (options.IncludeItems && options.MaxItemsPerNode > 0)
            {
                foreach (var (node, id) in ids)
                {
                    IEnumerable<object>? source = node switch
                    {
                        AlphaMemory alpha => alpha.Facts.Cast<object>(),
                        ILatentMemory latent => latent.Tokens,
                        _ => null
                    };
                    if (source == null) continue;

                    var all = source.ToList();
                    var copied = all.Take(options.MaxItemsPerNode)
                        .Select(o => new SnapshotItem(describer.Summarize(o), describer.Describe(o, options.DescribeDepth)))
                        .ToList();
                    items[id] = new SnapshotNodeItems(id, all.Count, copied);
                }
            }

            var events = new List<SnapshotEvent>();
            if (options.MaxEvents > 0)
            {
                foreach (var e in history.Skip(Math.Max(0, history.Count - options.MaxEvents)))
                {
                    string? nodeId = e.Node != null && ids.TryGetValue(e.Node, out var nid) ? nid : null;
                    events.Add(new SnapshotEvent(
                        e.Sequence, e.Kind, nodeId, e.CorrelationId, e.CausedBy, e.Timestamp,
                        e.IsEntry, e.IsExit, e.IsMatchWithdrawn, describer.Summarize(e.Payload)));
                }
            }

            return new NetworkSnapshot(DateTimeOffset.UtcNow, graph, items, events);
        }
    }
}
