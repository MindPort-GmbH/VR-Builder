// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Editor.Setup;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.UI.Wizard
{
    /// <summary>Wizard page which handles the process scene setup.</summary>
    internal class ProcessSceneSetupPage : WizardPage
    {
        private const int MaxProcessNameLength = 40;

        [SerializeField]
        private bool createNewScene = true;

        [SerializeField]
        private bool createNewProcess = true;

        [SerializeField]
        private bool setupScene = true;

        [SerializeField]
        private string processName = "My VR Process";

        [SerializeField]
        private int selectedIndex;

        private readonly ISceneSetupConfiguration[] configurations;
        private readonly Dictionary<string, bool> optionValues = new Dictionary<string, bool>();
        private readonly Dictionary<string, SceneSetupOptionInfo>[] optionDetails;
        private const string WizardRequestKey = "VRBuilder.SceneSetup.WizardRequest";
        private const string WizardProcessKey = "VRBuilder.SceneSetup.WizardProcess";

        public ProcessSceneSetupPage() : base("Setup Process")
        {
            configurations = SceneSetupService.GetConfigurations();
            // Asset lookups must finish before the modal wizard enters its IMGUI event loop.
            optionDetails = configurations.Select(configuration => configuration.CustomSettings?
                .Where(option => option.Value.Type == typeof(bool))
                .ToDictionary(option => option.Key, option => SceneSetupService.DescribeOption(option.Key, option.Value)))
                .ToArray();
        }

        [InitializeOnLoadMethod]
        private static void ResumeWizard()
        {
            if (SessionState.GetString(WizardRequestKey, string.Empty).Length != 0)
            {
                EditorApplication.update += CheckWizardResult;
            }
        }

        /// <inheritdoc />
        public override void Draw(Rect window)
        {
            GUILayout.BeginArea(window);
            GUILayout.Label("Setup Process", BuilderEditorStyles.Title);

            createNewProcess = GUILayout.Toggle(createNewProcess, "Create a new process", BuilderEditorStyles.Toggle);
            setupScene = GUILayout.Toggle(setupScene, "Setup the scene for VR Builder", BuilderEditorStyles.Toggle);
            CanProceed = createNewProcess || setupScene;

            if (createNewProcess && !setupScene)
            {
                EditorGUILayout.HelpBox("The new process will not work until the scene is set up for VR Builder.", MessageType.Warning);
            }

            GUILayout.Space(16);
            if (createNewProcess || setupScene)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(BuilderEditorStyles.Indent);
                GUILayout.BeginVertical();
                if (GUILayout.Toggle(createNewScene, "Create a new scene", BuilderEditorStyles.RadioButton))
                {
                    createNewScene = true;
                }
                if (GUILayout.Toggle(!createNewScene, "Take my current scene", BuilderEditorStyles.RadioButton))
                {
                    createNewScene = false;
                }
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();

                if (createNewProcess || createNewScene)
                {
                    GUILayout.Label(createNewProcess ? "Name of your VR Process" : "Name of the new scene", BuilderEditorStyles.Header);
                    processName = BuilderGUILayout.DrawTextField(processName, MaxProcessNameLength, GUILayout.Width(window.width * 0.7f));
                    string error = PefProcessFileNames.ProcessNameRefusal(processName);
                    if (error == null && createNewProcess && !ProcessAssetUtils.CanCreate(processName, out string processError))
                    {
                        error = processError;
                    }
                    if (error == null && createNewScene && File.Exists(SceneSetupUtils.GetScenePath(processName)))
                    {
                        error = "A scene with that name already exists.";
                    }
                    if (error != null)
                    {
                        EditorGUILayout.HelpBox(error, MessageType.Warning);
                        CanProceed = false;
                    }
                }
            }

            GUILayout.Space(16);

            if (setupScene && configurations.Length == 0)
            {
                EditorGUILayout.HelpBox("No scene configuration is available in this project.", MessageType.Warning);
                CanProceed = false;
            }
            else if (setupScene)
            {
                GUILayout.Label("Select a scene configuration", BuilderEditorStyles.Header);
                int selection = EditorGUILayout.Popup(selectedIndex, configurations.Select(config => config.Name).ToArray(), GUILayout.Width(200));
                if (selection != selectedIndex)
                {
                    selectedIndex = selection;
                    optionValues.Clear();
                }
                EditorGUILayout.HelpBox(configurations[selectedIndex].Description, MessageType.Info);
                DrawParameters(configurations[selectedIndex].CustomSettings);
            }

            BuilderGUILayout.DrawLink("We provide multi-user support to our Enterprise license users. Discover more here!", "https://www.mindport.co/vr-builder/pricing?utm_source=unity_wizard&utm_medium=referral&utm_campaign=from_unity&utm_id=from_unity", BuilderEditorStyles.IndentLarge);
            GUILayout.EndArea();
        }

        /// <inheritdoc />
        public override void Apply()
        {
            var options = setupScene ? new Dictionary<string, bool>(optionValues) : null;
            var request = new SceneSetupRequest
            {
                CreateProcess = createNewProcess,
                SetupScene = setupScene,
                ProcessName = processName,
                Target = createNewScene ? SceneSetupTarget.NewScene : SceneSetupTarget.CurrentScene,
                ConfigurationId = configurations.Length == 0 ? null : configurations[selectedIndex].GetType().FullName,
                UseHandTracking = TakeOption(options, SceneSetupService.HandTrackingKey),
                UseSpatialKeyboard = TakeOption(options, SceneSetupService.SpatialKeyboardKey),
            };

            // Scene switching is unsafe while the wizard's OnGUI call is still running.
            EditorApplication.delayCall += () =>
            {
                SceneSetupResult result = SceneSetupService.Run(request, options);
                if (result.Pending)
                {
                    SessionState.SetString(WizardRequestKey, result.RequestId);
                    SessionState.SetString(WizardProcessKey, request.CreateProcess ? request.ProcessName : string.Empty);
                    ResumeWizard();
                    return;
                }
                HandleResult(result, request.CreateProcess ? request.ProcessName : null);
            };
        }

        private void DrawParameters(Dictionary<string, SceneSetupParameter> customSettings)
        {
            if (customSettings == null || customSettings.Count == 0)
            {
                return;
            }

            GUILayout.Space(16);
            GUILayout.Label("Additional Settings", BuilderEditorStyles.Header);
            foreach (KeyValuePair<string, SceneSetupParameter> option in customSettings)
            {
                SceneSetupParameter setting = option.Value;
                if (setting.Type != typeof(bool))
                {
                    EditorGUILayout.LabelField($"Unsupported type: {setting.Type.Name}");
                    continue;
                }

                SceneSetupOptionInfo details = optionDetails[selectedIndex][option.Key];
                bool selected = optionValues.TryGetValue(option.Key, out bool selection) ? selection : details.DefaultValue;
                EditorGUI.BeginDisabledGroup(!details.Available);
                bool next = GUILayout.Toggle(selected, new GUIContent(setting.Label, setting.Tooltip), BuilderEditorStyles.Toggle);
                EditorGUI.EndDisabledGroup();
                if (next != selected)
                {
                    setting.Value = next;
                    optionValues[option.Key] = next;
                }
            }
        }

        private static bool? TakeOption(Dictionary<string, bool> options, string key)
        {
            if (options == null || !options.TryGetValue(key, out bool value))
            {
                return null;
            }
            options.Remove(key);
            return value;
        }

        private static void CheckWizardResult()
        {
            SceneSetupResult result = SceneSetupService.GetResult(SessionState.GetString(WizardRequestKey, string.Empty));
            if (result == null || result.Pending)
            {
                return;
            }

            EditorApplication.update -= CheckWizardResult;
            string process = SessionState.GetString(WizardProcessKey, string.Empty);
            SessionState.EraseString(WizardRequestKey);
            SessionState.EraseString(WizardProcessKey);
            HandleResult(result, process);
        }

        private static void HandleResult(SceneSetupResult result, string processName)
        {
            if (!result.Success)
            {
                string message = $"{result.FailedStep}\n{result.Error}";
                if (result.Changes.Length != 0)
                {
                    message += "\n\nChanges applied\n" + string.Join("\n", result.Changes);
                }
                EditorUtility.DisplayDialog("VR Builder Scene Setup", message, "OK");
                return;
            }

            if (!string.IsNullOrEmpty(processName))
            {
                GlobalEditorHandler.SetCurrentProcess(processName);
                GlobalEditorHandler.StartEditingProcess();
            }
        }
    }
}
