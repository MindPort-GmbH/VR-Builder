// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using VRBuilder.Core;
using VRBuilder.Core.Editor.Configuration;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.Utils
{
    /// <summary>
    /// A utility class that converts a step from/to UTF-8 string using the serializer from the current <see cref="IEditorConfiguration"/>
    /// and then copies or pastes it from the system's copy buffer.
    /// </summary>
    internal static class SystemClipboard
    {
        private static string cachedEntityClipboardContent;
        private static IEntity cachedEntityClipboardValue;
        private static bool hasCachedEntityClipboardValue;
        private static bool isEntityClipboardCacheInitialized;
        private static readonly HashSet<string> loggedPefFallbacks = new HashSet<string>();

        /// <summary>
        /// True when the configured editor serializer is the V5 pef YAML serializer (plan W45, 7.6).
        /// </summary>
        public static bool UsesPef
        {
            get
            {
                IProcessSerializer serializer = EditorConfigurator.Instance.Serializer;
                return serializer is ProcessSerializerV5 || (serializer != null && serializer.FileFormat == "yaml");
            }
        }

        /// <summary>
        /// Re-derives the placeholder flag of every step in <paramref name="process"/> from the behaviours and conditions it holds (plan W44, 7.6).
        /// V4 has no placeholders and is left unchanged.
        /// </summary>
        public static void RefreshPlaceholderStates(IProcess process)
        {
            if (UsesPef == false)
            {
                return;
            }

            PefClipboard.RefreshPlaceholderStates(process);
        }

        /// <summary>
        /// Tries to deserialize step from the system's copy buffer. Does not handle exceptions.
        /// </summary>
        /// <returns>A new instance of step.</returns>
        public static IStep PasteStep()
        {
            string text = EditorGUIUtility.systemCopyBuffer;
            if (UsesPef)
            {
                IEntity entity = null;
                try
                {
                    entity = PefClipboard.Read(text).Entity;
                }
                catch (Exception exception)
                {
                    LogPefFallback(exception);
                }

                if (entity is IStep pefStep)
                {
                    return EditorConfigurator.Instance.EntityCloner.Clone(pefStep);
                }

                if (entity != null)
                {
                    LogPefFallback("wrong entity kind", "The clipboard text holds a " + entity.GetType().Name + ", not a step.");
                }
            }

            byte[] bytes = Encoding.UTF8.GetBytes(text);
            IStep step = EditorConfigurator.Instance.Serializer.StepFromByteArray(bytes);
            return EditorConfigurator.Instance.EntityCloner.Clone(step);
        }

        /// <summary>
        /// Serializes the <paramref name="step"/> to a byte array, converts this array into UTF-8 string, and saves it to the system's copy buffer.
        /// </summary>
        /// <param name="step">A step to serialize.</param>
        public static void CopyStep(IStep step)
        {
            if (UsesPef)
            {
                EditorGUIUtility.systemCopyBuffer = PefClipboard.Write(step);
                return;
            }

            byte[] serialized = EditorConfigurator.Instance.Serializer.StepToByteArray(step);
            EditorGUIUtility.systemCopyBuffer = Encoding.UTF8.GetString(serialized);
        }

        /// <summary>
        /// Retrives a <see cref="IEntity"/> from the clipboard.
        /// </summary>        
        public static IEntity PasteEntity()
        {
            IEntity entity = ReadClipboardEntity();
            return EditorConfigurator.Instance.EntityCloner.Clone(entity);
        }

        /// <summary>
        /// Retrieves a cached preview entity from the clipboard if available.
        /// This avoids repeated deserialization during IMGUI draw enable/disable checks.
        /// </summary>
        public static bool TryPeekEntity(out IEntity entity)
        {
            EnsureEntityClipboardCache();
            entity = cachedEntityClipboardValue;
            return hasCachedEntityClipboardValue;
        }

        /// <summary>
        /// Serializes a <see cref="IEntity"/> to the clipboard.
        /// </summary>
        /// <param name="entity">Entity to serialize.</param>
        public static void CopyEntity(IEntity entity)
        {
            if (UsesPef)
            {
                EditorGUIUtility.systemCopyBuffer = PefClipboard.Write(entity);
            }
            else
            {
                byte[] serialized = EditorConfigurator.Instance.Serializer.EntityToByteArray(entity);
                EditorGUIUtility.systemCopyBuffer = Encoding.UTF8.GetString(serialized);
            }

            InvalidateEntityClipboardCache();
        }

        /// <summary>
        /// Checks if there is a valid serialized step in the system's copy buffer.
        /// </summary>
        public static bool IsStepInClipboard()
        {
            try
            {
                return (PasteStep() != null);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Checks if there is a valid serialized entity in the system's copy buffer.
        /// </summary>
        public static bool IsEntityInClipboard()
        {
            EnsureEntityClipboardCache();
            return hasCachedEntityClipboardValue;
        }

        /// <summary>
        /// Checks whether the current clipboard entity can be cast to <typeparamref name="TEntity"/>.
        /// </summary>
        public static bool IsEntityInClipboard<TEntity>() where TEntity : class, IEntity
        {
            EnsureEntityClipboardCache();
            return cachedEntityClipboardValue is TEntity;
        }

        private static void EnsureEntityClipboardCache()
        {
            string currentClipboardContent = EditorGUIUtility.systemCopyBuffer;
            if (isEntityClipboardCacheInitialized && currentClipboardContent == cachedEntityClipboardContent)
            {
                return;
            }

            cachedEntityClipboardContent = currentClipboardContent;
            isEntityClipboardCacheInitialized = true;

            try
            {
                cachedEntityClipboardValue = ReadClipboardEntity();
                hasCachedEntityClipboardValue = cachedEntityClipboardValue != null;
            }
            catch
            {
                cachedEntityClipboardValue = null;
                hasCachedEntityClipboardValue = false;
            }
        }

        /// <summary>
        /// Reads the clipboard as an entity: a pef fragment under V5, the configured serializer's JSON under V4. A failed V5 read uses the
        /// JSON path instead of throwing through the editor (plan W45a).
        /// </summary>
        private static IEntity ReadClipboardEntity()
        {
            string text = EditorGUIUtility.systemCopyBuffer;
            if (UsesPef)
            {
                try
                {
                    return PefClipboard.Read(text).Entity;
                }
                catch (Exception exception)
                {
                    LogPefFallback(exception);
                }
            }

            byte[] bytes = Encoding.UTF8.GetBytes(text);
            return EditorConfigurator.Instance.Serializer.EntityFromByteArray(bytes);
        }

        /// <summary>
        /// Logs a JSON fallback once per cause. Only the V5 path calls this, so V4 stays silent.
        /// </summary>
        private static void LogPefFallback(Exception exception)
        {
            LogPefFallback(exception.GetType().Name, exception.Message);
        }

        private static void LogPefFallback(string cause, string detail)
        {
            if (string.IsNullOrWhiteSpace(EditorGUIUtility.systemCopyBuffer))
            {
                return;
            }

            lock (loggedPefFallbacks)
            {
                if (loggedPefFallbacks.Add(cause) == false)
                {
                    return;
                }
            }

            UnityEngine.Debug.LogWarning("Clipboard text was read with the JSON serializer, because the pef fragment could not be read ("
                + cause + "): " + detail);
        }

        private static void InvalidateEntityClipboardCache()
        {
            isEntityClipboardCacheInitialized = false;
        }
    }
}
