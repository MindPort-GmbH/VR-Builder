// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Editor.Configuration;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Editor.UI.GraphView;
using VRBuilder.Core.Editor.UI.GraphView.Windows;
using VRBuilder.Core.Editor.UI.Windows;

namespace VRBuilder.Core.Editor
{
    /// <summary>
    /// This strategy is used by default and it handles interaction between process assets and various Builder windows.
    /// </summary>
    public class GraphViewEditingStrategy : IEditingStrategy
    {
        protected ProcessEditorWindow processWindow;
        protected IStepView stepWindow;

        public IProcess CurrentProcess { get; protected set; }
        public IChapter CurrentChapter { get; protected set; }
        public IStep CurrentStep { get; protected set; }

        internal bool IsDisplaying(IProcess process) =>
            processWindow != null && process != null && ReferenceEquals(CurrentProcess, process);

        /// <inheritdoc/>
        public virtual void HandleNewProcessWindow(ProcessEditorWindow window)
        {
            processWindow = window;
            if (CurrentProcess == null)
            {
                LoadProcess(ProcessAssetManager.LoadForEditing(EditorPrefs.GetString(GlobalEditorHandler.LastEditedProcessNameKey)));
            }
            else
            {
                processWindow.SetProcess(CurrentProcess);
            }
        }

        /// <inheritdoc/>
        public virtual void HandleNewStepWindow(IStepView window)
        {
            stepWindow = window;
            if (processWindow == null || processWindow.Equals(null))
            {
                HandleCurrentStepChanged(null);
            }
            else
            {
                HandleCurrentStepChanged(processWindow.GetChapter()?.ChapterMetadata.LastSelectedStep);
            }
        }

        /// <inheritdoc/>
        public virtual void HandleCurrentProcessModified()
        {
            if (stepWindow == null)
            {
                return;
            }

            // Keep Step Inspector synchronized with graph-side data mutations (e.g., transition edits)
            // while preserving repaint throttling inside StepWindow.
            stepWindow.MarkDirty();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Is also called when the Process Window is open and its "OnDisable" is called e.g. enter play mode, recompile scripts which might be unexpected behavior.
        /// </remarks>
        public virtual void HandleProcessWindowClosed(ProcessEditorWindow window)
        {
            if (processWindow != window)
            {
                return;
            }

            if (CurrentProcess != null)
            {
                ProcessAssetManager.Save(CurrentProcess);
                ProcessAssetManager.InvalidateEditingCheckout(CurrentProcess);
                ProcessAssetManager.StopEditing(CurrentProcess);
            }

            processWindow = null;
            LoadProcess(null);
        }

        /// <inheritdoc/>
        public virtual void HandleStepWindowClosed(IStepView window)
        {
            if (CurrentProcess != null)
            {
                ProcessAssetManager.Save(CurrentProcess);
            }

            stepWindow = null;
        }

        /// <inheritdoc/>
        public virtual void HandleStartEditingProcess()
        {
            if (processWindow == null)
            {
                processWindow = EditorWindow.GetWindow<ProcessGraphViewWindow>();
                processWindow.minSize = new Vector2(400f, 100f);
            }
            else
            {
                processWindow.Focus();
            }
        }

        /// <inheritdoc/>
        public virtual void HandleCurrentProcessChanged(string processName)
        {
            if (CurrentProcess != null && CurrentProcess.Data.Name != processName)
            {
                ProcessAssetManager.Save(CurrentProcess);
                ProcessAssetManager.StopEditing(CurrentProcess);
            }

            EditorPrefs.SetString(GlobalEditorHandler.LastEditedProcessNameKey, processName);
            IProcess process = processWindow == null ? null : ProcessAssetManager.LoadForEditing(processName);
            if (!ReferenceEquals(process, CurrentProcess))
            {
                LoadProcess(process);
            }
        }

        protected virtual void LoadProcess(IProcess newProcess)
        {
            CurrentProcess = newProcess;
            CurrentChapter = null;
            CurrentStep = null;

            if (newProcess != null && EditorConfigurator.Instance.Validation.IsAllowedToValidate())
            {
                EditorConfigurator.Instance.Validation.Validate(newProcess.Data, newProcess);
            }

            if (processWindow != null)
            {
                processWindow.SetProcess(CurrentProcess);
                if (stepWindow != null)
                {
                    stepWindow.SetStep(processWindow.GetChapter()?.ChapterMetadata.LastSelectedStep);
                }
            }
            else if (stepWindow != null)
            {
                stepWindow.SetStep(null);
            }
        }

        /// <inheritdoc/>
        public virtual void HandleCurrentStepModified(IStep step)
        {
            CurrentStep = step;
            processWindow.GetChapter().ChapterMetadata.LastSelectedStep = step;

            if (EditorConfigurator.Instance.Validation.IsAllowedToValidate())
            {
                EditorConfigurator.Instance.Validation.Validate(step.Data, CurrentProcess);
            }

            processWindow.RefreshChapterRepresentation();
        }

        /// <inheritdoc/>
        public virtual void HandleCurrentStepChanged(IStep step)
        {
            CurrentStep = step;
            StepWindow.ShowInspector();

            if (stepWindow != null)
            {
                if (step != null && EditorConfigurator.Instance.Validation.IsAllowedToValidate())
                {
                    EditorConfigurator.Instance.Validation.Validate(step.Data, CurrentProcess);
                }
                stepWindow.SetStep(step);
            }

            processWindow?.Focus();
        }

        /// <inheritdoc/>
        public virtual void HandleStartEditingStep()
        {
            if (stepWindow == null)
            {
                StepWindow.ShowInspector();
                processWindow?.Focus();
            }
        }

        public virtual void HandleCurrentChapterChanged(IChapter chapter)
        {
            CurrentChapter = chapter;
        }

        /// <inheritdoc/>
        public virtual void HandleProjectIsGoingToUnload()
        {
        }

        /// <inheritdoc/>
        public virtual void HandleProjectIsGoingToSave()
        {
            if (CurrentProcess != null)
            {
                ProcessAssetManager.Save(CurrentProcess);
            }
        }

        /// <inheritdoc/>
        public virtual void HandleExitingPlayMode()
        {
            if (stepWindow != null)
            {
                stepWindow.ResetStepView();
            }
        }

        /// <inheritdoc/>
        public virtual void HandleEnterPlayMode()
        {
        }

        /// <inheritdoc/>
        public virtual void HandleChapterChangeRequest(IChapter chapter)
        {
            processWindow.SetChapter(chapter);
        }
    }
}
