//-----------------------------------------------------------------------
// <copyright file="DotGraphExporter.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System.Text;

namespace ArachnoRete.Core.Visualization
{
    /// <summary>
    /// Renders a <see cref="ReteGraphModel"/> as a Graphviz DOT digraph. Terminal nodes are rendered in green, 
    /// nodes shared by more than one rule (e.g. via Beta-Node Sharing) are highlighted in yellow, and all other 
    /// nodes use the default shape and color.
    /// </summary>
    public sealed class DotGraphExporter : IReteGraphExporter
    {
        /// <summary>
        /// Exports the specified Rete graph model to a DOT format string for visualization.
        /// </summary>
        /// <param name="model">The Rete graph model to export.</param>
        /// <returns>A string containing the DOT representation of the Rete graph.</returns>
        public string Export(ReteGraphModel model)
        {
            var sb = new StringBuilder();
            sb.AppendLine("digraph ReteNetwork {");
            if (!string.IsNullOrWhiteSpace(model.RegistryStatistics))
            {
                sb.AppendLine("  // --- BetaNodeRegistry statistics ---");
                foreach (var line in model.RegistryStatistics.Trim().Split('\n'))
                {
                    sb.AppendLine($"  // {line.TrimEnd('\r')}");
                }
                sb.AppendLine("  // -----------------------------------");
            }
            sb.AppendLine("  rankdir=TB;");
            sb.AppendLine("  node [fontname=\"Helvetica\"];");

            foreach (var node in model.Nodes)
            {
                string style = DescribeStyle(node);
                string label = Escape(BuildLabel(node));
                sb.AppendLine($"  \"{node.Id}\" [label=\"{label}\", {style}];");
            }

            foreach (var edge in model.Edges)
            {
                sb.AppendLine($"  \"{edge.FromId}\" -> \"{edge.ToId}\";");
            }

            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>
        /// Determines the DOT shape/color attributes for a node based on its kind and whether it is shared.
        /// </summary>
        /// <param name="node">The node to style.</param>
        /// <returns>A DOT attribute fragment, excluding the enclosing brackets.</returns>
        private static string DescribeStyle(ReteGraphNode node)
        {
            if (node.NodeKind == "TerminalNode")
            {
                return "shape=box, style=filled, fillcolor=lightgreen";
            }
            if (node.NodeKind == "RootNode")
            {
                return "shape=ellipse, style=filled, fillcolor=lightgray";
            }
            if (node.IsShared)
            {
                return "shape=box, style=filled, fillcolor=lightyellow";
            }
            return "shape=box";
        }

        /// <summary>
        /// Builds the display label for a node, appending the list of rules sharing it when applicable, the 
        /// rule's fire count when rendering a terminal node, and per-node cache hit/miss counts when available.
        /// </summary>
        /// <param name="node">The node to label.</param>
        /// <returns>The composed label text.</returns>
        private static string BuildLabel(ReteGraphNode node)
        {
            string label = node.LiveItemCount.HasValue ? $"{node.Label} [{node.LiveItemCount.Value}]" : node.Label;
            if (node.CacheHits.HasValue && node.CacheMisses.HasValue)
            {
                label += $"\\n(cache: {node.CacheHits.Value}H/{node.CacheMisses.Value}M)";
            }
            if (node.PredicateLabels.Count > 0)
            {
                label += $"\\n[predicates: {string.Join("; ", node.PredicateLabels)}]";
            }
            if (node.NodeKind == "TerminalNode")
            {
                return node.FireCount.HasValue ? $"{label}\\n(fired: {node.FireCount.Value}x)" : label;
            }
            if (node.RuleNames.Count <= 1)
            {
                return label;
            }
            return $"{label}\\n[shared: {string.Join(", ", node.RuleNames)}]";
        }

        /// <summary>
        /// Escapes characters that are not valid within a DOT quoted string label.
        /// </summary>
        /// <param name="value">The raw label text.</param>
        /// <returns>The escaped label text.</returns>
        private static string Escape(string value) => value.Replace("\"", "\\\"");
    }
}
