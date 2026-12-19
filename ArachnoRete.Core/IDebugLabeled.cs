using System.Collections.Generic;

namespace ArachnoRete.Core
{
    /// <summary>
    /// Implemented by nodes that can carry human-readable labels describing the predicates they evaluate.
    /// A node shared by several rules (Beta-Node Sharing) can carry more than one label.
    /// </summary>
    public interface IDebugLabeled
    {
        /// <summary>
        /// Gets the distinct labels recorded for this node, in the order they were added.
        /// </summary>
        IReadOnlyList<string> DebugLabels { get; }

        /// <summary>
        /// Records a label on this node. Null, blank and duplicate labels are ignored.
        /// </summary>
        /// <param name="label">The label to record.</param>
        void AddDebugLabel(string? label);
    }
}
