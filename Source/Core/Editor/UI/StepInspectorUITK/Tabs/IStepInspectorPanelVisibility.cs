namespace VRBuilder.Core.Editor.UI.StepInspectorUITK.Tabs
{
    /// <summary>
    /// Optional policy for step node instantiators that hide inspector panel content.
    /// </summary>
    public interface IStepInspectorPanelVisibility
    {
        /// <summary>
        /// Returns whether the panel identified by a <see cref="PanelIds"/> value should render its content.
        /// </summary>
        bool IsPanelVisible(string panelId);
    }
}
