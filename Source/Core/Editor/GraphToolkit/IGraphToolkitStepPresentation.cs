namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>
    /// Supplies a Step type's presentation in the experimental Graph Toolkit process editor.
    /// </summary>
    /// <remarks>Implement in an Editor assembly restricted to Unity 6.6 or newer.</remarks>
    public interface IGraphToolkitStepPresentation
    {
        /// <summary>The same Step type identifier used by the process model and the classic editor.</summary>
        string StepType { get; }

        /// <summary>A label that identifies this kind of Step on the graph.</summary>
        string Label { get; }

        /// <summary>Whether the standard entity factory can create this type from the Graph Toolkit Steps menu.</summary>
        bool AllowsCreation { get; }

        /// <summary>Whether the targets of existing transitions can be changed in Graph Toolkit.</summary>
        bool AllowsConnectionEditing { get; }

        /// <summary>Returns a port label or null to use the condition name.</summary>
        string GetTransitionLabel(ITransition transition);
    }
}
