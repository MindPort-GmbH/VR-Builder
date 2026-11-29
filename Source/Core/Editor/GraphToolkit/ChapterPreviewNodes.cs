using System;
using System.Collections.Generic;
using System.Linq;
using Unity.GraphToolkit.Editor;
using UnityEngine;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    [Serializable]
    internal abstract class ChapterLayoutNode : Node
    {
        [SerializeField] private Vector2 sourcePosition;

        internal Vector2 SourcePosition => sourcePosition;

        internal void SetSourcePosition(Vector2 position)
        {
            sourcePosition = position;
            Position = position;
        }

        internal void RebaseSourcePosition(Vector2 position)
        {
            if (Position == sourcePosition)
            {
                Position = position;
            }

            sourcePosition = position;
        }
    }

    [Serializable]
    internal sealed class ChapterStartNode : ChapterLayoutNode
    {
        [SerializeField] private string sourceTargetId;

        internal Guid SourceTargetId => Guid.TryParseExact(sourceTargetId, "N", out Guid id) ? id : Guid.Empty;

        internal void SetSourceTarget(Guid targetId)
        {
            sourceTargetId = targetId.ToString("N");
        }

        public override void OnEnable()
        {
            Title = "Start";
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddOutputPort("Start").WithCapacity(PortCapacity.Single).Build();
        }
    }

    [Serializable]
    internal sealed class ChapterStepNode : ChapterLayoutNode
    {
        [SerializeField] private string stepId;
        [SerializeField] private string stepName;
        [SerializeField] private string description;
        [SerializeField] private string[] transitionNames = Array.Empty<string>();
        [SerializeField] private string[] transitionIds = Array.Empty<string>();
        [SerializeField] private string[] sourceTargetIds = Array.Empty<string>();

        public ChapterStepNode()
        {
        }

        internal ChapterStepNode(IStep step)
        {
            stepId = step.Id.ToString("N");
            stepName = step.Data.Name;
            description = step.Data.Description;
            var transitions = step.Data.Transitions.Data.Transitions;
            transitionNames = transitions.Select(transition => transition.Data.Name).ToArray();
            transitionIds = transitions.Select(transition => transition.Id.ToString("N")).ToArray();
            sourceTargetIds = transitions.Select(transition => transition.Data.TargetStepReference.Id.ToString("N")).ToArray();
        }

        internal string StepId => stepId;

        internal bool MatchesTransitions(IList<ITransition> transitions)
        {
            return sourceTargetIds.Length == transitions.Count &&
                transitionIds.SequenceEqual(transitions.Select(transition => transition.Id.ToString("N")));
        }

        internal Guid GetSourceTarget(int index) => Guid.ParseExact(sourceTargetIds[index], "N");

        internal void SetSourceTarget(int index, Guid targetId)
        {
            sourceTargetIds[index] = targetId.ToString("N");
        }

        public override void OnEnable()
        {
            Title = stepName;
            Tooltip = description;
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            context.AddInputPort("In").WithCapacity(PortCapacity.Multi).Build();

            for (int index = 0; index < transitionNames.Length; index++)
            {
                string label = string.IsNullOrEmpty(transitionNames[index])
                    ? $"Transition {index + 1}"
                    : $"{index + 1}. {transitionNames[index]}";
                string port = index < transitionIds.Length ? $"transition-{transitionIds[index]}" : $"legacy-transition-{index}";
                context.AddOutputPort(port).WithDisplayName(label).WithCapacity(PortCapacity.Single).Build();
            }
        }
    }
}
