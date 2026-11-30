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

        public override void OnEnable()
        {
            ChapterCanvasMenu.DisableNativeCopy(this);
            ChapterCanvasMenu.SetDeletable(this, false);
        }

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
            base.OnEnable();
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
        private const string NameOption = "step-name";
        [SerializeField] private string stepId;
        [SerializeField] private string stepName;
        [SerializeField] private string description;
        [SerializeField] private string stepLabel;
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
            IGraphToolkitStepPresentation presentation = StepPresentations.For(step);
            stepLabel = StepPresentations.LabelFor(step, presentation);
            transitionNames = GetTransitionNames(transitions, presentation);
            transitionIds = GetTransitionIds(transitions);
            sourceTargetIds = GetTargetIds(transitions);
        }

        internal string StepId => stepId;

        internal string SourceName => stepName;
        internal int SourceTransitionCount => sourceTargetIds.Length;

        internal string DraftName =>
            GetNodeOptionByName(NameOption)?.TryGetValue(out string name) == true ? name : stepName;

        internal void RebaseSourceName(string name)
        {
            string draft = DraftName ?? string.Empty;
            if (draft == (stepName ?? string.Empty) && draft != (name ?? string.Empty))
            {
                GetNodeOptionByName(NameOption)?.TrySetValue(name ?? string.Empty);
            }

            stepName = name;
            Title = DraftName;
        }

        internal void SetEditedName(string name)
        {
            stepName = name;
            GetNodeOptionByName(NameOption)?.TrySetValue(name ?? string.Empty);
            Title = name;
        }

        internal bool MatchesTransitions(IList<ITransition> transitions)
        {
            return sourceTargetIds.Length == transitions.Count &&
                transitionIds.SequenceEqual(transitions.Select(transition => transition.Id.ToString("N")));
        }

        internal Guid GetSourceTarget(int index) => Guid.ParseExact(sourceTargetIds[index], "N");

        internal void RefreshPresentation(IStep step)
        {
            RebaseSourceName(step.Data.Name);
            description = step.Data.Description;
            Tooltip = description;
            IGraphToolkitStepPresentation presentation = StepPresentations.For(step);
            stepLabel = StepPresentations.LabelFor(step, presentation);
            Subtitle = stepLabel;

            IList<ITransition> transitions = step.Data.Transitions.Data.Transitions;
            string[] names = GetTransitionNames(transitions, presentation);
            string[] ids = GetTransitionIds(transitions);
            string[] targets = GetTargetIds(transitions);
            if (transitionIds.SequenceEqual(ids) && sourceTargetIds.SequenceEqual(targets))
            {
                if (!transitionNames.SequenceEqual(names))
                {
                    transitionNames = names;
                    DefineNode();
                }
                return;
            }

            ChapterPreviewGraph graph = (ChapterPreviewGraph)Graph;
            Dictionary<string, IPort> drafts = new Dictionary<string, IPort>();
            for (int index = 0; index < transitionIds.Length; index++)
            {
                IPort output = GetOutputPort(index);
                IPort connected = output.FirstConnectedPort;
                if (connected?.ID != FindInput(sourceTargetIds[index])?.ID)
                {
                    drafts.Add(transitionIds[index], connected);
                }
                if (connected != null)
                {
                    graph.Disconnect(output, connected);
                }
            }

            transitionIds = ids;
            sourceTargetIds = targets;
            transitionNames = names;
            DefineNode();

            for (int index = 0; index < ids.Length; index++)
            {
                IPort input = drafts.TryGetValue(ids[index], out IPort draft) ? draft : FindInput(targets[index]);
                if (input != null)
                {
                    graph.Connect(GetOutputPort(index), input);
                }
            }

            IPort FindInput(string target) => graph.FindStepNode(Guid.ParseExact(target, "N"))?.GetInputPort(0);
        }

        private static string[] GetTransitionNames(IEnumerable<ITransition> transitions, IGraphToolkitStepPresentation presentation)
        {
            return transitions.Select(transition => presentation?.GetTransitionLabel(transition) ?? transition.Data.Name).ToArray();
        }

        private static string[] GetTransitionIds(IEnumerable<ITransition> transitions) =>
            transitions.Select(transition => transition.Id.ToString("N")).ToArray();

        private static string[] GetTargetIds(IEnumerable<ITransition> transitions) =>
            transitions.Select(transition => transition.Data.TargetStepReference.Id.ToString("N")).ToArray();

        internal void SetSourceTarget(int index, Guid targetId)
        {
            sourceTargetIds[index] = targetId.ToString("N");
        }

        public override void OnEnable()
        {
            base.OnEnable();
            ChapterCanvasMenu.EnableRename(this);
            Title = DraftName;
            Tooltip = description;
            Subtitle = stepLabel;
        }

        protected override void OnDefineOptions(IOptionDefinitionContext context)
        {
            context.AddOption<string>(NameOption).WithDisplayName("Step name")
                .WithDefaultValue(stepName ?? string.Empty).Delayed().ShowInInspectorOnly().Build();
        }

        protected override void OnDefinePorts(IPortDefinitionContext context)
        {
            Title = DraftName;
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
