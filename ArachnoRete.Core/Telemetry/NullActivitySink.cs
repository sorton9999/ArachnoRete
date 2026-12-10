//-----------------------------------------------------------------------
// <copyright file="NullActivitySink.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// A sink that ignores every event (Null Object). It is the default so callers never null-check.
    /// </summary>
    public sealed class NullActivitySink : INetworkActivitySink
    {
        /// <summary>The shared instance.</summary>
        public static readonly NullActivitySink Instance = new();

        private NullActivitySink()
        {
        }

        /// <summary>
        /// An empty implementation that ignores every event.
        /// </summary>
        /// <param name="activity">The network activity event.</param>
        public void OnActivity(NetworkActivityEvent activity)
        {
        }
    }
}
