// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Conditions;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Editor.UI.GraphView.Windows;
using VRBuilder.Core.SceneObjects;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>Reads native authoring entities and converts dynamic parameter data without exposing serializer internals.</summary>
    public static class ProcessAuthoringModel
    {
        /// <summary>The legacy fallback grid spacing in canvas units.</summary>
        public static float GridSize => PefProcessStore.GridSize;

        /// <summary>Returns an opaque revision of the live positions, chapter membership and chapter origins.</summary>
        /// <param name="process">The process to inspect.</param>
        /// <returns>The current layout revision.</returns>
        public static string LayoutRevision(IProcess process)
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer))
            using (SHA256 hash = SHA256.Create())
            {
                writer.Write(process.Id.ToByteArray());
                foreach (IChapter chapter in Elements(process).OfType<IChapter>())
                {
                    writer.Write(chapter.Id.ToByteArray());
                    writer.Write((PefProcessStore.LayoutOriginStep(chapter)?.Id ?? Guid.Empty).ToByteArray());
                    IStep[] steps = chapter.Data.Steps.Where(step => step != null).ToArray();
                    writer.Write(steps.Length);
                    foreach (IStep step in steps)
                    {
                        Vector2 position = step.StepMetadata?.Position ?? Vector2.zero;
                        writer.Write(step.Id.ToByteArray());
                        writer.Write(position.x);
                        writer.Write(position.y);
                        writer.Write(step.Data.Name ?? string.Empty);
                        var transitions = step.Data.Transitions.Data.Transitions;
                        writer.Write(transitions.Count);
                        foreach (ITransition transition in transitions)
                        {
                            writer.Write(transition.Data.TargetStepReference.Id.ToByteArray());
                            writer.Write(transition.Data.Name ?? string.Empty);
                        }
                    }
                }

                writer.Flush();
                buffer.Position = 0;
                return Convert.ToBase64String(hash.ComputeHash(buffer));
            }
        }

        /// <summary>Reads step positions and dimensions for the document's current authoring model.</summary>
        /// <param name="document">The document to inspect.</param>
        /// <returns>Layouts indexed by step ID.</returns>
        public static IReadOnlyDictionary<Guid, AuthoringStepLayout> ReadStepLayout(ProcessAuthoringDocument document)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            var result = new Dictionary<Guid, AuthoringStepLayout>();
            foreach (IChapter chapter in Elements(document.Process).OfType<IChapter>())
            {
                foreach (IStep step in chapter.Data.Steps.Where(candidate => candidate != null))
                {
                    Vector2 position = step.StepMetadata?.Position ?? Vector2.zero;
                    bool measured = ProcessGraphViewWindow.TryReadStepSize(document.Process, step, out Vector2 size);
                    if (!measured)
                    {
                        size = EstimateStepSize(step);
                    }

                    result.Add(step.Id, new AuthoringStepLayout(chapter.Id, position, document.SavedPosition(step.Id),
                        size, measured));
                }
            }

            return result;
        }

        private static Vector2 EstimateStepSize(IStep step)
        {
            var outputs = step.Data.Transitions?.Data.Transitions;
            bool nested = step.Data.Behaviors?.Data.Behaviors.Any(behavior =>
                behavior is ExecuteChapterBehavior || behavior is ExecuteChaptersBehavior) == true;
            string stepType = step.StepMetadata?.StepType;
            float width = stepType == "endChapter" ? 135 : stepType == "randomBranch" ? 235 : 195;
            float height = stepType == "endChapter" ? 120 : nested ? 95 : 70;
            if (outputs != null)
            {
                height += Math.Max(0, outputs.Count - 1) * 25;
                foreach (ITransition transition in outputs)
                {
                    string label = string.IsNullOrEmpty(transition.Data.Name)
                        ? transition.Data.TargetStepReference.Entity?.Data.Name : transition.Data.Name;
                    if (label != null)
                    {
                        width = Math.Max(width, 70 + Math.Min(label.Length, 27) * 6);
                    }
                }
            }

            width = Math.Max(width, 36 + (step.Data.Name?.Length ?? 0) * 6);
            return new Vector2(width, height);
        }

        /// <summary>Enumerates the persisted process elements, including nested chapters and behaviors.</summary>
        /// <param name="process">The process to traverse.</param>
        /// <returns>The persisted elements.</returns>
        public static IEnumerable<IEntity> Elements(IProcess process) => PefProcessMapper.Shared.Walk(process);

        /// <summary>Returns the persisted display name of an element.</summary>
        /// <param name="entity">The element to inspect.</param>
        /// <returns>The element's persisted name.</returns>
        public static string Name(IEntity entity) => PefProcessMapper.Shared.NameOf(((IDataOwner)entity).Data);

        /// <summary>Returns a snapshot of the type and persisted parameters for a behavior or condition.</summary>
        /// <param name="entity">The behavior or condition to inspect.</param>
        /// <returns>The parameter snapshot and any diagnostics.</returns>
        public static AuthoringParameterSnapshot ReadParameters(IEntity entity)
        {
            if (entity is FallbackBehavior behavior)
            {
                return new AuthoringParameterSnapshot(behavior.TypeKey, false, (IReadOnlyDictionary<string, object>)Unpack(behavior.Parameters), Array.Empty<string>());
            }

            if (entity is FallbackCondition condition)
            {
                return new AuthoringParameterSnapshot(condition.TypeKey, false, (IReadOnlyDictionary<string, object>)Unpack(condition.Parameters), Array.Empty<string>());
            }

            PefValueContext context = Context();
            context.Registry.TryGetKey(entity.GetType(), out string key);
            bool supported = ProcessAuthoringCatalogue.IsSupported(entity.GetType());
            var parameters = new Dictionary<string, object>(StringComparer.Ordinal);
            var diagnostics = new List<string>();
            if (supported)
            {
                var data = ((IDataOwner)entity).Data;
                foreach (PefParameterMember parameter in PefParameterCatalogue.Of(data.GetType()).Members)
                {
                    try
                    {
                        int previous = context.Messages.Count;
                        parameters[parameter.Name] = Unpack(PefMemberValues.ToNode(parameter, data, parameter.Get(data), parameter.Name, context));
                        foreach (PefMessage message in context.Messages.Skip(previous))
                        {
                            diagnostics.Add($"'{parameter.Name}': {message.Text}");
                        }
                    }
                    catch (Exception exception)
                    {
                        diagnostics.Add($"'{parameter.Name}': {exception.Message}");
                    }
                }
            }

            return new AuthoringParameterSnapshot(key, supported, supported ? parameters : null, diagnostics.AsReadOnly());
        }

        /// <summary>
        /// Builds an edit from persisted value data: strings, booleans, long integers, doubles,
        /// lists of values, and maps with string keys. Pass null to clear a nullable parameter.
        /// Native callers can pass an already typed value directly to ProcessAuthoringOperations.SetParameter.
        /// </summary>
        /// <param name="entity">The element to edit.</param>
        /// <param name="name">The parameter name.</param>
        /// <param name="value">The persisted value to convert.</param>
        /// <param name="elements">Process elements indexed by ID for resolving references.</param>
        /// <returns>A reversible parameter edit.</returns>
        public static ProcessAuthoringOperation SetParameterFromData(IEntity entity, string name, object value,
            IReadOnlyDictionary<Guid, IEntity> elements)
        {
            PefParameterMember parameter = Parameter(entity, name);
            try
            {
                PefValueContext context = Context(elements);
                object typed = value == null ? null :
                    PefMemberValues.FromNode(parameter, Pack(value, entity.GetType(), context.Registry), name, context);
                return ProcessAuthoringOperations.SetParameter(entity, name, typed);
            }
            catch (PefValueException exception)
            {
                throw new ProcessAuthoringParameterException(
                    new ProcessAuthoringDiagnostic(entity.Id, name, exception.Kind.ToString(), exception.Message));
            }
        }

        /// <summary>Replaces a scene reference parameter with one existing group GUID.</summary>
        /// <param name="entity">The element to edit.</param>
        /// <param name="name">The scene reference parameter name.</param>
        /// <param name="groupId">The ID of the existing group.</param>
        /// <returns>A reversible parameter edit.</returns>
        public static ProcessAuthoringOperation BindGroup(IEntity entity, string name, Guid groupId)
        {
            ProcessAuthoringSceneOperations.RequireGroup(groupId);
            var reference = EmptySceneReference(Parameter(entity, name));
            reference.ResetGuids(new[] { groupId });
            return ProcessAuthoringOperations.SetParameter(entity, name, reference);
        }

        /// <summary>Builds an operation that sets up the target for the named scene parameter when applied.</summary>
        /// <param name="entity">The element containing the parameter.</param>
        /// <param name="name">The scene reference parameter name.</param>
        /// <param name="target">The scene object to fix.</param>
        /// <returns>A scene operation that adds the required capability.</returns>
        public static ProcessAuthoringOperation FixIt(IEntity entity, string name, GameObject target) =>
            ProcessAuthoringSceneOperations.FixIt(target, EmptySceneReference(Parameter(entity, name)).GetReferenceType());

        /// <summary>Builds a reversible scene-binding edit for a named parameter, including an initially empty reference.</summary>
        /// <param name="entity">The element to edit.</param>
        /// <param name="name">The scene reference parameter name.</param>
        /// <param name="targets">The scene objects to bind.</param>
        /// <returns>A reversible binding operation.</returns>
        public static ProcessAuthoringOperation Bind(IEntity entity, string name, IEnumerable<GameObject> targets)
        {
            PefParameterMember parameter = Parameter(entity, name);
            GameObject[] objects = targets?.ToArray() ?? throw new ArgumentNullException(nameof(targets));
            var data = ((IDataOwner)entity).Data;
            ProcessSceneReferenceBase sample = EmptySceneReference(parameter);
            if (!sample.AllowMultipleValues && objects.Length > 1)
            {
                throw new ArgumentException($"Parameter '{name}' accepts a single scene object.");
            }

            var history = new Stack<(ProcessAuthoringOperation Initialize, ProcessAuthoringOperation Bind)>();
            return new ProcessAuthoringOperation($"Bind {name}", () =>
            {
                history.Push((null, null));
                ProcessAuthoringOperation initialize = null;
                var reference = (ProcessSceneReferenceBase)parameter.Get(data);
                if (reference == null)
                {
                    reference = EmptySceneReference(parameter);
                    initialize = ProcessAuthoringOperations.SetParameter(entity, name, reference);
                    history.Pop();
                    history.Push((initialize, null));
                    initialize.Apply();
                }

                var bind = ProcessAuthoringSceneOperations.Bind(reference, objects);
                history.Pop();
                history.Push((initialize, bind));
                bind.Apply();
            }, () =>
            {
                if (history.Count > 0)
                {
                    var attempt = history.Pop();
                    attempt.Bind?.Undo();
                    attempt.Initialize?.Undo();
                }
            });
        }

        private static ProcessSceneReferenceBase EmptySceneReference(PefParameterMember parameter)
        {
            if (!typeof(ProcessSceneReferenceBase).IsAssignableFrom(parameter.ValueType))
            {
                throw new ArgumentException($"Parameter '{parameter.Name}' does not hold a scene reference.");
            }
            return (ProcessSceneReferenceBase)Context().FromNode(PefNode.Sequence(), parameter.ValueType, parameter.Name);
        }

        private static PefParameterMember Parameter(IEntity entity, string name)
        {
            if (!ProcessAuthoringCatalogue.IsSupported(entity.GetType()))
            {
                throw new ArgumentException($"Element '{entity.Id:D}' has unsupported type '{entity.GetType().Name}'.");
            }
            PefParameterSet set = PefParameterCatalogue.Of(((IDataOwner)entity).Data.GetType());
            set.ThrowIfMalformed();
            return set.TryFind(name, out PefParameterMember member) ? member :
                throw new ArgumentException($"'{name}' is not a persisted parameter on '{entity.GetType().Name}'.");
        }

        private static PefValueContext Context(IReadOnlyDictionary<Guid, IEntity> elements = null) =>
            new PefValueContext(PefValueConverters.Standard(PefRuntimeValueConverters.All()),
                ProcessSerializerV5.GetDefaultRegistry(), new PefParameterObjectMapper(),
                elements == null ? null : new PefEntityLookup(elements), new PefAssetResourceLocator());

        private static PefNode Pack(object value, Type owner, ProcessTypeRegistry registry)
        {
            switch (value)
            {
                case IReadOnlyDictionary<string, object> properties:
                    PefNode mapping = PefNode.Mapping();
                    foreach (var property in properties)
                    {
                        if (property.Key == PefValueConverters.TypeKey &&
                            (!(property.Value is string key) || !registry.TryGetType(key, out Type type) ||
                                type.Assembly != typeof(IProcess).Assembly && type.Assembly != owner.Assembly))
                        {
                            throw new ArgumentException($"Unsupported parameter type key '{property.Value}'. Use a built-in value type.");
                        }
                        mapping.Add(property.Key, Pack(property.Value, owner, registry));
                    }
                    return mapping;
                case IReadOnlyList<object> values:
                    PefNode sequence = PefNode.Sequence();
                    foreach (object item in values)
                    {
                        sequence.Add(Pack(item, owner, registry));
                    }
                    return sequence;
                case string text: return PefNode.Text(text);
                case bool flag: return PefNode.Bool(flag);
                case long integer: return PefNode.Integer(integer);
                case double number: return PefValueConverters.FloatNode(number, "value");
                default:
                    throw new ArgumentException($"'{value?.GetType().Name ?? "null"}' is not a supported persisted value. Omit optional nested keys.");
            }
        }

        internal static object Unpack(PefNode node)
        {
            switch (node?.Kind)
            {
                case PefNodeKind.Mapping:
                    var properties = new Dictionary<string, object>(StringComparer.Ordinal);
                    for (int index = 0; index < node.Keys.Count; index++)
                    {
                        properties.Add(node.Keys[index], Unpack(node.ValueAt(index)));
                    }
                    return new System.Collections.ObjectModel.ReadOnlyDictionary<string, object>(properties);
                case PefNodeKind.Sequence: return Array.AsReadOnly(node.Items.Select(Unpack).ToArray());
                case PefNodeKind.Text: return node.AsText;
                case PefNodeKind.Boolean: return node.AsBool;
                case PefNodeKind.Integer: return node.AsInteger;
                case PefNodeKind.Float: return node.AsFloat;
                default: return null;
            }
        }
    }

    /// <summary>A detached snapshot of a step's position and dimensions in the process editor.</summary>
    public sealed class AuthoringStepLayout
    {
        internal AuthoringStepLayout(Guid chapterId, Vector2 position, Vector2? savedPosition,
            Vector2 size, bool sizeMeasured)
        {
            ChapterId = chapterId;
            Position = position;
            SavedPosition = savedPosition;
            Size = size;
            SizeMeasured = sizeMeasured;
        }

        public Guid ChapterId { get; }
        public Vector2 Position { get; }
        public Vector2? SavedPosition { get; }
        public Vector2 Size { get; }
        public bool SizeMeasured { get; }
    }

    /// <summary>A detached snapshot of an element's type key and parameter data.</summary>
    public sealed class AuthoringParameterSnapshot
    {
        internal AuthoringParameterSnapshot(string typeKey, bool supported, IReadOnlyDictionary<string, object> values,
            IReadOnlyList<string> diagnostics)
        {
            TypeKey = typeKey;
            Supported = supported;
            Values = values;
            Diagnostics = diagnostics;
        }

        public string TypeKey { get; }
        public bool Supported { get; }
        public IReadOnlyDictionary<string, object> Values { get; }
        public IReadOnlyList<string> Diagnostics { get; }
    }
}
