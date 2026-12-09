//-----------------------------------------------------------------------
// <copyright file="Agenda.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace ArachnoRete.Core
{
    /// <summary>
    /// The Agenda class manages pending rule activations in a Rete-based rule engine. It maintains a list of activations 
    /// that have been triggered but not yet executed.
    /// </summary>
    public class Agenda
    {
        /// <summary>
        /// Raised whenever the agenda-group focus stack changes.
        /// </summary>
        public event EventHandler<AgendaFocusStackChangedEventArgs>? FocusStackChanged;
        /// <summary>
        /// Raised after a rule activation completes successfully.
        /// </summary>
        public event Action<AgendaGroupActivityRecord>? ActivationFired;
        /// <summary>
        /// Raised whenever a registered agenda group's runtime statistics change.
        /// </summary>
        public event Action<AgendaGroupRuntimeStatistics>? GroupStatisticsUpdated;

        /// <summary>
        /// The default group.  All rules without a group assignment belong to this.
        /// </summary>
        public const string MainAgendaGroup = "MAIN";
        /// <summary>
        /// Registered agenda groups. The agenda coordinates them while each group owns its local behavior.
        /// </summary>
        private readonly Dictionary<string, AgendaGroup> _groups = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>
        /// The list of active groups whose rules are firing first.
        /// </summary>
        private readonly List<string> _agendaGroupFocusStack = new() { MainAgendaGroup };
        /// <summary>
        /// Stores fired activation keys per fact revision, preventing repeats within one revision while permitting reactivation after updates.
        /// </summary>
        private readonly HashSet<string> _firedActivationsRegistry = new();
        /// <summary>
        /// Tracks update revisions by fact instance for revision-aware activation refraction.
        /// </summary>
        private readonly Dictionary<object, long> _factRevisions = new(ReferenceEqualityComparer.Instance);
        /// <summary>
        /// This is a list that allows the agenda to generate stable keys for activations that involve reference types, ensuring
        /// that even if the same object instance is used in multiple activations, it can be uniquely identified and tracked. The
        /// table automatically cleans up entries when the associated objects are no longer referenced elsewhere, preventing memory
        /// leaks.
        /// </summary>
        private readonly ConditionalWeakTable<object, ActivationIdentity> _objectIdentities = new();
        /// <summary>
        /// Holds the next unique identity value to assign to an object when generating activation keys. This counter is incremented
        /// each time a new reference type is encountered, ensuring that each object can be uniquely identified in the activation key
        /// generation process.
        /// </summary>
        private long _nextObjectIdentity;
        /// <summary>
        /// Controls whether agenda groups collect runtime counters and timing information.
        /// </summary>
        private bool _collectStatistics = true;
        /// <summary>
        /// Controls whether agenda groups retain activity records.
        /// </summary>
        private bool _recordGroupActivityLog = true;
        /// <summary>
        /// Controls whether the agenda writes diagnostic Console.WriteLine trace messages. Disabled by default.
        /// </summary>
        public bool EnableConsoleTraceLogging { get; set; }

        /// <summary>
        /// Constructor
        /// </summary>
        public Agenda()
        {
            _groups.Add(MainAgendaGroup, CreateAgendaGroup(MainAgendaGroup));
            RecordActivity(MainAgendaGroup, "GroupRegistered");
            RecordGroupFocus(MainAgendaGroup, "GroupFocused");
        }

        /// <summary>
        /// Gets or sets whether agenda groups collect timing and activity counters. Enabled by default.
        /// </summary>
        public bool CollectStatistics
        {
            get => _collectStatistics;
            set
            {
                _collectStatistics = value;
                foreach (AgendaGroup group in _groups.Values) group.CollectStatistics = value;
            }
        }

        /// <summary>
        /// Gets or sets whether agenda groups retain activity-log records.
        /// </summary>
        public bool RecordGroupActivityLog
        {
            get => _recordGroupActivityLog;
            set
            {
                _recordGroupActivityLog = value;
                foreach (AgendaGroup group in _groups.Values) group.RecordActivityLog = value;
            }
        }

        /// <summary>
        /// Does the agenda currently have any pending activations? This property returns true if there are one or more 
        /// activations in the agenda, indicating that there are rules that have been triggered and are waiting to be 
        /// fired. If this property returns false, it means that there are no pending activations and the agenda is 
        /// currently empty or all activations are in a non-pending state.
        /// </summary>
        public bool HasActivations
        {
            get
            {
                return _groups.Values.Any(group => group.HasActivations);
            }
        }

        /// <summary>
        /// An accessor for the list of pending activations in the agenda. This property returns a read-only enumerable collection 
        /// of Activation objects.
        /// </summary>
        public IEnumerable<Activation> Activations => _groups.Values
            .SelectMany(group => group.Activations)
            .OrderBy(activation => activation);

        /// <summary>
        /// Gets the agenda group currently receiving firing priority.
        /// </summary>
        public string FocusedAgendaGroup => _agendaGroupFocusStack[^1];

        /// <summary>
        /// Gets the current agenda-group focus stack, from the base group to the focused group.
        /// </summary>
        public IReadOnlyList<string> AgendaGroupFocusStack => _agendaGroupFocusStack.AsReadOnly();

        /// <summary>
        /// Gets the registered agenda-group names.
        /// </summary>
        public IReadOnlyCollection<string> AgendaGroups => _groups.Keys.ToArray();

        /// <summary>
        /// Gets the most recent group-activity records. The log retains at most 1,000 records.
        /// </summary>
        public IReadOnlyList<AgendaGroupActivityRecord> GroupActivityLog =>
            Array.AsReadOnly(_groups.Values.SelectMany(group => group.ActivityLog).OrderBy(record => record.Timestamp).TakeLast(1000).ToArray());

        /// <summary>
        /// Gets a snapshot of timing and activity counters for every registered group.
        /// </summary>
        public IReadOnlyList<AgendaGroupRuntimeStatistics> GetAgendaGroupRuntimeStatistics()
        {
            return _groups.Values
                .Select(group => group.GetRuntimeStatistics())
                .OrderBy(statistics => statistics.GroupName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <summary>
        /// Formats group timing counters and recent activity into a diagnostic report.
        /// </summary>
        public string GetAgendaGroupStatistics()
        {
            var report = new StringBuilder();
            report.AppendLine("Agenda Group Statistics:");
            foreach (AgendaGroupRuntimeStatistics statistics in GetAgendaGroupRuntimeStatistics())
            {
                report.AppendLine($"  {statistics.GroupName}:");
                report.AppendLine($"    Focuses: {statistics.FocusCount}");
                report.AppendLine($"    Rule activations: {statistics.ActivationCount}");
                report.AppendLine($"    Last focused (UTC): {FormatTimestamp(statistics.LastFocusedAt)}");
                report.AppendLine($"    Last activation (UTC): {FormatTimestamp(statistics.LastActivationAt)}");
                report.AppendLine($"    Total run time: {statistics.TotalRunTime.TotalMilliseconds:F3} ms");
                report.AppendLine($"    Waits: {statistics.WaitCount}, total wait: {statistics.TotalWaitTime.TotalMilliseconds:F3} ms" +
                    (statistics.IsWaiting ? $", currently waiting: {statistics.CurrentWaitTime.TotalMilliseconds:F3} ms" : string.Empty));
            }

            report.AppendLine("Recent Group Activity (last 1000 records):");
            foreach (AgendaGroupActivityRecord activity in GroupActivityLog)
            {
                string rule = activity.RuleName == null ? string.Empty : $" rule='{activity.RuleName}'";
                string duration = activity.Duration.HasValue ? $" duration={activity.Duration.Value.TotalMilliseconds:F3} ms" : string.Empty;
                report.AppendLine($"  {activity.Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff 'UTC'", CultureInfo.InvariantCulture)} " +
                    $"[{activity.GroupName}] {activity.Activity}{rule}{duration}");
            }
            return report.ToString();
        }

        /// <summary>
        /// Clears the retained activity history without resetting cumulative group counters.
        /// </summary>
        public void ClearGroupActivityLog()
        {
            foreach (AgendaGroup group in _groups.Values) group.ClearActivityLog();
        }

        /// <summary>
        /// Registers a new agenda group. Names are unique without regard to case; `MAIN` is registered by default.
        /// </summary>
        public string DefineAgendaGroup(string groupName)
        {
            string normalizedName = NormalizeAgendaGroupName(groupName);
            if (_groups.ContainsKey(normalizedName))
            {
                throw new InvalidOperationException($"Agenda group '{normalizedName}' is already defined.");
            }

            _groups.Add(normalizedName, CreateAgendaGroup(normalizedName));
            RecordActivity(normalizedName, "GroupRegistered");
            return normalizedName;
        }

        /// <summary>
        /// Resolves a registered group name to its canonical spelling, or throws if it is unknown.
        /// </summary>
        public string ResolveAgendaGroupName(string groupName)
        {
            string normalizedName = NormalizeAgendaGroupName(groupName);
            if (!_groups.TryGetValue(normalizedName, out AgendaGroup? group))
            {
                throw new InvalidOperationException($"Agenda group '{normalizedName}' has not been defined.");
            }
            return group.Name;
        }

        /// <summary>
        /// Places an agenda group on top of the focus stack. The focused group fires before groups below it.
        /// </summary>
        public void FocusAgendaGroup(string groupName)
        {
            groupName = ResolveAgendaGroupName(groupName);
            if (!string.Equals(FocusedAgendaGroup, groupName, StringComparison.Ordinal))
            {
                IReadOnlyList<string> previousStack = CaptureFocusStack();
                _agendaGroupFocusStack.Add(groupName);
                RecordGroupFocus(groupName, "GroupFocused");
                NotifyFocusStackChanged(previousStack, AgendaFocusStackChangeReason.GroupFocused);
            }
        }

        /// <summary>
        /// Removes the currently focused group, returning focus to the previous group. The base `MAIN` group cannot be removed.
        /// </summary>
        /// <returns>True when a focused group was removed; otherwise false.</returns>
        public bool PopAgendaGroupFocus()
        {
            return PopAgendaGroupFocus(AgendaFocusStackChangeReason.GroupPopped);
        }

        /// <summary>
        /// Pop the currently focused group from the focus stack, returning focus to the previous group. The base `MAIN` group
        /// cannot be removed. Notify subscribers of the change with the specified reason.
        /// </summary>
        /// <param name="reason">The reason for popping the focused group.</param>
        /// <returns>True when a focused group was removed; otherwise false.</returns>
        private bool PopAgendaGroupFocus(AgendaFocusStackChangeReason reason)
        {
            if (_agendaGroupFocusStack.Count <= 1) return false;
            IReadOnlyList<string> previousStack = CaptureFocusStack();
            string poppedGroup = FocusedAgendaGroup;
            _agendaGroupFocusStack.RemoveAt(_agendaGroupFocusStack.Count - 1);
            RecordActivity(poppedGroup, "FocusPopped");
            RecordGroupFocus(FocusedAgendaGroup, "FocusResumed");
            NotifyFocusStackChanged(previousStack, reason);
            return true;
        }

        /// <summary>
        /// Determines whether the named group contains pending activations.
        /// </summary>
        public bool HasActivationsInGroup(string groupName)
        {
            groupName = ResolveAgendaGroupName(groupName);
            return _groups[groupName].HasActivations;
        }

        /// <summary>
        /// Registers a readiness hook for a group. All registered hooks must return true before its pending activations can fire.
        /// </summary>
        /// <param name="groupName">A previously registered agenda group.</param>
        /// <param name="canResume">Returns true when the group is ready to fire.</param>
        /// <returns>A registration that removes the hook when disposed.</returns>
        public IDisposable RegisterWaitForHook(string groupName, Func<bool> canResume)
        {
            ArgumentNullException.ThrowIfNull(canResume);
            groupName = ResolveAgendaGroupName(groupName);
            return _groups[groupName].RegisterReadinessStrategy(new AgendaGroup.DelegateReadinessStrategy(canResume));
        }

        /// <summary>
        /// Registers a readiness strategy directly with a group.
        /// </summary>
        /// <param name="groupName">A previously registered agenda group.</param>
        /// <param name="strategy">The strategy that determines whether the group can resume firing.</param>
        /// <returns>A registration that removes the strategy when disposed.</returns>
        public IDisposable RegisterReadinessStrategy(string groupName, IAgendaGroupReadinessStrategy strategy)
        {
            groupName = ResolveAgendaGroupName(groupName);
            return _groups[groupName].RegisterReadinessStrategy(strategy);
        }

        /// <summary>
        /// Adds an activation unless the tuple is already pending or has fired at its current fact revision.
        /// </summary>
        /// <param name="activation">The Activation object to add to the list of activations.</param>
        public void Add(Activation activation)
        {
            activation.AgendaGroupName = ResolveAgendaGroupName(activation.AgendaGroupName);
            string tupleKey = GenerateTupleKey(activation.RuleName, activation.Match);
            AgendaGroup group = _groups[activation.AgendaGroupName];
            if (group.HasPendingMatch(existing =>
                GenerateTupleKey(existing.RuleName, existing.Match) == tupleKey))
            {
                return;
            }

            string keyFacts = GenerateActivationKey(activation);
            if (_firedActivationsRegistry.Contains(keyFacts))
            {
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[AGENDA] Skipping activation of rule '{activation.RuleName}' with facts [{keyFacts}] as it has already been fired.");
                }
                return;
            }
            group.Add(activation);

            // If Auto Focus is set for an activation in this Agenda, set it.
            if (activation.AutoFocus &&
                !String.Equals(FocusedAgendaGroup, activation.AgendaGroupName, StringComparison.OrdinalIgnoreCase))
            {
                FocusAgendaGroup(activation.AgendaGroupName);
            }
        }

        /// <summary>
        /// Removes any pending activations from the agenda that are associated with the specified fact. This is typically 
        /// called when a fact is retracted from the working memory, ensuring that any rules that were triggered by that 
        /// fact but have not yet fired are cancelled and will not execute based on outdated information. If a token is
        /// provided, it will remove activations where the token's fact matches the retracted fact.
        /// </summary>
        /// <param name="factOrToken">The fact or token object to remove.</param>
        /// <returns>The number of activations removed from the agenda.</returns>
        public int RemoveByFact(object factOrToken)
        {
            // Remove any activation where the Match (Token) contains the retracted fact
            int removedCount = 0;
            if (factOrToken is Token token)
            {
                removedCount = RemoveFromGroups(a => a.Match.NamedFacts.Values.Any(f => f == token.Fact));
            }
            else
            {
                removedCount = RemoveFromGroups(a => a.Match.NamedFacts.Values.Any(f => f == factOrToken));
            }
            if (removedCount > 0 && EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[AGENDA] Cancelled {removedCount} pending activations.");
            }
            return removedCount;
        }

        /// <summary>
        /// Removes pending activations for the specified rule and match.
        /// </summary>
        /// <param name="ruleName">The rule whose activation should be removed.</param>
        /// <param name="match">The match that was retracted.</param>
        /// <returns>The number of activations removed from the agenda.</returns>
        public int RemoveByRuleAndMatch(string ruleName, Token match, string? agendaGroupName = null)
        {
            if (agendaGroupName != null) agendaGroupName = ResolveAgendaGroupName(agendaGroupName);
            string tupleKey = GenerateTupleKey(ruleName, match);
            int removedCount = RemoveFromGroups(activation =>
                activation.State == Activation.ActivationStateEnum.Pending &&
                activation.RuleName == ruleName &&
                (agendaGroupName == null || activation.AgendaGroupName == agendaGroupName) &&
                GenerateTupleKey(activation.RuleName, activation.Match) == tupleKey);

            if (removedCount > 0 && EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[AGENDA] Cancelled {removedCount} pending activations for rule '{ruleName}'.");
            }
            return removedCount;
        }

        /// <summary>
        /// Removes pending activations for the specified rule that contain the specified fact instance.
        /// </summary>
        /// <param name="ruleName">The rule whose activations should be removed.</param>
        /// <param name="fact">The fact instance associated with the activations.</param>
        /// <returns>The number of activations removed from the agenda.</returns>
        public int RemoveByRuleAndFact(string ruleName, object fact, string? agendaGroupName = null)
        {
            if (agendaGroupName != null) agendaGroupName = ResolveAgendaGroupName(agendaGroupName);
            int removedCount = RemoveFromGroups(activation =>
                activation.State == Activation.ActivationStateEnum.Pending &&
                activation.RuleName == ruleName &&
                (agendaGroupName == null || activation.AgendaGroupName == agendaGroupName) &&
                activation.Match.NamedFacts.Values.Any(value => ReferenceEquals(value, fact)));

            if (removedCount > 0 && EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[AGENDA] Cancelled {removedCount} pending activations for rule '{ruleName}'.");
            }
            return removedCount;
        }

        /// <summary>
        /// Clears fired-revision markers
        /// all detected and removed by group name.
        /// </summary>
        /// <param name="ruleName">The rule associated with the match.</param>
        /// <param name="match">The match whose fired marker should be cleared.</param>
        public void ForgetActivation(string ruleName, Token match, string? agendaGroupName = null)
        {
            if (agendaGroupName != null) agendaGroupName = ResolveAgendaGroupName(agendaGroupName);
            string keyPrefix = $"{GenerateTupleKey(ruleName, match)}|revision:";
            if (agendaGroupName == null)
            {
                _firedActivationsRegistry.RemoveWhere(key =>
                    key.StartsWith(keyPrefix, StringComparison.Ordinal) ||
                    key.StartsWith($"{GenerateTupleKey(ruleName, match)}|group:", StringComparison.Ordinal));
            }
            else if (agendaGroupName == MainAgendaGroup)
            {
                _firedActivationsRegistry.RemoveWhere(key => key.StartsWith(keyPrefix, StringComparison.Ordinal));
            }
            else
            {
                string groupPrefix = $"{GenerateTupleKey(ruleName, match)}|group:{agendaGroupName}|revision:";
                _firedActivationsRegistry.RemoveWhere(key => key.StartsWith(groupPrefix, StringComparison.Ordinal));
            }
        }

        /// <summary>
        /// Advances the revision used to distinguish activations after a fact update. This method is called when a fact
        /// is updated in the working memory, indicating that any previous activations associated with the old state of
        /// the fact should be considered outdated. By incrementing the revision number for the fact, it ensures that
        /// future activations will be treated as new and can be fired again, even if they were previously executed with
        /// an older revision of the fact.
        /// </summary>
        /// <param name="fact">The fact whose revision should be advanced.</param>
        public void AdvanceFactRevision(object fact)
        {
            if (fact == null) return;
            _factRevisions.TryGetValue(fact, out long currentRevision);
            _factRevisions[fact] = currentRevision + 1;
        }

        /// <summary>
        /// Gets the current revision for a fact instance, returning zero when it has not been advanced.
        /// </summary>
        public long GetFactRevision(object fact)
        {
            if (fact == null) return 0;
            return _factRevisions.TryGetValue(fact, out long revision) ? revision : 0;
        }

        /// <summary>
        /// Sets the revision for a fact instance when a logical fact is replaced by a detached snapshot.
        /// </summary>
        public void SetFactRevision(object fact, long revision)
        {
            if (fact == null) return;
            if (revision < 0) throw new ArgumentOutOfRangeException(nameof(revision));
            _factRevisions[fact] = revision;
        }

        /// <summary>
        /// Releases revision state after a fact leaves working memory. This method is called when a fact is retracted from
        /// the working memory, indicating that any revision tracking associated with that fact is no longer needed. By
        /// removing the fact from the revision tracking dictionary, it ensures that future activations will not be
        /// influenced by any previous revisions of the fact, allowing for a clean slate if the fact is later reintroduced
        /// or replaced.
        /// </summary>
        /// <param name="fact">The fact whose revision state should be released.</param>
        public void ReleaseFactRevision(object fact)
        {
            if (fact != null) _factRevisions.Remove(fact);
        }

        /// <summary>
        /// Fires all pending activations in the agenda, executing their associated actions in order of descending 
        /// salience (priority). The method continues to process activations until there are no more pending 
        /// activations left in the agenda.
        /// </summary>
        public void FireAll()
        {
            string groupName;
            do
            {
                groupName = FocusedAgendaGroup;
                bool groupDrained = FireGroupActivations(groupName, honorFocus: true);
                if (!groupDrained) return;
            }
            while (!string.Equals(FocusedAgendaGroup, groupName, StringComparison.Ordinal) ||
                HasActivationsInGroup(groupName) ||
                PopAgendaGroupFocus(AgendaFocusStackChangeReason.GroupAutomaticallyPopped));
        }

        /// <summary>
        /// Fires pending activations from only the specified group without changing the focus stack.
        /// </summary>
        public void FireGroup(string groupName)
        {
            groupName = ResolveAgendaGroupName(groupName);
            RecordActivity(groupName, "FireGroupRequested");
            FireGroupActivations(groupName, honorFocus: false);
        }

        /// <summary>
        /// Fires pending activations in the specified group while coordinating with the group's readiness policy.
        /// When focus is honored, firing pauses if another group becomes focused.
        /// </summary>
        /// <param name="groupName">The agenda group whose activations should be fired.</param>
        /// <param name="honorFocus">Whether firing should stop when this group loses focus.</param>
        /// <returns>False if a readiness strategy pauses the group; otherwise true.</returns>
        private bool FireGroupActivations(string groupName, bool honorFocus)
        {
            AgendaGroup group = _groups[groupName];
            return group.Drain(activation =>
            {
                string keyFacts = GenerateActivationKey(activation);
                if (_firedActivationsRegistry.Contains(keyFacts))
                {
                    if (EnableConsoleTraceLogging)
                    {
                        Console.WriteLine($"[AGENDA] Skipping activation of rule '{activation.RuleName}' with facts [{keyFacts}] as it has already been fired.");
                    }
                    activation.State = Activation.ActivationStateEnum.Cancelled;
                    RecordActivity(groupName, "DuplicateActivationSkipped", activation.RuleName);
                    return false;
                }
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[AGENDA] Firing activation of rule '{activation.RuleName}' in group '{groupName}' with facts [{keyFacts}] and salience {activation.Salience}.");
                }
                activation.State = Activation.ActivationStateEnum.Fired;
                _firedActivationsRegistry.Add(keyFacts);
                FireActivation(activation);
                return true;
            }, () => !honorFocus || string.Equals(FocusedAgendaGroup, groupName, StringComparison.Ordinal));
        }

        /// <summary>
        /// Fire the given activation collecting statistics along the way.
        /// </summary>
        /// <param name="activation">The activation to fire</param>
        private void FireActivation(Activation activation)
        {
            AgendaGroupActivityRecord activity = _groups[activation.AgendaGroupName].Execute(activation);
            ActivationFired?.Invoke(activity);
        }

        /// <summary>
        /// Cancels any activations associated with the given fact.  Any activation that has a state of Pending
        /// is changed to Cancelled if the given fact is associated with it.
        /// </summary>
        /// <param name="retractedFact">Activations associated with this fact are cancelled.</param>
        public void CancelActivationsByFact(object retractedFact)
        {
            if (retractedFact == null) return;

            foreach (var activation in Activations)
            {
                // Only care about activations that haven't fired yet
                if (activation.State == Activation.ActivationStateEnum.Pending)
                {
                    // Inspect the Token's wrapped collection of domain facts.
                    // If this activation contains a reference to the fact being deleted, kill it!
                    if (activation.Match.NamedFacts.Values.Any(f => ReferenceEquals(f, retractedFact) ||
                        f.Equals(retractedFact)))
                    {
                        activation.State = Activation.ActivationStateEnum.Cancelled;
                        if (EnableConsoleTraceLogging)
                        {
                            Console.WriteLine($"[TM_RETRACT] Automatically cancelled pending activation for rule '{activation.RuleName}' due to fact retraction.");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Removes all pending activations from the agenda that are associated with the specified rule name.
        /// </summary>
        /// <param name="ruleName">The name of the rule whose associated activations should be removed.</param>
        /// <returns>True if any activations were removed; otherwise, false.</returns>
        public bool RemoveActivationsByRule(string ruleName)
        {
            return RemoveFromGroups(a => a.RuleName == ruleName) > 0;
        }

        /// <summary>
        /// Generates a key from rule, match identity, and the current revisions of its facts.
        /// </summary>
        /// <param name="activation">The activation for which to generate a key.</param>
        /// <returns>A unique key representing the activation.</returns>
        public string GenerateActivationKey(Activation activation)
        {
            // Build a textual representation for each named fact:
            // - If the fact is a Fact, use its Id.
            // - If the fact is a Token, use the token's ToString().
            // - If the fact is an enumerable, join its element representations.
            // - Otherwise fall back to the fact's ToString() (or "null").
            
            return GenerateActivationKey(activation.RuleName, activation.Match, activation.AgendaGroupName);
        }

        /// <summary>
        /// Builds a deduplication key using stable identities for reference-type facts. 
        /// </summary>
        /// <param name="ruleName">The name of the rule.</param>
        /// <param name="match">The token containing named facts.</param>
        /// <returns>A unique key representing the activation.</returns>
        private string GenerateActivationKey(string ruleName, Token match, string agendaGroupName)
        {
            var builder = new StringBuilder();
            AppendTupleKey(builder, ruleName, match);
            if (agendaGroupName != MainAgendaGroup)
            {
                builder.Append("|group:").Append(agendaGroupName);
            }
            builder.Append("|revision:");
            AppendSortedNamedFacts(builder, match.NamedFacts, AppendRevisionKey);
            return builder.ToString();
        }

        /// <summary>
        /// Generates a stable tuple key for an activation based on the rule name and the named facts in the match token.
        /// </summary>
        /// <param name="ruleName">The name of the rule.</param>
        /// <param name="match">The token containing named facts.</param>
        /// <returns>A unique key representing the activation.</returns>
        private string GenerateTupleKey(string ruleName, Token match)
        {
            var builder = new StringBuilder();
            AppendTupleKey(builder, ruleName, match);
            return builder.ToString();
        }

        /// <summary>
        /// Appends the stable tuple-key representation (rule name and sorted named facts) to the supplied builder.
        /// </summary>
        /// <param name="builder">The builder to append to.</param>
        /// <param name="ruleName">The name of the rule.</param>
        /// <param name="match">The token containing named facts.</param>
        private void AppendTupleKey(StringBuilder builder, string ruleName, Token match)
        {
            builder.Append(ruleName).Append('_');
            AppendSortedNamedFacts(builder, match.NamedFacts, AppendValue);
        }

        /// <summary>
        /// Appends a comma-separated, key-sorted "name=value" representation of the supplied named facts using the
        /// given value-formatting delegate, avoiding the intermediate allocations of LINQ OrderBy/Select/Join.
        /// </summary>
        /// <param name="builder">The builder to append to.</param>
        /// <param name="namedFacts">The named facts to format.</param>
        /// <param name="appendValue">A delegate that appends the formatted representation of a fact value.</param>
        private static void AppendSortedNamedFacts(
            StringBuilder builder,
            IEnumerable<KeyValuePair<string, object>> namedFacts,
            Action<StringBuilder, object?> appendValue)
        {
            KeyValuePair<string, object>[] sorted = namedFacts as KeyValuePair<string, object>[] ?? namedFacts.ToArray();
            Array.Sort(sorted, (a, b) => string.CompareOrdinal(a.Key, b.Key));
            for (int i = 0; i < sorted.Length; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append(sorted[i].Key).Append('=');
                appendValue(builder, sorted[i].Value);
            }
        }

        /// <summary>
        /// Appends the tuple-key representation of a single fact value (a Token, IFact, enumerable, value type, or
        /// reference type) to the supplied builder.
        /// </summary>
        /// <param name="builder">The builder to append to.</param>
        /// <param name="value">The value to format.</param>
        private void AppendValue(StringBuilder builder, object? value)
        {
            if (value == null)
            {
                builder.Append("null");
                return;
            }
            if (value is Token token)
            {
                AppendSortedNamedFacts(builder, token.NamedFacts, AppendValue);
                return;
            }
            if (value is IFact fact)
            {
                builder.Append(value.GetType().FullName).Append("#fact:").Append(fact.Id);
                return;
            }
            if (value is System.Collections.IEnumerable enumerable && value is not string)
            {
                builder.Append('[');
                bool first = true;
                foreach (var item in enumerable)
                {
                    if (!first) builder.Append(';');
                    first = false;
                    AppendValue(builder, item);
                }
                builder.Append(']');
                return;
            }
            if (value is string || value.GetType().IsValueType)
            {
                string formatted = value is IFormattable formattable
                    ? formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty
                    : value.ToString() ?? string.Empty;
                builder.Append(value.GetType().FullName).Append(':').Append(formatted);
                return;
            }

            var identity = _objectIdentities.GetValue(value,
                _ => new ActivationIdentity(Interlocked.Increment(ref _nextObjectIdentity)));
            builder.Append(value.GetType().FullName).Append("#ref:").Append(identity.Value);
        }

        /// <summary>
        /// Gets a stable revision key for a given value, which can be a fact, token, enumerable, or reference type.
        /// This key is used to track the revision state of facts in the agenda, ensuring that activations are only
        /// fired for the current revision of each fact. For reference types, a unique identity is generated and
        /// stored in a ConditionalWeakTable to maintain stability across activations.
        /// </summary>
        /// <param name="value">The value for which to get the revision key.</param>
        /// <returns>A stable revision key representing the current revision of the value.</returns>
        private string GetRevisionKey(object? value)
        {
            var builder = new StringBuilder();
            AppendRevisionKey(builder, value);
            return builder.ToString();
        }

        /// <summary>
        /// Appends a stable revision key for a given value (a fact, token, enumerable, or reference type) to the
        /// supplied builder, avoiding the intermediate allocations of LINQ OrderBy/Select/Join.
        /// </summary>
        /// <param name="builder">The builder to append to.</param>
        /// <param name="value">The value for which to append the revision key.</param>
        private void AppendRevisionKey(StringBuilder builder, object? value)
        {
            if (value == null || value is string || value.GetType().IsValueType)
            {
                builder.Append('0');
                return;
            }
            if (value is Token token)
            {
                AppendSortedNamedFacts(builder, token.NamedFacts, AppendRevisionKey);
                return;
            }
            if (value is System.Collections.IEnumerable enumerable)
            {
                builder.Append('[');
                bool first = true;
                foreach (var item in enumerable)
                {
                    if (!first) builder.Append(';');
                    first = false;
                    AppendRevisionKey(builder, item);
                }
                builder.Append(']');
                return;
            }

            if (_factRevisions.TryGetValue(value, out long revision))
            {
                builder.Append(revision);
            }
            else
            {
                builder.Append('0');
            }
        }

        /// <summary>
        /// Records the activity of group focus
        /// </summary>
        /// <param name="groupName">The name of the group to record</param>
        /// <param name="activity">The activity string</param>
        private void RecordGroupFocus(string groupName, string activity)
        {
            _groups[groupName].RecordFocus(activity);
        }

        /// <summary>
        /// Take a snapshot of the current agenda-group focus stack for change notification. This method creates a read-only
        /// copy of the current focus stack, allowing subscribers to receive a snapshot of the stack's state before any 
        /// changes occur. This is useful for tracking focus changes and understanding the context in which the focus stack
        /// was modified.
        /// </summary>
        /// <returns>A read-only list representing the current focus stack.</returns>
        private IReadOnlyList<string> CaptureFocusStack() => Array.AsReadOnly(_agendaGroupFocusStack.ToArray());

        /// <summary>
        /// Invokes the FocusStackChanged event to notify subscribers that the agenda-group focus stack has changed. This
        /// method is called whenever a group is focused or popped from the stack, providing subscribers with the previous
        /// state of the stack and the reason for the change.
        /// </summary>
        /// <param name="previousStack">The previous state of the focus stack.</param>
        /// <param name="reason">The reason for the focus stack change.</param>
        private void NotifyFocusStackChanged(
            IReadOnlyList<string> previousStack,
            AgendaFocusStackChangeReason reason)
        {
            FocusStackChanged?.Invoke(this, new AgendaFocusStackChangedEventArgs(
                DateTimeOffset.UtcNow,
                previousStack,
                _agendaGroupFocusStack,
                reason));
        }

        /// <summary>
        /// Create a new agenda group with the specified name and configure its properties. This method initializes a new instance
        /// of the AgendaGroup class, sets its properties for statistics collection and activity logging, and subscribes to its
        /// StatisticsUpdated event to propagate updates to the parent agenda. The created group is then returned for further use
        /// or registration.
        /// </summary>
        /// <param name="groupName">The name of the agenda group to create.</param>
        /// <returns>The created AgendaGroup instance.</returns>
        private AgendaGroup CreateAgendaGroup(string groupName)
        {
            var group = new AgendaGroup(groupName);
            group.CollectStatistics = _collectStatistics;
            group.RecordActivityLog = _recordGroupActivityLog;
            group.StatisticsUpdated += statistics => GroupStatisticsUpdated?.Invoke(statistics);
            return group;
        }

        /// <summary>
        /// Records an activity entry in the specified group's activity log.
        /// </summary>
        /// <param name="groupName">The name of the agenda group.</param>
        /// <param name="activity">The activity description.</param>
        /// <param name="ruleName">The rule associated with the activity, if any.</param>
        /// <param name="duration">The elapsed time associated with the activity, if any.</param>
        /// <param name="timestamp">The activity timestamp, or the current time when omitted.</param>
        private void RecordActivity(
            string groupName,
            string activity,
            string? ruleName = null,
            TimeSpan? duration = null,
            DateTimeOffset? timestamp = null)
        {
            _groups[groupName].RecordActivity(activity, ruleName, duration, timestamp);
        }

        /// <summary>
        /// Returns a formatted timestamp string given a DateTimeOffset
        /// </summary>
        /// <param name="timestamp">The DateTimeOffset timestamp</param>
        /// <returns>The new timestamp format</returns>
        private static string FormatTimestamp(DateTimeOffset? timestamp)
        {
            return timestamp?.ToString("yyyy-MM-dd HH:mm:ss.fff 'UTC'", CultureInfo.InvariantCulture) ?? "never";
        }

        /// <summary>
        /// Readys the specified agenda group name for use.
        /// </summary>
        /// <param name="groupName">The agenda group name to normalize.</param>
        /// <returns>The trimmed agenda group name.</returns>
        /// <exception cref="ArgumentException">Thrown when groupName is null or consists only of white-space characters.</exception>
        private static string NormalizeAgendaGroupName(string groupName)
        {
            if (string.IsNullOrWhiteSpace(groupName))
            {
                throw new ArgumentException("An agenda group name cannot be null or whitespace.", nameof(groupName));
            }
            return groupName.Trim();
        }

        /// <summary>
        /// Removes activations matching the predicate from every registered group.
        /// </summary>
        /// <param name="predicate">The condition an activation must satisfy to be removed.</param>
        /// <returns>The total number of activations removed.</returns>
        private int RemoveFromGroups(Predicate<Activation> predicate)
        {
            return _groups.Values.Sum(group => group.RemoveActivations(predicate));
        }

        /// <summary>
        /// The ActivationIdentity record is used to assign a unique identity to reference-type objects for the purpose
        /// of generating stable activation keys. Each time a new reference type is encountered, it is assigned a unique
        /// long value that can be used to identify it in the activation key generation process. This ensures that even
        /// if the same object instance is used in multiple activations, it can be uniquely identified and tracked.
        /// </summary>
        /// <param name="Value">The value of the unique identity.</param>
        private sealed record ActivationIdentity(long Value);
    }
}
