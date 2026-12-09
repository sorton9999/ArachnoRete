//-----------------------------------------------------------------------
// <copyright file="RuleFiredEventArgs.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System;

namespace ArachnoRete.Engine
{
    /// <summary>
    /// Provides timing and group details for a successfully fired rule activation.
    /// </summary>
    public sealed class RuleFiredEventArgs : EventArgs
    {
        public RuleFiredEventArgs(
            string agendaGroup,
            string ruleName,
            DateTimeOffset firedAt,
            TimeSpan duration,
            Guid? activationId = null)
        {
            AgendaGroup = agendaGroup;
            RuleName = ruleName;
            FiredAt = firedAt;
            Duration = duration;
            ActivationId = activationId;
        }

        public string AgendaGroup { get; }

        public string RuleName { get; }

        public DateTimeOffset FiredAt { get; }

        public TimeSpan Duration { get; }

        public Guid? ActivationId { get; }
    }
}
