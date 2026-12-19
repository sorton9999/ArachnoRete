using System.Collections.Generic;

namespace ArachnoRete.Core
{
    /// <summary>
    /// Implemented by nodes that can carry human-readable labels describing the predicates they evaluate.
    /// A node shared by several rules (Beta-Node Sharing) can carry more than one label.
    /// </summary>
    public interface IPredicateLabeled
    {
        /// <summary>
        /// Gets the distinct predicate labels recorded for this node, in the order they were added.
        /// </summary>
        IReadOnlyList<string> PredicateLabels { get; }

        /// <summary>
        /// Records a predicate label on this node. Null, blank and duplicate labels are ignored.
        /// </summary>
        /// <param name="label">The label to record.</param>
        void AddPredicateLabel(string? label);
    }
}
