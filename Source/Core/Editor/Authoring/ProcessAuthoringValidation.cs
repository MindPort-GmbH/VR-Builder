// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Cloning;
using VRBuilder.Core.Conditions;
using VRBuilder.Core.SceneObjects;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;
using VRBuilder.Core.UI.SelectableValues;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>An authoring problem and the information needed to locate and correct it.</summary>
    public sealed class ProcessAuthoringDiagnostic
    {
        /// <summary>Creates a diagnostic for an element or one of its persisted parameters.</summary>
        /// <param name="elementId">The ID of the affected element.</param>
        /// <param name="parameter">The affected parameter name, if applicable.</param>
        /// <param name="code">The diagnostic code.</param>
        /// <param name="message">The diagnostic message.</param>
        public ProcessAuthoringDiagnostic(Guid elementId, string parameter, string code, string message)
        {
            ElementId = elementId;
            Parameter = parameter;
            Code = code;
            Message = message;
        }

        public Guid ElementId { get; }
        public string Parameter { get; }
        public string Code { get; }
        public string Message { get; }
    }

    /// <summary>Checks native authoring values and diagnoses incomplete or invalid process configurations.</summary>
    public static class ProcessAuthoringValidation
    {
        private static readonly Dictionary<Assembly, Func<IEntity, IEnumerable<ProcessAuthoringDiagnostic>>> Extensions =
            new Dictionary<Assembly, Func<IEntity, IEnumerable<ProcessAuthoringDiagnostic>>>();

        /// <summary>Registers a package's configuration checks on the Unity editor thread.</summary>
        /// <param name="assembly">The assembly supplying the checks.</param>
        /// <param name="validate">The validation function to invoke for each applicable entity.</param>
        public static void RegisterExtension(Assembly assembly, Func<IEntity, IEnumerable<ProcessAuthoringDiagnostic>> validate)
        {
            Extensions[assembly ?? throw new ArgumentNullException(nameof(assembly))] =
                validate ?? throw new ArgumentNullException(nameof(validate));
        }

        /// <summary>Validates a process and its scene references against the loaded scenes on the Unity editor thread.</summary>
        /// <param name="process">The process to validate.</param>
        /// <returns>The diagnostics found during validation.</returns>
        public static IReadOnlyList<ProcessAuthoringDiagnostic> Validate(IProcess process)
        {
            if (process == null)
            {
                throw new ArgumentNullException(nameof(process));
            }

            var diagnostics = new List<ProcessAuthoringDiagnostic>();
            IEntity[] entities;
            try
            {
                entities = PefProcessMapper.Shared.Walk(process).ToArray();
            }
            catch (PefMappingException exception)
            {
                diagnostics.Add(new ProcessAuthoringDiagnostic(process.Id, null, exception.Kind.ToString(), exception.Detail));
                return diagnostics.AsReadOnly();
            }

            var context = ValueContext();
            var descriptions = new Dictionary<Type, ProcessAuthoringTypeDescriptor>();
            var sceneObjects = new Lazy<ILookup<Guid, ProcessSceneObject>>(SceneObjectsByGuid);
            var topLevelChapters = new HashSet<Guid>(process.Data.Chapters.Select(chapter => chapter.Id));
            foreach (IEntity entity in entities)
            {
                if (entity is IChapter chapter)
                {
                    AddChapterReadinessDiagnostics(chapter, topLevelChapters, diagnostics);
                }

                Type type = entity.GetType();
                if (!descriptions.TryGetValue(type, out ProcessAuthoringTypeDescriptor description))
                {
                    description = Describe(type, context.Registry);
                    descriptions.Add(type, description);
                }

                if (description != null)
                {
                    ValidateParameters(entity, description, context, sceneObjects, diagnostics);
                }

                if (entity is ObjectInColliderCondition collider && collider.Data.TargetObjects != null)
                {
                    Guid[] guids = collider.Data.TargetObjects.Guids.Distinct().ToArray();
                    if (guids.Length > 0 && guids.All(guid => sceneObjects.Value[guid].Any()))
                    {
                        int count = guids.SelectMany(guid => sceneObjects.Value[guid]).Distinct().Count();
                        if (collider.Data.ObjectsRequiredInTrigger > count)
                        {
                            diagnostics.Add(new ProcessAuthoringDiagnostic(entity.Id, nameof(collider.Data.ObjectsRequiredInTrigger),
                                "InsufficientColliderTargets", $"The required object count exceeds the {count} distinct bound objects. Bind more objects or reduce the count."));
                        }
                    }
                }

                if (entity is GoToChapterBehavior jump && jump.Data.ChapterReference.Id != Guid.Empty &&
                    !topLevelChapters.Contains(jump.Data.ChapterReference.Id))
                {
                    diagnostics.Add(new ProcessAuthoringDiagnostic(entity.Id, "Chapter", "InvalidChapterDestination",
                        "Set Chapter to an existing top-level chapter in this process."));
                }

                if (entity is LoadSceneBehavior loadScene && !string.IsNullOrWhiteSpace(loadScene.Data.ScenePath) &&
                    UnityEngine.SceneManagement.SceneUtility.GetBuildIndexByScenePath(loadScene.Data.ScenePath) < 0)
                {
                    diagnostics.Add(new ProcessAuthoringDiagnostic(entity.Id, nameof(loadScene.Data.ScenePath), "InvalidScenePath",
                        "Set ScenePath to the asset path of a scene enabled in the active build settings."));
                }

                foreach (Func<IEntity, IEnumerable<ProcessAuthoringDiagnostic>> validate in Extensions.Values)
                {
                    diagnostics.AddRange(validate(entity));
                }
            }

            return diagnostics.AsReadOnly();
        }

        private static void AddChapterReadinessDiagnostics(IChapter chapter, HashSet<Guid> topLevelChapters,
            List<ProcessAuthoringDiagnostic> diagnostics)
        {
            if (chapter.Data.FirstStep == null)
            {
                return;
            }

            var steps = chapter.Data.Steps.Where(step => step != null).ToDictionary(step => step.Id);
            var pending = new Stack<IStep>();
            var visited = new HashSet<Guid>();
            pending.Push(chapter.Data.FirstStep);
            while (pending.Count > 0)
            {
                IStep step = pending.Pop();
                if (!visited.Add(step.Id) || HasChapterJump(step, topLevelChapters))
                {
                    continue;
                }

                var transitions = step.Data.Transitions?.Data?.Transitions;
                if (transitions == null || !transitions.Any(transition => transition != null))
                {
                    diagnostics.Add(new ProcessAuthoringDiagnostic(step.Id, null, "MissingOutgoingTransition",
                        "Add an outgoing transition or configure a chapter jump so this step can finish."));
                    continue;
                }

                foreach (ITransition transition in transitions)
                {
                    if (transition != null && steps.TryGetValue(transition.Data.TargetStepReference.Id, out IStep target))
                    {
                        pending.Push(target);
                    }
                }
            }
        }

        private static bool HasChapterJump(IStep step, HashSet<Guid> topLevelChapters)
        {
            var behaviors = step.Data.Behaviors?.Data?.Behaviors;
            if (behaviors == null)
            {
                return false;
            }

            var pending = new Stack<IBehavior>(behaviors);
            var visited = new HashSet<Guid>();
            while (pending.Count > 0)
            {
                IBehavior behavior = pending.Pop();
                if (behavior == null || !visited.Add(behavior.Id))
                {
                    continue;
                }

                if (behavior is GoToChapterBehavior jump && topLevelChapters.Contains(jump.Data.ChapterReference.Id))
                {
                    return true;
                }

                if (behavior is BehaviorSequence sequence)
                {
                    foreach (IBehavior child in sequence.Data.Behaviors)
                    {
                        pending.Push(child);
                    }
                }
            }

            return false;
        }

        internal static void RequireValidValue(IEntity entity, PefParameterMember parameter, object value)
        {
            var context = ValueContext();
            ProcessAuthoringParameterDescriptor descriptor = Describe(entity.GetType(), context.Registry)
                ?.Parameters.FirstOrDefault(item => item.Name == parameter.Name);
            var error = ValidateValue(entity, parameter, descriptor, value, context);
            if (error != null)
            {
                throw new ProcessAuthoringParameterException(error);
            }
        }

        private static void ValidateParameters(IEntity entity, ProcessAuthoringTypeDescriptor description, PefValueContext context,
            Lazy<ILookup<Guid, ProcessSceneObject>> sceneObjects, List<ProcessAuthoringDiagnostic> diagnostics)
        {
            var data = ((IDataOwner)entity).Data;
            PefParameterSet members = PefParameterCatalogue.Of(data.GetType());
            foreach (ProcessAuthoringParameterDescriptor descriptor in description.Parameters)
            {
                if (!members.TryFind(descriptor.Name, out PefParameterMember member))
                {
                    continue;
                }

                object value = member.Get(data);
                ProcessAuthoringDiagnostic invalid = ValidateValue(entity, member, descriptor, value, context);
                if (invalid != null)
                {
                    diagnostics.Add(invalid);
                    continue;
                }

                bool required = descriptor.IsRequired == true ||
                    entity is ConfettiBehavior confetti && !confetti.Data.IsAboveUser &&
                    member.Name == nameof(ConfettiBehavior.EntityData.ConfettiPosition);
                if (descriptor.SceneCapability != null)
                {
                    ValidateSceneReference(entity.Id, member.Name, value as ProcessSceneReferenceBase, required, sceneObjects, diagnostics);
                    continue;
                }

                if (required && IsMissing(value))
                {
                    diagnostics.Add(new ProcessAuthoringDiagnostic(entity.Id, member.Name, "RequiredParameter",
                        $"Supply a value for '{member.Name}'."));
                    continue;
                }

                switch (value)
                {
                    case ProcessVariableSelectableValue<float> number when !number.IsFirstValueSelected:
                        ValidateSceneReference(entity.Id, member.Name + ".SecondValue", number.SecondValue, true, sceneObjects, diagnostics);
                        break;
                    case ProcessVariableSelectableValue<bool> boolean when !boolean.IsFirstValueSelected:
                        ValidateSceneReference(entity.Id, member.Name + ".SecondValue", boolean.SecondValue, true, sceneObjects, diagnostics);
                        break;
                    case ProcessVariableSelectableValue<string> text when !text.IsFirstValueSelected:
                        ValidateSceneReference(entity.Id, member.Name + ".SecondValue", text.SecondValue, true, sceneObjects, diagnostics);
                        break;
                }
            }
        }

        private static ProcessAuthoringDiagnostic ValidateValue(IEntity entity, PefParameterMember parameter,
            ProcessAuthoringParameterDescriptor descriptor, object value, PefValueContext context)
        {
            Guid id = entity.Id;
            string name = parameter.Name;
            if (value == null)
            {
                return null;
            }

            if (value is ProcessSceneReferenceBase reference && !reference.AllowMultipleValues && reference.Guids.Count > 1)
            {
                return new ProcessAuthoringDiagnostic(id, name, "SceneReferenceCardinality",
                    $"'{name}' accepts a single scene reference. Keep one GUID.");
            }

            try
            {
                // Checking through the value converters also checks numbers inside vectors, curves, and other persisted values.
                PefNode node = context.ToNode(value, parameter.ValueType, name);
                if (node?.Kind == PefNodeKind.Float || node?.Kind == PefNodeKind.Integer)
                {
                    double number = node.Kind == PefNodeKind.Float ? node.AsFloat : node.AsInteger;
                    if (entity is ObjectInColliderCondition && name == nameof(ObjectInColliderCondition.EntityData.ObjectsRequiredInTrigger)
                        && number != Math.Floor(number))
                    {
                        return new ProcessAuthoringDiagnostic(id, name, "WholeObjectCount", "Set the required object count to a whole number.");
                    }

                    if (number < descriptor?.Minimum)
                    {
                        return new ProcessAuthoringDiagnostic(id, name, "BelowMinimum",
                            $"Set '{name}' to at least {descriptor.Minimum.Value:G}.");
                    }

                    if (number > descriptor?.Maximum)
                    {
                        return new ProcessAuthoringDiagnostic(id, name, "AboveMaximum",
                            $"Set '{name}' to at most {descriptor.Maximum.Value:G}.");
                    }
                }

                if (descriptor?.AllowedValues.Count > 0 && !IsAllowed(descriptor, node))
                {
                    return InvalidChoice(id, descriptor);
                }
            }
            catch (PefValueException exception)
            {
                if (parameter.ValueType.IsEnum && descriptor?.AllowedValues.Count > 0)
                {
                    return InvalidChoice(id, descriptor);
                }

                return new ProcessAuthoringDiagnostic(id, name, exception.Kind.ToString(), exception.Message);
            }

            return null;
        }

        private static bool IsAllowed(ProcessAuthoringParameterDescriptor parameter, PefNode node)
        {
            if (node?.Kind == PefNodeKind.Mapping && node.TryGet(PefValueConverters.TypeKey, out PefNode typeKey))
            {
                node = typeKey;
            }

            return node?.Kind == PefNodeKind.Text &&
                (parameter.AllowedValues.Contains(node.AsText, StringComparer.Ordinal) ||
                 parameter.ValueType.IsDefined(typeof(FlagsAttribute), false) &&
                 node.AsText.Split(',').All(name => parameter.AllowedValues.Contains(name.Trim(), StringComparer.Ordinal)));
        }

        private static ProcessAuthoringDiagnostic InvalidChoice(Guid id, ProcessAuthoringParameterDescriptor parameter) =>
            new ProcessAuthoringDiagnostic(id, parameter.Name, "InvalidAllowedValue",
                $"Set '{parameter.Name}' to an allowed value: {string.Join(", ", parameter.AllowedValues)}.");

        private static void ValidateSceneReference(Guid id, string name, ProcessSceneReferenceBase reference, bool required,
            Lazy<ILookup<Guid, ProcessSceneObject>> sceneObjects, List<ProcessAuthoringDiagnostic> diagnostics)
        {
            if (reference == null || reference.IsEmpty())
            {
                if (required)
                {
                    diagnostics.Add(new ProcessAuthoringDiagnostic(id, name, "RequiredSceneReference",
                        $"Bind a scene object to '{name}' with the capability listed in the catalogue."));
                }

                return;
            }

            Type capability = reference.GetReferenceType();
            foreach (Guid guid in reference.Guids.Distinct())
            {
                var targets = sceneObjects.Value[guid];
                if (!targets.Any())
                {
                    diagnostics.Add(new ProcessAuthoringDiagnostic(id, name, "UnresolvedSceneReference",
                        $"Scene GUID '{guid:D}' was not found. Load the referenced scene or rebind '{name}'."));
                }
                else if (targets.Any(target => !capability.IsInstanceOfType(target) && !target.CheckHasProperty(capability)))
                {
                    diagnostics.Add(new ProcessAuthoringDiagnostic(id, name, "MissingSceneCapability",
                        $"Use the 'fixIt' edit to add '{capability.Name}' to the objects for scene GUID '{guid:D}', or rebind '{name}'."));
                }
            }
        }

        private static bool IsMissing(object value) =>
            value == null || value is string text && string.IsNullOrWhiteSpace(text) ||
            value is ICollection collection && collection.Count == 0 ||
            value is EntityReference reference && reference.ReferencedId == Guid.Empty ||
            value is UnityEngine.Object asset && asset == null;

        private static ILookup<Guid, ProcessSceneObject> SceneObjectsByGuid() =>
            UnityEngine.Object.FindObjectsByType<ProcessSceneObject>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(item => item.gameObject.scene.IsValid() && item.gameObject.scene.isLoaded)
                .SelectMany(item => item.Guids.Prepend(item.Guid).Where(guid => guid != Guid.Empty).Distinct()
                    .Select(guid => (guid, item)))
                .ToLookup(pair => pair.guid, pair => pair.item);

        private static ProcessAuthoringTypeDescriptor Describe(Type type, ProcessTypeRegistry registry) =>
            registry.TryGetKey(type, out string key) ? ProcessAuthoringCatalogue.Describe(key) : null;

        private static PefValueContext ValueContext() =>
            new PefValueContext(PefValueConverters.Standard(PefRuntimeValueConverters.All()),
                ProcessSerializerV5.GetDefaultRegistry(), new PefParameterObjectMapper());
    }

    /// <summary>An invalid persisted parameter and its actionable diagnostic.</summary>
    public sealed class ProcessAuthoringParameterException : ArgumentException
    {
        internal ProcessAuthoringParameterException(ProcessAuthoringDiagnostic diagnostic) : base(diagnostic.Message)
        {
            Diagnostic = diagnostic;
        }

        public ProcessAuthoringDiagnostic Diagnostic { get; }
    }
}
