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
        private IChapter chapterToRestore;
        private IStep stepToRestore;

        public IProcess CurrentProcess { get; protected set; }
        public IChapter CurrentChapter { get; protected set; }
        public IStep CurrentStep { get; protected set; }

        internal bool IsDisplaying(IProcess process) =>
            (processWindow != null || IsGraphToolkitOpen) && process != null && ReferenceEquals(CurrentProcess, process);

        protected bool IsGraphToolkitOpen => ProcessEditorMode.UseGraphToolkit && ProcessEditorMode.GraphToolkit.IsOpen;

        /// <inheritdoc/>
        public virtual void HandleNewProcessWindow(ProcessEditorWindow window)
        {
            processWindow = window;
            IChapter previousChapter = chapterToRestore;
            IStep previousStep = stepToRestore;
            chapterToRestore = null;
            stepToRestore = null;
            if (CurrentProcess == null)
            {
                LoadProcess(ProcessAssetManager.LoadForEditing(EditorPrefs.GetString(GlobalEditorHandler.LastEditedProcessNameKey)));
            }
            else
            {
                processWindow.SetProcess(CurrentProcess);
            }

            if (previousChapter != null && previousChapter != processWindow.GetChapter())
            {
                processWindow.SetChapter(previousChapter);
            }

            if (previousStep != null && window is ProcessGraphViewWindow graphView)
            {
                graphView.SelectStep(previousStep);
            }

            ProcessFileChangePrompt.CheckOnOpen();
        }

        /// <inheritdoc/>
        public virtual void HandleNewStepWindow(IStepView window)
        {
            stepWindow = window;
            IStep lastSelected = processWindow != null ? processWindow.GetChapter()?.ChapterMetadata.LastSelectedStep : null;
            stepWindow.SetStep(CurrentStep ?? lastSelected);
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
                ProcessFileChangePrompt.SaveIfUnchanged(CurrentProcess);
                ProcessAssetManager.InvalidateEditingCheckout(CurrentProcess);
                ProcessAssetManager.StopEditing(CurrentProcess);
            }

            processWindow = null;
            LoadProcess(null);
        }

        /// <inheritdoc/>
        public virtual void HandleStepWindowClosed(IStepView window)
        {
            if (stepWindow != window)
            {
                return;
            }

            if (CurrentProcess != null)
            {
                ProcessFileChangePrompt.SaveIfUnchanged(CurrentProcess);
            }

            stepWindow = null;
        }

        /// <inheritdoc/>
        public virtual void HandleStartEditingProcess()
        {
            if (ProcessEditorMode.UseGraphToolkit && CurrentProcess == null)
            {
                LoadProcess(ProcessAssetManager.LoadForEditing(EditorPrefs.GetString(GlobalEditorHandler.LastEditedProcessNameKey)));
            }

            if (ProcessEditorMode.UseGraphToolkit && TryOpenGraphToolkit(CurrentChapter ?? CurrentProcess?.Data.FirstChapter))
            {
                CloseGraphViewForSwitch();
                return;
            }

            OpenGraphView();
        }

        internal bool TrySwitchProcessEditor(bool useGraphToolkit)
        {
            if (useGraphToolkit)
            {
                if (processWindow == null || CurrentProcess?.Data.FirstChapter == null)
                {
                    return true;
                }

                IChapter chapter = processWindow.GetChapter() ?? CurrentProcess.Data.FirstChapter;
                if (!TryOpenGraphToolkit(chapter))
                {
                    return false;
                }

                ProcessEditorMode.GraphToolkit.RememberSelection(chapter, CurrentStep);
                CloseGraphViewForSwitch();
            }
            else if (ProcessEditorMode.GraphToolkit.IsOpen)
            {
                if (!ProcessEditorMode.GraphToolkit.ConfirmLeavingChapter(CurrentChapter))
                {
                    return false;
                }

                chapterToRestore = CurrentChapter;
                stepToRestore = CurrentStep;
                OpenGraphView();
                ProcessEditorMode.GraphToolkit.Close();
            }

            return true;
        }

        private void OpenGraphView()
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

        private bool TryOpenGraphToolkit(IChapter chapter)
        {
            if (chapter == null || !ProcessEditorMode.GraphToolkit.Open(chapter))
            {
                return false;
            }

            if (CurrentChapter != chapter)
            {
                CurrentStep = chapter.ChapterMetadata.LastSelectedStep;
                HandleCurrentChapterChanged(chapter);
                stepWindow?.SetStep(CurrentStep);
            }

            ProcessFileChangePrompt.CheckOnOpen();
            return true;
        }

        internal bool TryNavigateInGraphToolkit(IChapter chapter, IStep step)
        {
            if (!ProcessEditorMode.UseGraphToolkit)
            {
                return false;
            }

            if (!CanNavigateToChapter(chapter))
            {
                // The search result was handled by GTK. Keep the current editor after cancellation.
                return true;
            }

            if (!TryOpenGraphToolkit(chapter))
            {
                if (!IsGraphToolkitOpen)
                {
                    return false;
                }

                EditorUtility.DisplayDialog("VR Builder Process Editor", "The search result could not be opened in the current Process Editor.", "OK");
                return true;
            }

            CloseGraphViewForSwitch();
            GlobalEditorHandler.ChangeCurrentStep(step);
            return true;
        }

        private bool CanNavigateToChapter(IChapter chapter)
        {
            return CurrentChapter == chapter || !IsGraphToolkitOpen || ProcessEditorMode.GraphToolkit.ConfirmLeavingChapter(CurrentChapter);
        }

        internal void RestoreGraphToolkitChapter(IChapter chapter, IStep step)
        {
            CurrentStep = step;
            HandleCurrentChapterChanged(chapter);
            stepWindow?.SetStep(step);
        }

        internal void RestoreSession(GraphViewEditingStrategy previous)
        {
            CurrentProcess = previous.CurrentProcess;
            CurrentChapter = previous.CurrentChapter;
            CurrentStep = previous.CurrentStep;
            processWindow = previous.processWindow;
            chapterToRestore = previous.chapterToRestore;
            stepToRestore = previous.stepToRestore;
        }

        private void CloseGraphViewForSwitch()
        {
            // Both views share the in-memory process. A view switch does not save or reload it.
            ProcessEditorWindow previous = processWindow;
            processWindow = null;
            if (previous != null)
            {
                previous.Close();
            }
        }

        /// <inheritdoc/>
        public virtual void HandleCurrentProcessChanged(string processName)
        {
            if (CurrentProcess != null && CurrentProcess.Data.Name != processName)
            {
                if (!ProcessAssetManager.IsAutosaveSuppressed(CurrentProcess) &&
                    (!CanNavigateToChapter(null) || !ProcessFileChangePrompt.SaveIfUnchanged(CurrentProcess)))
                {
                    return;
                }

                ProcessAssetManager.StopEditing(CurrentProcess);
            }

            EditorPrefs.SetString(GlobalEditorHandler.LastEditedProcessNameKey, processName);
            IProcess process = processWindow == null && !IsGraphToolkitOpen ? null : ProcessAssetManager.LoadForEditing(processName);
            if (!ReferenceEquals(process, CurrentProcess))
            {
                LoadProcess(process);
            }
        }

        internal void ReloadProcessFromDisk(IProcess process)
        {
            if (!ReferenceEquals(process, CurrentProcess))
            {
                return;
            }

            string processName = ProcessAssetManager.InvalidateEditingCheckout(process);
            EditorPrefs.SetString(GlobalEditorHandler.LastEditedProcessNameKey, processName);
            LoadProcess(ProcessAssetManager.LoadForEditing(processName));
        }

        protected virtual void LoadProcess(IProcess newProcess)
        {
            bool refreshGraphToolkit = IsGraphToolkitOpen;
            if (refreshGraphToolkit && CurrentProcess != newProcess)
            {
                UndoRedo.RevertableChangesHandler.FlushStack();
            }

            CurrentProcess = newProcess;
            CurrentChapter = null;
            CurrentStep = null;

            if (newProcess != null && EditorConfigurator.Instance.Validation.IsAllowedToValidate())
            {
                EditorConfigurator.Instance.Validation.Validate(newProcess.Data, newProcess);
            }

            if (refreshGraphToolkit && !TryOpenGraphToolkit(newProcess?.Data.FirstChapter))
            {
                ProcessEditorMode.GraphToolkit.Close();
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
            IChapter chapter = processWindow != null ? processWindow.GetChapter() : CurrentChapter;
            if (chapter != null)
            {
                chapter.ChapterMetadata.LastSelectedStep = step;
            }

            if (EditorConfigurator.Instance.Validation.IsAllowedToValidate())
            {
                EditorConfigurator.Instance.Validation.Validate(step.Data, CurrentProcess);
            }

            if (processWindow != null)
            {
                processWindow.RefreshChapterRepresentation();
            }
            else if (chapter != null && IsGraphToolkitOpen)
            {
                ProcessEditorMode.GraphToolkit.RefreshStep(chapter, step);
            }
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
                ProcessFileChangePrompt.SaveIfUnchanged(CurrentProcess);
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
            if (IsGraphToolkitOpen)
            {
                if (CanNavigateToChapter(chapter))
                {
                    TryOpenGraphToolkit(chapter);
                }
            }
            else if (processWindow != null)
            {
                processWindow.SetChapter(chapter);
            }
        }
    }
}
