//-----------------------------------------------------------------------
// <copyright file="IReteGraphExporter.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
namespace ArachnoRete.Core.Visualization
{
    /// <summary>
    /// Defines a contract for rendering a <see cref="ReteGraphModel"/> into a specific textual graph format, such 
    /// as Graphviz DOT or Mermaid flowchart syntax. Implementations are purely presentational and must not mutate 
    /// the supplied model.
    /// </summary>
    public interface IReteGraphExporter
    {
        /// <summary>
        /// Renders the supplied graph model into a textual representation suitable for the exporter's target format.
        /// </summary>
        /// <param name="model">The graph model to render.</param>
        /// <returns>A string containing the rendered graph.</returns>
        string Export(ReteGraphModel model);
    }
}
