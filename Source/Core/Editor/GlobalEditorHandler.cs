// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using VRBuilder.Core.Configuration;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Editor.UI.GraphView;
using VRBuilder.Core.Editor.UI.GraphView.Windows;
using VRBuilder.Core.Editor.UI.ProjectSettings;
using VRBuilder.Core.Editor.UI.StepInspectorUITK.Windows;
using VRBuilder.Core.Editor.UI.Windows;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor
{
    /// <summary>
    /// A class that handles interactions between Builder windows and process assets by using selected <seealso cref="IEditingStrategy"/> strategy.
    /// </summary>
    [InitializeOnLoad]
    public static class GlobalEditorHandler
    {
        public const string LastEditedProcessNameKey = "VRBuilder.Core.Editors.LastEditedProcessName";

        private static IEditingStrategy strategy;
        private static bool authoringControlsDisplay;

        static GlobalEditorHandler()
        {
            SetDefaultStrategy();

            string lastEditedProcessName = EditorPrefs.GetString(LastEditedProcessNameKey);
            SetCurrentProcess(lastEditedProcessName);

            EditorSceneManager.sceneOpened += OnSceneOpened;
        }

        /// <summary>
        /// Sets the default editing strategy from the persisted
        /// <see cref="StepInspectorModeState"/> preference.
        /// </summary>
        public static void SetDefaultStrategy()
        {
            SetStrategy(StepInspectorModeState.UseUITK
                ? (IEditingStrategy)new StepInspectorUITKEditingStrategy()
                : new GraphViewEditingStrategy());
        }

        /// <summary>
        /// Sets given <see cref="IEditingStrategy"/> as current strategy.
        /// </summary>
        public static void SetStrategy(IEditingStrategy newStrategy)
        {
            strategy = newStrategy;

            if (newStrategy == null)
            {
                UnityEngine.Debug.LogError("An editing strategy cannot be null, set to default instead.");
                SetDefaultStrategy();
            }
        }

        /// <summary>
        /// Re-installs the strategy matching the current <see cref="StepInspectorModeState"/>
        /// flag and re-seeds it with the currently-edited process and any open process window
        /// so the swap is live without requiring an editor restart.
        /// </summary>
        public static void ApplyStepInspectorMode()
        {
            GraphViewEditingStrategy previous = strategy as GraphViewEditingStrategy;
            SetDefaultStrategy();

            if (previous != null && strategy is GraphViewEditingStrategy current)
            {
                current.RestoreSession(previous);
                bool wasOpen = WindowUtils.IsAnyStepWindowOpen();
                bool useUITK = StepInspectorModeState.UseUITK;
                foreach (EditorWindow window in UnityEngine.Resources.FindObjectsOfTypeAll<EditorWindow>())
                {
                    if (window is IStepView view)
                    {
                        if (useUITK ? window is DetachedPanelWindow : window is StepWindow)
                        {
                            current.HandleNewStepWindow(view);
                        }
                        else if (window is DetachedPanelWindow || window is StepWindow)
                        {
                            window.Close();
                        }
                    }
                }

                if (wasOpen)
                {
                    current.HandleCurrentStepChanged(current.CurrentStep);
                }

                return;
            }

            SetCurrentProcess(EditorPrefs.GetString(LastEditedProcessNameKey));
            foreach (ProcessEditorWindow window in UnityEngine.Resources.FindObjectsOfTypeAll<ProcessEditorWindow>())
            {
                strategy.HandleNewProcessWindow(window);
            }
        }

        /// <summary>
        /// Returns the current active process, can be null.
        /// </summary>
        public static IProcess GetCurrentProcess()
        {
            return strategy.CurrentProcess;
        }

        /// <summary>Returns whether the Process Editor displays this process instance.</summary>
        public static bool IsProcessDisplayed(IProcess process) =>
            strategy is GraphViewEditingStrategy graph && graph.IsDisplaying(process);

        /// <summary>Returns the name of the dirty outgoing process if displaying the target would replace it.</summary>
        public static string GetUnsavedProcessForAuthoringSwitch(IProcess target)
        {
            IProcess current = GetCurrentProcess();
            return current != null && !ReferenceEquals(current, target) && ProcessAssetManager.HasUnsavedEditorChanges(current)
                ? current.Data.Name
                : null;
        }

        /// <summary>Saves the outgoing editor process and propagates save failures to the caller.</summary>
        public static void SaveCurrentProcessForAuthoringSwitch() =>
            ProcessAssetManager.SaveBeforeAuthoringSwitch(GetCurrentProcess());

        /// <summary>Runs a scene handoff and displays the requested process after the caller resolves unsaved changes.</summary>
        public static void DisplayProcessForAuthoring(IProcess target, Action activateScene, bool discard)
        {
            IProcess previous = GetCurrentProcess();
            authoringControlsDisplay = true;
            try
            {
                ProcessAssetManager.WithoutAutosave(previous, () =>
                {
                    activateScene();
                    if (!IsProcessDisplayed(target))
                    {
                        SetCurrentProcess(target.Data.Name);
                        StartEditingProcess();
                    }

                    if (discard)
                    {
                        ProcessAssetManager.InvalidateEditingCheckout(previous);
                    }
                });
            }
            finally
            {
                authoringControlsDisplay = false;
            }
        }

        /// <summary>
        /// Returns the current active chapter, can be null.
        /// </summary>
        public static IChapter GetCurrentChapter()
        {
            return strategy.CurrentChapter;
        }

        /// <summary>
        /// Returns the step currently being edited, can be null.
        /// </summary>
        public static IStep GetCurrentStep()
        {
            return strategy.CurrentStep;
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when a new <see cref="ProcessWindow"/> was just opened.
        /// </summary>
        public static void ProcessWindowOpened(ProcessEditorWindow window)
        {
            strategy.HandleNewProcessWindow(window);
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when a <see cref="ProcessWindow"/> was closed.
        /// </summary>
        public static void ProcessWindowClosed(ProcessEditorWindow window)
        {
            strategy.HandleProcessWindowClosed(window);
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when a new step view was just opened.
        /// </summary>
        public static void StepWindowOpened(IStepView window)
        {
            strategy.HandleNewStepWindow(window);
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when a step view was closed.
        /// </summary>
        public static void StepWindowClosed(IStepView window)
        {
            strategy.HandleStepWindowClosed(window);
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when the currently edited process was changed to a different one.
        /// </summary>
        public static void SetCurrentProcess(string processName)
        {
            strategy.HandleCurrentProcessChanged(processName);
        }

        internal static void ReloadCurrentProcessFromDisk(IProcess process)
        {
            if (strategy is GraphViewEditingStrategy graph)
            {
                graph.ReloadProcessFromDisk(process);
            }
        }

        internal static bool TrySelectProcess(string processName)
        {
            processName ??= string.Empty;
            if (!IsSelectedProcess())
            {
                SetCurrentProcess(processName);
            }

            return IsSelectedProcess();

            bool IsSelectedProcess()
            {
                string selected = WindowUtils.IsAnyProcessEditorOpen()
                    ? GetCurrentProcess()?.Data.Name
                    : EditorPrefs.GetString(LastEditedProcessNameKey);
                return (selected ?? string.Empty) == processName;
            }
        }

        public static void SetCurrentChapter(IChapter chapter)
        {
            strategy.HandleCurrentChapterChanged(chapter);
        }

        public static void RequestNewChapter(IChapter chapter)
        {
            strategy.HandleChapterChangeRequest(chapter);
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when user wants to start working on the current process.
        /// </summary>
        public static void StartEditingProcess()
        {
            strategy.HandleStartEditingProcess();
        }

        internal static bool TrySetProcessEditorMode(bool useGraphToolkit)
        {
            if (ProcessEditorMode.GraphToolkit == null ||
                strategy is GraphViewEditingStrategy editor && !editor.TrySwitchProcessEditor(useGraphToolkit))
            {
                return false;
            }

            EditorPrefs.SetBool(ProcessEditorMode.PreferenceKey, useGraphToolkit);
            return true;
        }

        internal static bool TryNavigateInGraphToolkit(IChapter chapter, IStep step)
        {
            return strategy is GraphViewEditingStrategy editor && editor.TryNavigateInGraphToolkit(chapter, step);
        }

        internal static void RestoreGraphToolkitChapter(IChapter chapter, IStep step)
        {
            if (strategy is GraphViewEditingStrategy editor)
            {
                editor.RestoreGraphToolkitChapter(chapter, step);
            }
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when a designer has just modified the process in the editor.
        /// </summary>
        public static void CurrentProcessModified()
        {
            strategy.HandleCurrentProcessModified();
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when the currently edited <see cref="IStep"/> was modified.
        /// </summary>
        public static void CurrentStepModified(IStep step)
        {
            strategy.HandleCurrentStepModified(step);
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when a designer chooses a <see cref="IStep"/> to edit.
        /// </summary>
        public static void ChangeCurrentStep(IStep step)
        {
            if (!ProcessEditorMode.UseGraphToolkit || !ProcessEditorMode.GraphToolkit.IsOpen)
            {
                strategy.HandleCurrentStepChanged(step);
                return;
            }

            EditorWindow focusedWindow = EditorWindow.focusedWindow;
            strategy.HandleCurrentStepChanged(step);
            if (focusedWindow != null && EditorWindow.focusedWindow != focusedWindow)
            {
                focusedWindow.Focus();
            }

            if (strategy.CurrentChapter != null)
            {
                ProcessEditorMode.GraphToolkit.RememberSelection(strategy.CurrentChapter, step);
            }
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when a designer wants to start working on a step.
        /// </summary>
        public static void StartEditingStep()
        {
            strategy.HandleStartEditingStep();
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> when the project is going to be unloaded (when assemblies are unloaded, when user starts or stop runtime, when scripts were modified).
        /// </summary>
        public static void ProjectIsGoingToUnload()
        {
            strategy.HandleProjectIsGoingToUnload();
        }

        /// <summary>
        /// Notifies selected <see cref="IEditingStrategy"/> before Unity saves the project (either during the normal exit of the Editor application or when the designer clicks `Save Project`).
        /// </summary>
        public static void ProjectIsGoingToSave()
        {
            strategy.HandleProjectIsGoingToSave();
        }

        public static void EnterPlayMode()
        {
            strategy.HandleEnterPlayMode();
        }

        public static void ExitPlayMode()
        {
            strategy.HandleExitingPlayMode();
        }


        /// <summary>
        /// Sets the current process when a scene is opened.
        /// </summary>
        /// <param name="scene">The opened scene.</param>
        /// <param name="mode">The mode in which the scene was opened.</param>
        /// <remarks>
        /// When having two scenes containing a RuntimeConfigurator, RuntimeConfigurator from the scene which was oped first will be used.
        /// </remarks>
        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            bool hasConfigurator = RuntimeConfigurator.IsExisting(forceNewLookup: true);
            if (authoringControlsDisplay)
            {
                return;
            }

            if (!hasConfigurator)
            {
                SetCurrentProcess(string.Empty);
                return;
            }

            string processPath = RuntimeConfigurator.Instance.GetSelectedProcess();

            if (string.IsNullOrEmpty(processPath))
            {
                SetCurrentProcess(string.Empty);
                return;
            }

            string processName = PefProcessFileNames.ProcessNameOf(processPath);

            IProcess currentProcess = GetCurrentProcess();
            if (currentProcess?.Data?.Name == processName)
            {
                if (ProcessEditorMode.UseGraphToolkit && ProcessEditorMode.GraphToolkit.IsOpen)
                {
                    ProcessEditorMode.GraphToolkit.ConfirmLeavingChapter(GetCurrentChapter());
                }
                return;
            }

            SetCurrentProcess(processName);
        }
    }
}
