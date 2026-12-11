// Copyright (c) 2026 MindPort GmbH

namespace VRBuilder.Core.Editor.Setup
{
    /// <summary>Identifies the scene to use for setup.</summary>
    public enum SceneSetupTarget
    {
        CurrentScene,
        NewScene,
    }

    /// <summary>Options supplied by the wizard or an editor integration.</summary>
    public sealed class SceneSetupRequest
    {
        public bool CreateProcess { get; set; }
        public bool SetupScene { get; set; }
        public string ProcessName { get; set; }
        public SceneSetupTarget Target { get; set; }
        public string ConfigurationId { get; set; }
        public bool? UseHandTracking { get; set; }
        public bool? UseSpatialKeyboard { get; set; }
        public string RequestId { get; set; }
    }

    /// <summary>A scene configuration that the current project provides.</summary>
    public sealed class SceneSetupConfigurationInfo
    {
        public string Id { get; internal set; }
        public string Name { get; internal set; }
        public string Description { get; internal set; }
        public string SceneTemplatePath { get; internal set; }
        public SceneSetupOptionInfo[] Options { get; internal set; }
    }

    /// <summary>The default and current availability of a configuration option.</summary>
    public sealed class SceneSetupOptionInfo
    {
        public string Key { get; internal set; }
        public string Label { get; internal set; }
        public string Tooltip { get; internal set; }
        public bool DefaultValue { get; internal set; }
        public bool Available { get; internal set; }
        public string UnavailableReason { get; internal set; }
    }

    /// <summary>The outcome and confirmed changes of a scene setup request.</summary>
    public sealed class SceneSetupResult
    {
        public bool Success { get; internal set; }
        public bool Pending { get; internal set; }
        public string RequestId { get; internal set; }
        public string FailedStep { get; internal set; }
        public string Error { get; internal set; }
        public string ScenePath { get; internal set; }
        public string ProcessAssetPath { get; internal set; }
        public string[] Changes { get; internal set; } = System.Array.Empty<string>();
    }
}
