// Copyright (c) 2026 MindPort GmbH

using System;

namespace VRBuilder.Core.Editor.Setup
{
    /// <summary>
    /// Excludes a configuration and its subclasses from the wizard, discovery and default selection.
    /// Explicit requests can still select the configuration by ID.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = true)]
    public sealed class HideInSceneSetupAttribute : Attribute
    {
    }
}
