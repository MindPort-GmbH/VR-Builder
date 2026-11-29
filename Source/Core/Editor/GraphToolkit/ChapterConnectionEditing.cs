using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEngine;
using VRBuilder.Core.Editor.UndoRedo;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Applies the chapter entry and connections of existing standard Steps without changing transition order or conditions.
    /// </summary>
    internal static class ChapterConnectionEditing
    {
        private sealed class Connection
        {
            internal IStep Source;
            internal ITransition Transition;
            internal int PortIndex;
            internal IStep PreviousTarget;
            internal Guid PreviousId;
            internal IStep NextTarget;

            internal Guid NextId => NextTarget?.Id ?? Guid.Empty;
        }

        internal static IRevertableCommand CreateCommand(ChapterPreviewGraph graph, IChapter chapter, out string message)
        {
            if (!graph.TryBindOriginalNodes(chapter, out ChapterStartNode entry, out Dictionary<IStep, ChapterStepNode> nodes, out message))
            {
                return null;
            }

            Dictionary<Hash128, IStep> inputs = IndexInputs(nodes);
            HashSet<Guid> stepIds = nodes.Keys.Select(step => step.Id).ToHashSet();
            List<Connection> changes = new List<Connection>();
            if (!CollectConnection(changes, entry.GetOutputPort(0), inputs, stepIds, entry.SourceTargetId, new Connection
            {
                PreviousTarget = chapter.Data.FirstStep,
                PreviousId = chapter.Data.FirstStep?.Id ?? Guid.Empty
            }, out message))
            {
                return null;
            }

            foreach (KeyValuePair<IStep, ChapterStepNode> pair in nodes)
            {
                IStep source = pair.Key;
                ChapterStepNode node = pair.Value;
                IList<ITransition> transitions = source.Data.Transitions.Data.Transitions;
                if (!node.MatchesTransitions(transitions) || node.OutputPortCount != transitions.Count)
                {
                    message = "A Step's transitions changed outside this graph. Reopen the active chapter.";
                    return null;
                }

                for (int index = 0; index < transitions.Count; index++)
                {
                    ITransition transition = transitions[index];
                    var reference = transition.Data.TargetStepReference;
                    if (!CollectConnection(changes, node.GetOutputPort(index), inputs, stepIds, node.GetSourceTarget(index), new Connection
                    {
                        Source = source,
                        Transition = transition,
                        PortIndex = index,
                        PreviousTarget = reference.Entity,
                        PreviousId = reference.Id
                    }, out message))
                    {
                        return null;
                    }
                }
            }

            if (changes.Count == 0)
            {
                message = "There are no connection changes to apply.";
                return null;
            }

            return new ProcessCommand(() => ApplyConnections(false), () => ApplyConnections(true));

            void ApplyConnections(bool undo)
            {
                foreach (Connection change in changes)
                {
                    IStep target = undo ? change.PreviousTarget : change.NextTarget;
                    Guid id = undo ? change.PreviousId : change.NextId;
                    if (change.Transition == null)
                    {
                        chapter.Data.FirstStep = target;
                    }
                    else if (target != null)
                    {
                        change.Transition.Data.TargetStepReference.Set(target);
                    }
                    else
                    {
                        change.Transition.Data.TargetStepReference.Set(id);
                    }
                }

                RebaseGraph(graph, chapter, changes, undo);
            }
        }

        private static Dictionary<Hash128, IStep> IndexInputs(Dictionary<IStep, ChapterStepNode> nodes)
        {
            return nodes.ToDictionary(pair => pair.Value.GetInputPort(0).ID, pair => pair.Key);
        }

        private static bool CollectConnection(List<Connection> changes, IPort output, Dictionary<Hash128, IStep> inputs,
            HashSet<Guid> stepIds, Guid sourceTarget, Connection connection, out string message)
        {
            if (connection.PreviousId != sourceTarget)
            {
                message = "A connection changed outside this graph. Reopen the active chapter.";
                return false;
            }

            IPort input = output.FirstConnectedPort;
            IStep target = null;
            if (input != null && !inputs.TryGetValue(input.ID, out target))
            {
                message = "Connect the port directly to an existing Step in this chapter.";
                return false;
            }

            message = null;
            connection.NextTarget = target;
            if (connection.NextId == connection.PreviousId)
            {
                return true;
            }

            if (connection.PreviousId != Guid.Empty && !stepIds.Contains(connection.PreviousId))
            {
                if (target == null)
                {
                    return true;
                }

                message = "This port refers to a Step outside the current chapter. Edit it in the classic Process Editor.";
                return false;
            }

            string stepType = connection.Source?.StepMetadata.StepType;
            if (!string.IsNullOrEmpty(stepType) && stepType != "default")
            {
                message = "Only standard Step connections and the chapter entry can be applied here. Use the classic Process Editor for special Steps.";
                return false;
            }

            changes.Add(connection);
            return true;
        }

        private static void RebaseGraph(ChapterPreviewGraph graph, IChapter chapter, List<Connection> changes, bool undo)
        {
            if (!graph.TryBindOriginalNodes(chapter, out ChapterStartNode entry, out Dictionary<IStep, ChapterStepNode> nodes, out _))
            {
                return;
            }

            Dictionary<Hash128, IStep> inputs = IndexInputs(nodes);
            Dictionary<Guid, ChapterStepNode> nodesById = nodes.ToDictionary(pair => pair.Key.Id, pair => pair.Value);
            foreach (Connection change in changes)
            {
                Guid from = undo ? change.NextId : change.PreviousId;
                Guid to = undo ? change.PreviousId : change.NextId;
                IPort output;
                if (change.Transition == null)
                {
                    entry.SetSourceTarget(to);
                    output = entry.GetOutputPort(0);
                }
                else
                {
                    ChapterStepNode node = nodes[change.Source];
                    IList<ITransition> transitions = change.Source.Data.Transitions.Data.Transitions;
                    if (!node.MatchesTransitions(transitions) || change.PortIndex >= transitions.Count || transitions[change.PortIndex] != change.Transition)
                    {
                        continue;
                    }

                    node.SetSourceTarget(change.PortIndex, to);
                    output = node.GetOutputPort(change.PortIndex);
                }

                IPort connected = output.FirstConnectedPort;
                if (connected != null && !inputs.ContainsKey(connected.ID))
                {
                    continue;
                }

                Guid displayed = connected == null ? Guid.Empty : inputs[connected.ID].Id;
                if (displayed != from)
                {
                    continue;
                }

                if (connected != null)
                {
                    graph.Disconnect(output, connected);
                }

                if (nodesById.TryGetValue(to, out ChapterStepNode targetNode))
                {
                    graph.Connect(output, targetNode.GetInputPort(0));
                }
            }
        }
    }
}
