//-----------------------------------------------------------------------
// <copyright file="DefaultPayloadDescriber.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

using System.Reflection;

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// Default implementation of <see cref="IActivityPayloadDescriber"/> used for logs, tooltips,
    /// snapshots and drill-down views.
    /// </summary>
    /// <remarks>
    /// Behavior:
    /// <list type="bullet">
    /// <item><description>Summarizes <see cref="Token"/> payloads as alias/value pairs.</description></item>
    /// <item><description>Builds a depth-limited detail tree for facts and token bindings.</description></item>
    /// <item><description>Uses reflection for public instance properties and skips base <see cref="Fact"/> members.</description></item>
    /// <item><description>Optionally truncates long value text with an ellipsis.</description></item>
    /// </list>
    /// </remarks>
    public sealed class DefaultPayloadDescriber : IActivityPayloadDescriber
    {
        /// <summary>
        /// Maximum number of characters retained for one rendered value.
        /// 0 means no limit.
        /// </summary>
        private readonly int _maxText;

        /// <summary>
        /// Creates a describer with optional text truncation.
        /// </summary>
        /// <param name="maxTextLength">
        /// Longest text kept for one value before it is cut with an ellipsis.
        /// Use 0 for no limit; otherwise minimum is 4.
        /// Default is 300.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="maxTextLength"/> is negative or between 1 and 3.
        /// </exception>
        public DefaultPayloadDescriber(int maxTextLength = 300)
        {
            if (maxTextLength < 0 || (maxTextLength > 0 && maxTextLength < 4))
            {
                throw new ArgumentOutOfRangeException(nameof(maxTextLength), "Use 0 for no limit, or at least 4.");
            }
            _maxText = maxTextLength;
        }

        /// <summary>
        /// Shared default instance (uses the constructor defaults).
        /// </summary>
        public static DefaultPayloadDescriber Instance { get; } = new();

        /// <summary>
        /// Produces a compact one-line summary of a payload.
        /// </summary>
        /// <param name="payload">Fact, token, or null.</param>
        /// <returns>
        /// <c>(none)</c> for null; <c>Token(alias=value,...)</c> for tokens;
        /// otherwise the payload's <c>ToString()</c> (possibly truncated).
        /// </returns>
        public string Summarize(object? payload)
        {
            switch (payload)
            {
                case null:
                    return "(none)";
                case Token token:
                    return "Token(" + string.Join(", ", token.NamedFacts.Select(kv => $"{kv.Key}={Short(kv.Value)}")) + ")";
                default:
                    return Short(payload);
            }
        }

        /// <summary>
        /// Produces a structured detail tree for a payload.
        /// </summary>
        /// <param name="payload">Fact, token, or null.</param>
        /// <param name="maxDepth">
        /// Maximum recursion depth for nested property expansion.
        /// At depth 0, values are rendered as text leaves.
        /// </param>
        /// <returns>
        /// A <see cref="PayloadDetail"/> root. For tokens, children are alias-bound facts;
        /// for non-tokens, the root name is the runtime type (or <c>(none)</c>).
        /// </returns>
        public PayloadDetail Describe(object? payload, int maxDepth = 3)
        {
            if (payload is Token token)
            {
                var children = token.NamedFacts
                    .Select(kv => DescribeFact(kv.Key, kv.Value, maxDepth - 1))
                    .ToList();
                return new PayloadDetail("Token", null, children);
            }

            return DescribeFact(payload?.GetType().Name ?? "(none)", payload, maxDepth);
        }

        /// <summary>
        /// Recursively converts one fact/value into a detail node.
        /// </summary>
        /// <param name="name">Label for this node (alias or property name).</param>
        /// <param name="fact">Value to describe.</param>
        /// <param name="depth">Remaining recursion depth.</param>
        /// <returns>A detail node with optional children.</returns>
        private PayloadDetail DescribeFact(string name, object? fact, int depth)
        {
            if (fact == null || IsSimple(fact) || depth <= 0)
            {
                return new PayloadDetail(name, Short(fact), Array.Empty<PayloadDetail>());
            }

            var props = new List<PayloadDetail>();
            foreach (var p in fact.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                // Skip indexers, unreadable properties, and base Fact members to reduce noise.
                if (p.GetIndexParameters().Length > 0 || !p.CanRead || p.DeclaringType == typeof(Fact))
                {
                    continue;
                }

                object? value;
                try { value = p.GetValue(fact); }
                catch { value = "(unreadable)"; }

                props.Add(DescribeFact(p.Name, value, depth - 1));
            }

            return new PayloadDetail(name, fact.GetType().Name, props);
        }

        /// <summary>
        /// Determines whether a value should be treated as a leaf scalar.
        /// </summary>
        /// <param name="value">Value to classify.</param>
        /// <returns>
        /// True for common scalar types (string, primitive, enum, decimal, Guid, Date/Time, TimeSpan).
        /// </returns>
        private static bool IsSimple(object value) =>
            value is string || value.GetType().IsPrimitive || value.GetType().IsEnum ||
            value is decimal || value is Guid || value is DateTime || value is DateTimeOffset || value is TimeSpan;

        /// <summary>
        /// Converts a value to display text and applies the configured truncation policy.
        /// </summary>
        /// <param name="value">Value to render.</param>
        /// <returns>Display text; <c>null</c> values render as <c>\"null\"</c>.</returns>
        private string Short(object? value)
        {
            var text = value?.ToString() ?? "null";
            if (_maxText <= 0 || text.Length <= _maxText) return text;
            return text.Substring(0, _maxText - 3) + "...";
        }
    }
}
