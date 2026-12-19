// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.SceneTemplate;
using UnityEngine.SceneManagement;
using VRBuilder.Core.Configuration;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Entities.Factories;
using VRBuilder.Core.Serialization.Pef;
using VRBuilder.Core.Utils;

namespace VRBuilder.Core.Editor.Setup
{
    /// <summary>Discovers and runs VR Builder's scene setup on the Unity editor thread.</summary>
    [InitializeOnLoad]
    public static class SceneSetupService
    {
        internal const string HandTrackingKey = "use-hand-tracking";
        internal const string SpatialKeyboardKey = "use-spatial-keyboard";
        private const string SessionKey = "VRBuilder.SceneSetup.";
        private const string PendingKey = SessionKey + "Pending";
        private const string KeyboardImportStep = "import-spatial-keyboard";
        private const string TmpImport = "TMP Essentials";
        private const string StarterImport = "Starter Assets";
        private const string KeyboardImport = "Spatial Keyboard";
        private static double nextKeyboardCheck;
        private static bool executing;

        static SceneSetupService()
        {
            if (SessionState.GetString(PendingKey, string.Empty).Length != 0)
            {
                StartKeyboardWait();
            }
        }

        /// <summary>Lists the configurations and options that this project can use.</summary>
        public static SceneSetupConfigurationInfo[] Discover()
        {
            return GetConfigurations().Select(configuration => new SceneSetupConfigurationInfo
            {
                Id = configuration.GetType().FullName,
                Name = configuration.Name,
                Description = configuration.Description,
                SceneTemplatePath = configuration.SceneTemplatePath,
                Options = (configuration.CustomSettings ?? new Dictionary<string, SceneSetupParameter>())
                    .Where(option => option.Value.Type == typeof(bool))
                    .Select(option => DescribeOption(option.Key, option.Value)).ToArray(),
            }).ToArray();
        }

        /// <summary>Runs a setup or returns a request ID for work waiting for keyboard sample compilation.</summary>
        public static SceneSetupResult Run(SceneSetupRequest request) => Run(request, null);

        internal static SceneSetupResult Run(SceneSetupRequest request, Dictionary<string, bool> customOptions)
        {
            string requestId = string.IsNullOrWhiteSpace(request?.RequestId) ? Guid.NewGuid().ToString("N") : request.RequestId;
            var state = new SetupState { Id = requestId, Request = request, CustomOptions = customOptions };
            SetupState previous = ReadState(requestId);
            if (previous != null)
            {
                if (JsonConvert.SerializeObject(previous.Request) == JsonConvert.SerializeObject(request)
                    && JsonConvert.SerializeObject(previous.CustomOptions) == JsonConvert.SerializeObject(customOptions))
                {
                    return previous.Result();
                }

                state.FailedStep = "validate";
                state.Error = $"Request ID '{requestId}' already belongs to a different scene setup request.";
                return state.Result();
            }
            if (executing || SessionState.GetString(PendingKey, string.Empty).Length != 0)
            {
                state.FailedStep = "validate";
                state.Error = "Another scene setup request is in progress.";
                return state.Result();
            }

            Execute(state, false);
            return state.Result();
        }

        /// <summary>Returns the current result for a request from this editor session, or null if unknown.</summary>
        public static SceneSetupResult GetResult(string requestId)
        {
            return string.IsNullOrWhiteSpace(requestId) ? null : ReadState(requestId)?.Result();
        }

        internal static ISceneSetupConfiguration[] GetConfigurations(string configurationId = null)
        {
            return ReflectionUtils.GetConcreteImplementationsOf<ISceneSetupConfiguration>()
                .Where(type => string.IsNullOrEmpty(configurationId)
                    ? !type.IsDefined(typeof(HideInSceneSetupAttribute), inherit: true)
                    : type.FullName == configurationId)
                .Select(type => ReflectionUtils.CreateInstanceOfType(type))
                .Cast<ISceneSetupConfiguration>()
                .OrderBy(configuration => configuration.Priority)
                .ThenBy(configuration => configuration.GetType().FullName, StringComparer.Ordinal)
                .ToArray();
        }

        internal static SceneSetupOptionInfo DescribeOption(string key, SceneSetupParameter parameter)
        {
            string unavailableReason = key == SpatialKeyboardKey
                ? SpatialKeyboardSamples.GetUnavailableReason()
                : parameter.IsDisabled() ? OptionUnavailable(key, parameter) : null;
            return new SceneSetupOptionInfo
            {
                Key = key,
                Label = parameter.Label,
                Tooltip = parameter.Tooltip,
                DefaultValue = parameter.Value is bool value && value,
                Available = unavailableReason == null,
                UnavailableReason = unavailableReason,
            };
        }

        private static void Execute(SetupState state, bool resuming)
        {
            executing = true;
            string step = "validate";
            Scene target = default;
            try
            {
                SceneSetupRequest request = state.Request;
                ValidateEditorAndRequest(request);
                Scene active = SceneManager.GetActiveScene();
                bool newScene = request.Target == SceneSetupTarget.NewScene;
                ISceneSetupConfiguration configuration = GetConfiguration(request);
                Scene[] dirtyScenes = Array.Empty<Scene>();
                SceneTemplateAsset template = null;
                if (newScene)
                {
                    state.ScenePath = SceneSetupUtils.GetScenePath(request.ProcessName);
                    SceneSetupUtils.EnsureScenePathAvailable(state.ScenePath);

                    if (File.Exists(SceneSetupUtils.SceneDirectory))
                    {
                        throw new IOException($"A file blocks the scene directory '{SceneSetupUtils.SceneDirectory}'.");
                    }

                    if (!string.IsNullOrEmpty(configuration?.SceneTemplatePath))
                    {
                        template = AssetDatabase.LoadAssetAtPath<SceneTemplateAsset>(configuration.SceneTemplatePath);
                        if (template == null || template.templateScene == null)
                        {
                            throw new IOException($"The scene template at '{configuration.SceneTemplatePath}' is missing or invalid.");
                        }
                    }

                    dirtyScenes = Enumerable.Range(0, SceneManager.sceneCount)
                        .Select(SceneManager.GetSceneAt)
                        .Where(scene => scene.isLoaded && scene.isDirty)
                        .ToArray();
                    foreach (Scene dirty in dirtyScenes)
                    {
                        ValidateSavePath(dirty);
                    }
                }
                else
                {
                    state.ScenePath = active.path;
                    if (request.SetupScene || FindRuntimeConfigurator(active) != null || !string.IsNullOrEmpty(active.path))
                    {
                        ValidateSavePath(active);
                    }
                    if (resuming && !string.Equals(state.OriginalScenePath, active.path, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException($"The active scene changed while preparing the keyboard. Expected '{state.OriginalScenePath}'.");
                    }
                    target = active;
                }

                if (request.CreateProcess)
                {
                    if (!ProcessAssetUtils.CanCreate(request.ProcessName, out string error))
                    {
                        throw new IOException(error);
                    }
                    ProcessAssetManager.EnsureProcessPathAvailable(ProcessAssetUtils.GetProcessAssetDirectory(request.ProcessName));
                }

                SceneSetup[] actions = Array.Empty<SceneSetup>();
                SceneSetupParameter handTracking = null;
                var optionCallbacks = new List<(string Key, SceneSetupParameter Parameter, bool Value)>();
                if (request.SetupScene)
                {
                    actions = ProcessSceneSetup.GetActions(configuration);
                    handTracking = SelectOption(configuration, HandTrackingKey, request.UseHandTracking);
                    SceneSetupParameter keyboard = SelectOption(configuration, SpatialKeyboardKey, request.UseSpatialKeyboard);
                    if (state.CustomOptions != null)
                    {
                        foreach (KeyValuePair<string, bool> option in state.CustomOptions)
                        {
                            SceneSetupParameter parameter = SelectOption(configuration, option.Key, option.Value);
                            if (HasOptionCallback(parameter))
                            {
                                optionCallbacks.Add((option.Key, parameter, option.Value));
                            }
                        }
                    }
                    SpatialKeyboardSamples keyboardSamples = null;
                    if (keyboard?.Value is true)
                    {
                        step = KeyboardImportStep;
                        keyboardSamples = SpatialKeyboardSamples.Resolve();
                        keyboardSamples.ValidateImport();
                    }

                    foreach (SceneSetup action in actions)
                    {
                        step = "validate-scene-setup:" + action.GetType().FullName;
                        action.Validate(configuration);
                    }

                    if (keyboardSamples != null)
                    {
                        step = KeyboardImportStep;
                        if (!keyboardSamples.HasAssets || keyboard.IsDisabled())
                        {
                            PrepareKeyboard(state, active.path);
                            return;
                        }

                        keyboardSamples.VerifyKeyboard();
                    }
                }

                if (newScene)
                {
                    step = "save-open-scenes";
                    foreach (Scene dirty in dirtyScenes)
                    {
                        SaveScene(dirty);
                        state.Changes.Add("open-scene-saved: " + dirty.path);
                    }

                    step = "create-scene";
                    target = SceneSetupUtils.CreateNewScene(state.ScenePath, template);
                    state.Changes.Add("scene-created: " + target.path);
                }

                if (request.SetupScene)
                {
                    if (request.UseHandTracking == true && HasOptionCallback(handTracking))
                    {
                        step = "configure-settings:" + HandTrackingKey;
                        ApplyOption(handTracking, true, state.Changes, "project-settings-configured: OpenXR hand tracking");
                    }

                    foreach (var option in optionCallbacks)
                    {
                        step = "configure-settings:" + option.Key;
                        ApplyOption(option.Parameter, option.Value, state.Changes, "configuration-option-applied: " + option.Key);
                    }

                    foreach (SceneSetup action in actions)
                    {
                        string actionName = action.GetType().FullName;
                        step = "scene-setup:" + actionName;
                        action.Setup(configuration);
                        state.Changes.Add("scene-setup: " + actionName);
                    }
                }

                if (request.CreateProcess)
                {
                    step = "create-process";
                    state.ProcessAssetPath = ProcessAssetManager.SaveNewProcess(EntityFactory.CreateProcess(request.ProcessName));
                    state.Changes.Add("process-created: " + state.ProcessAssetPath);
                    AssetDatabase.Refresh();

                    step = "select-process";
                    RuntimeConfigurator configurator = FindRuntimeConfigurator(target);
                    if (configurator != null)
                    {
                        configurator.SetSelectedProcess(ProcessAssetUtils.GetProcessStreamingAssetPath(request.ProcessName));
                        state.Changes.Add("scene-process-selected: " + target.path);
                        EditorSceneManager.MarkSceneDirty(target);
                    }
                }

                if (!string.IsNullOrEmpty(target.path))
                {
                    step = "save-scene";
                    SaveScene(target);
                    state.Changes.Add("scene-saved: " + target.path);
                }

                state.Success = true;
            }
            catch (Exception exception)
            {
                state.FailedStep = step;
                state.Error = exception.Message;
                if (step.StartsWith("scene-setup:", StringComparison.Ordinal) && target.isDirty)
                {
                    state.Changes.Add("scene-dirty-after-failure: " + target.path);
                }
            }
            finally
            {
                executing = false;
                Store(state);
            }
        }

        private static void ValidateEditorAndRequest(SceneSetupRequest request)
        {
            if (request == null || (!request.CreateProcess && !request.SetupScene))
            {
                throw new ArgumentException("Select process creation, scene setup, or both.");
            }
            if (!Enum.IsDefined(typeof(SceneSetupTarget), request.Target))
            {
                throw new ArgumentException("The scene target is invalid.");
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                throw new InvalidOperationException("Scene setup requires an idle editor in scene Edit Mode.");
            }
            if (!request.SetupScene && (request.UseHandTracking == true || request.UseSpatialKeyboard == true))
            {
                throw new ArgumentException("Enable scene setup to apply XR options.");
            }
            if (request.CreateProcess || request.Target == SceneSetupTarget.NewScene)
            {
                string refusal = PefProcessFileNames.ProcessNameRefusal(request.ProcessName);
                if (refusal != null)
                {
                    throw new ArgumentException(refusal);
                }
            }
        }

        private static ISceneSetupConfiguration GetConfiguration(SceneSetupRequest request)
        {
            if (!request.SetupScene && string.IsNullOrEmpty(request.ConfigurationId))
            {
                return null;
            }

            ISceneSetupConfiguration configuration = GetConfigurations(request.ConfigurationId).FirstOrDefault();
            return configuration ?? throw new ArgumentException($"No scene setup configuration matches '{request.ConfigurationId}'.");
        }

        private static SceneSetupParameter SelectOption(ISceneSetupConfiguration configuration, string key, bool? value)
        {
            if (configuration.CustomSettings == null || !configuration.CustomSettings.TryGetValue(key, out SceneSetupParameter parameter) || parameter.Type != typeof(bool))
            {
                if (value == true)
                {
                    throw new ArgumentException($"The configuration '{configuration.Name}' does not support '{key}'.");
                }
                return null;
            }
            if (value.HasValue)
            {
                parameter.Value = value.Value;
            }
            if (key != SpatialKeyboardKey && (bool)parameter.Value && parameter.IsDisabled())
            {
                throw new InvalidOperationException(OptionUnavailable(key, parameter));
            }
            return parameter;
        }

        private static string OptionUnavailable(string key, SceneSetupParameter parameter)
        {
            return key == SpatialKeyboardKey
                ? "The XR Interaction Toolkit Spatial Keyboard sample is unavailable in this project."
                : $"'{parameter.Label}' is unavailable. {parameter.Tooltip}";
        }

        internal static RuntimeConfigurator FindRuntimeConfigurator(Scene scene)
        {
            return !scene.IsValid() || !scene.isLoaded ? null : scene.GetRootGameObjects()
                .Select(root => root.GetComponentInChildren<RuntimeConfigurator>())
                .FirstOrDefault(configuration => configuration != null);
        }

        private static void ValidateSavePath(Scene scene)
        {
            if (!scene.IsValid() || string.IsNullOrEmpty(scene.path) || !scene.path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException($"Scene '{(string.IsNullOrEmpty(scene.name) ? "Untitled" : scene.name)}' needs a writable project save path.");
            }
            if (File.Exists(scene.path) && (File.GetAttributes(scene.path) & FileAttributes.ReadOnly) != 0)
            {
                throw new IOException($"Scene '{scene.path}' is read-only.");
            }
        }

        private static void SaveScene(Scene scene)
        {
            if (!EditorSceneManager.SaveScene(scene, scene.path))
            {
                throw new IOException($"Unity could not save scene '{scene.path}'.");
            }
        }

        private static bool HasOptionCallback(SceneSetupParameter option)
        {
            return option?.ApplyWithReporting != null || option?.ChangedCallback != null;
        }

        private static void ApplyOption(SceneSetupParameter option, bool value, List<string> changes, string fallbackChange)
        {
            if (option.ApplyWithReporting != null)
            {
                option.ApplyWithReporting(value, changes.Add);
                return;
            }

            option.ChangedCallback(value);
            changes.Add(fallbackChange);
        }

        private static void PrepareKeyboard(SetupState state, string originalScenePath)
        {
            // Persist each import step before starting it because importing scripts can reload the domain.
            state.OriginalScenePath = originalScenePath;
            state.Deadline = DateTime.UtcNow.AddMinutes(5);
            state.Pending = true;
            SessionState.SetString(PendingKey, state.Id);
            StartKeyboardWait();
        }

        private static void StartKeyboardWait()
        {
            EditorApplication.update -= ResumeKeyboardSetup;
            EditorApplication.update += ResumeKeyboardSetup;
            AssetDatabase.importPackageFailed -= OnKeyboardPackageImportFailed;
            AssetDatabase.importPackageFailed += OnKeyboardPackageImportFailed;
            AssetDatabase.importPackageCancelled -= OnKeyboardPackageImportCancelled;
            AssetDatabase.importPackageCancelled += OnKeyboardPackageImportCancelled;
        }

        private static void StopKeyboardWait()
        {
            EditorApplication.update -= ResumeKeyboardSetup;
            AssetDatabase.importPackageFailed -= OnKeyboardPackageImportFailed;
            AssetDatabase.importPackageCancelled -= OnKeyboardPackageImportCancelled;
            SessionState.EraseString(PendingKey);
        }

        private static void ResumeKeyboardSetup()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.timeSinceStartup < nextKeyboardCheck)
            {
                return;
            }
            nextKeyboardCheck = EditorApplication.timeSinceStartup + 0.25;

            SetupState state = ReadState(SessionState.GetString(PendingKey, string.Empty));
            if (state == null)
            {
                StopKeyboardWait();
                return;
            }

            try
            {
                if (state.Request.Target == SceneSetupTarget.CurrentScene && SceneManager.GetActiveScene().path != state.OriginalScenePath)
                {
                    throw new InvalidOperationException($"The active scene changed while preparing the keyboard. Expected '{state.OriginalScenePath}'.");
                }

                SpatialKeyboardSamples samples = SpatialKeyboardSamples.Resolve();
                if (state.KeyboardImport != null && !VerifyCompletedImport(state, samples))
                {
                    if (DateTime.UtcNow >= state.Deadline)
                    {
                        throw new IOException($"The '{state.KeyboardImport}' import did not produce the assets required by the Spatial Keyboard.");
                    }
                    return;
                }

                if (!samples.HasAssets)
                {
                    samples.ValidateImport();
                    if (!samples.HasTmpResources)
                    {
                        BeginImport(state, TmpImport, SpatialKeyboardSamples.TmpResourcesPath,
                            () => AssetDatabase.ImportPackage(samples.TmpArchive, false));
                    }
                    else if (!samples.HasStarterAssets)
                    {
                        BeginImport(state, StarterImport, samples.Starter.importPath, () =>
                        {
                            if (!samples.Starter.Import())
                            {
                                throw new IOException($"Unity could not import Starter Assets into '{samples.Starter.importPath}'.");
                            }
                        });
                    }
                    else
                    {
                        BeginImport(state, KeyboardImport, samples.Keyboard.importPath, () =>
                        {
                            if (!samples.Keyboard.Import())
                            {
                                throw new IOException($"Unity could not import the Spatial Keyboard into '{samples.Keyboard.importPath}'.");
                            }
                        });
                    }
                    return;
                }

                ISceneSetupConfiguration configuration = GetConfiguration(state.Request);
                if (configuration.CustomSettings[SpatialKeyboardKey].IsDisabled())
                {
                    if (DateTime.UtcNow >= state.Deadline)
                    {
                        throw new IOException("The Spatial Keyboard sample did not become available after compilation.");
                    }
                    return;
                }

                StopKeyboardWait();
                state.Pending = false;
                Execute(state, true);
            }
            catch (Exception exception)
            {
                FailKeyboardSetup(state, exception.Message);
            }
        }

        private static bool VerifyCompletedImport(SetupState state, SpatialKeyboardSamples samples)
        {
            bool complete = state.KeyboardImport == TmpImport ? samples.HasTmpResources
                : state.KeyboardImport == StarterImport ? samples.HasStarterAssets
                : samples.HasKeyboard;
            if (complete)
            {
                state.Changes.Add("sample-imported: " + state.KeyboardImportPath);
                state.KeyboardImport = null;
                state.KeyboardImportPath = null;
                Store(state);
            }
            return complete;
        }

        private static void BeginImport(SetupState state, string name, string path, Action import)
        {
            state.KeyboardImport = name;
            state.KeyboardImportPath = path;
            state.Deadline = DateTime.UtcNow.AddMinutes(5);
            Store(state);
            import();
        }

        private static void OnKeyboardPackageImportFailed(string packageName, string message)
        {
            if (string.Equals(packageName, SpatialKeyboardSamples.TmpEssentialsPackage, StringComparison.Ordinal))
            {
                SetupState state = ReadState(SessionState.GetString(PendingKey, string.Empty));
                if (state?.KeyboardImport == TmpImport)
                {
                    FailKeyboardSetup(state, $"Unity could not import TMP Essentials. {message}");
                }
            }
        }

        private static void OnKeyboardPackageImportCancelled(string packageName)
        {
            OnKeyboardPackageImportFailed(packageName, "The import was canceled.");
        }

        private static void FailKeyboardSetup(SetupState state, string error)
        {
            StopKeyboardWait();
            state.Pending = false;
            state.FailedStep = KeyboardImportStep;
            state.Error = error;
            try
            {
                if (Directory.Exists(state.KeyboardImportPath) && Directory.EnumerateFiles(state.KeyboardImportPath, "*", SearchOption.AllDirectories).Any())
                {
                    state.Changes.Add("sample-files-present-after-failure: " + state.KeyboardImportPath);
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                state.Error += $" Could not inspect the import path '{state.KeyboardImportPath}': {exception.Message}";
            }
            finally
            {
                Store(state);
            }
        }

        private static void Store(SetupState state)
        {
            SessionState.SetString(SessionKey + "Result." + state.Id, JsonConvert.SerializeObject(state));
        }

        private static SetupState ReadState(string id)
        {
            string saved = SessionState.GetString(SessionKey + "Result." + id, string.Empty);
            return string.IsNullOrEmpty(saved) ? null : JsonConvert.DeserializeObject<SetupState>(saved);
        }

        private sealed class SetupState
        {
            public string Id;
            public SceneSetupRequest Request;
            public Dictionary<string, bool> CustomOptions;
            public string OriginalScenePath;
            public DateTime Deadline;
            public string KeyboardImport;
            public string KeyboardImportPath;
            public bool Pending;
            public bool Success;
            public string FailedStep;
            public string Error;
            public string ScenePath;
            public string ProcessAssetPath;
            public List<string> Changes = new List<string>();

            public SceneSetupResult Result()
            {
                return new SceneSetupResult
                {
                    RequestId = Id,
                    Pending = Pending,
                    Success = Success,
                    FailedStep = FailedStep,
                    Error = Error,
                    ScenePath = ScenePath,
                    ProcessAssetPath = ProcessAssetPath,
                    Changes = Changes.ToArray(),
                };
            }
        }
    }
}
