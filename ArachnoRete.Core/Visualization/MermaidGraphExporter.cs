//-----------------------------------------------------------------------
// <copyright file="MermaidGraphExporter.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System.Linq;
using System.Text;

namespace ArachnoRete.Core.Visualization
{
    /// <summary>
    /// Renders a <see cref="ReteGraphModel"/> as a Mermaid flowchart (<c>graph TD</c>). Terminal nodes and nodes 
    /// shared by more than one rule (e.g. via Beta-Node Sharing) are tagged with CSS classes so they render with 
    /// distinct styling in Mermaid-compatible viewers.
    /// </summary>
    public sealed class MermaidGraphExporter : IReteGraphExporter
    {
        /// <summary>
        /// Exports a ReteGraphModel to a Mermaid graph definition string.  
        /// </summary>
        /// <param name="model">The ReteGraphModel to export.</param>
        /// <returns>A Mermaid-formatted string representing the graph.</returns>
        public string Export(ReteGraphModel model)
        {
            var sb = new StringBuilder();
            sb.AppendLine("graph TD");
            if (!string.IsNullOrWhiteSpace(model.RegistryStatistics))
            {
                sb.AppendLine("  %% --- BetaNodeRegistry statistics ---");
                foreach (var line in model.RegistryStatistics.Trim().Split('\n'))
                {
                    sb.AppendLine($"  %% {line.TrimEnd('\r')}");
                }
                sb.AppendLine("  %% -----------------------------------");
            }

            foreach (var node in model.Nodes)
            {
                sb.AppendLine($"  {node.Id}[\"{Escape(BuildLabel(node))}\"]");
            }

            foreach (var edge in model.Edges)
            {
                sb.AppendLine($"  {edge.FromId} --> {edge.ToId}");
            }

            var terminalNodes = model.Nodes.Where(n => n.NodeKind == "TerminalNode").ToList();
            var sharedNodes = model.Nodes.Where(n => n.NodeKind != "TerminalNode" && n.IsShared).ToList();

            if (terminalNodes.Count > 0 || sharedNodes.Count > 0)
            {
                sb.AppendLine("  classDef terminal fill:#9ee9,stroke:#2e7d32;");
                sb.AppendLine("  classDef shared fill:#fee9,stroke:#aa0;");
            }
            if (terminalNodes.Count > 0)
            {
                sb.AppendLine($"  class {string.Join(",", terminalNodes.Select(n => n.Id))} terminal;");
            }
            if (sharedNodes.Count > 0)
            {
                sb.AppendLine($"  class {string.Join(",", sharedNodes.Select(n => n.Id))} shared;");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Builds the display label for a node, appending the list of rules sharing it when applicable, the 
        /// rule's fire count when rendering a terminal node, and per-node cache hit/miss counts when available.
        /// </summary>
        /// <param name="node">The node to label.</param>
        /// <returns>The composed label text.</returns>
        private static string BuildLabel(ReteGraphNode node)
        {
            string label = node.LiveItemCount.HasValue ? $"{node.Label} ({node.LiveItemCount.Value} item(s))" : node.Label;
            if (node.CacheHits.HasValue && node.CacheMisses.HasValue)
            {
                label += $" (cache: {node.CacheHits.Value}H/{node.CacheMisses.Value}M)";
            }
            if (node.PredicateLabels.Count > 0)
            {
                label += $" [predicates: {string.Join("; ", node.PredicateLabels)}]";
            }
            if (node.NodeKind == "TerminalNode")
            {
                return node.FireCount.HasValue ? $"{label} (fired: {node.FireCount.Value}x)" : label;
            }
            if (node.RuleNames.Count <= 1)
            {
                return label;
            }
            return $"{label} [shared: {string.Join(", ", node.RuleNames)}]";
        }

        /// <summary>
        /// Escapes characters that are not valid within a Mermaid quoted node label.
        /// </summary>
        /// <param name="value">The raw label text.</param>
        /// <returns>The escaped label text.</returns>
        private static string Escape(string value) => value.Replace("\"", "&quot;");
    }
}
