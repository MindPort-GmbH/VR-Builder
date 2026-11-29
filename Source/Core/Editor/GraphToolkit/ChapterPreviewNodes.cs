using System;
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

        public ChapterStepNode()
        {
        }

        internal ChapterStepNode(IStep step)
        {
            stepId = step.Id.ToString("N");
            stepName = step.Data.Name;
            description = step.Data.Description;
            transitionNames = step.Data.Transitions.Data.Transitions.Select(transition => transition.Data.Name).ToArray();
        }

        internal string StepId => stepId;

        internal static string TransitionPort(int index) => $"transition-{index}";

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
                context.AddOutputPort(TransitionPort(index)).WithDisplayName(label).WithCapacity(PortCapacity.Single).Build();
            }
        }
    }
}
