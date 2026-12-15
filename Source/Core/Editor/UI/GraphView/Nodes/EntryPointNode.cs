using UnityEditor.Experimental.GraphView;
using UnityEngine;

namespace VRBuilder.Core.Editor.UI.GraphView.Nodes
{
    /// <summary>
    /// Entry point node in a graph view editor.
    /// </summary>
    public class EntryPointNode : ProcessGraphNode
    {
        public EntryPointNode() : base()
        {
            title = "Start";
            IsEntryPoint = true;
            style.minWidth = MinimumStepWidth;

            capabilities = Capabilities.Selectable;

            titleButtonContainer.Clear();

            AddTransitionPort(false);
        }

        /// <inheritdoc/>
        public override IStep[] Outputs => new[] { GlobalEditorHandler.GetCurrentChapter().Data.FirstStep };

        /// <inheritdoc/>
        public override IStep EntryPoint => null;

        /// <summary>Excludes the Start node from GraphView rectangle selection.</summary>
        public override bool Overlaps(Rect rectangle) => false;

        /// <inheritdoc/>
        public override Vector2 Position
        {
            get => GetPosition().position;
            set => SetPosition(new Rect(value, defaultNodeSize));
        }

        /// <inheritdoc/>
        public override string Name { get => title; set => title = value; }

        public override void OnSelected()
        {
            base.OnSelected();

            GlobalEditorHandler.ChangeCurrentStep(null);
        }

        /// <inheritdoc/>
        public override void AddToChapter(IChapter chapter)
        {
        }

        /// <inheritdoc/>
        public override void Refresh()
        {
            base.Refresh();
        }

        /// <inheritdoc/>
        public override void RemoveFromChapter(IChapter chapter)
        {
        }

        /// <inheritdoc/>
        public override void SetOutput(int index, IStep output)
        {
            GlobalEditorHandler.GetCurrentChapter().Data.FirstStep = output;
        }

        /// <inheritdoc/>
        protected override void RemovePortWithUndo(Port port)
        {
        }
    }
}
