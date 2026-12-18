// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Cloning;
using VRBuilder.Core.Conditions;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.Editor.UI.GraphView.Windows;
using VRBuilder.Core.Entities.Factories;
using VRBuilder.Core.EntityOwners;
using VRBuilder.Core.Serialization.Pef;
using VRBuilder.Core.Serialization;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>Creates native process entities and reversible edits for an authoring transaction.</summary>
    public static class ProcessAuthoringOperations
    {
        /// <summary>Creates a detached process with the native default chapter.</summary>
        /// <param name="name">The name of the new element.</param>
        /// <returns>The new process.</returns>
        public static IProcess CreateProcess(string name)
        {
            IProcess process = EntityFactory.CreateProcess(RequireName(name));
            InitializeOwnership(process);
            return process;
        }

        /// <summary>Creates an unattached chapter.</summary>
        /// <param name="name">The name of the new element.</param>
        /// <returns>The new chapter.</returns>
        public static IChapter CreateChapter(string name) => EntityFactory.CreateChapter(RequireName(name));

        /// <summary>Creates an unattached step with one unconditional terminal transition. Configure or remove that transition before adding alternatives.</summary>
        /// <param name="name">The name of the new element.</param>
        /// <returns>The new step.</returns>
        public static IStep CreateStep(string name) => EntityFactory.CreateStep(RequireName(name), new Vector2(PefProcessStore.GridSize, 0));

        /// <summary>Creates an unattached transition.</summary>
        /// <returns>The new transition.</returns>
        public static ITransition CreateTransition() => EntityFactory.CreateTransition();

        /// <summary>Creates an unattached supported behavior or condition from its process type key.</summary>
        /// <param name="key">The key that identifies the behavior or condition in saved process files. Use <see cref="ProcessAuthoringCatalogue.List"/> to find supported keys.</param>
        /// <returns>The new entity.</returns>
        public static IEntity CreateEntity(string key)
        {
            Type type = ProcessAuthoringCatalogue.ResolveType(key);
            if (type == null)
            {
                throw new ArgumentException($"'{key}' is not a supported behavior or condition type key.", nameof(key));
            }

            return (IEntity)PefProcessMapper.Shared.CreateInstance(type);
        }

        /// <summary>Renames a process, chapter or step.</summary>
        /// <param name="entity">The process element being edited.</param>
        /// <param name="name">The name to assign.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation Rename(IEntity entity, string name)
        {
            Require(entity, nameof(entity));
            RequireName(name);
            if (!(entity is IProcess || entity is IChapter || entity is IStep) || !(Data(entity) is IRenameableData data))
            {
                throw new ArgumentException("Only a process, chapter or step can be renamed.", nameof(entity));
            }

            return Operation("Rename process element", edit => Change(edit, () => data.Name, data.SetName, name), entity);
        }

        /// <summary>Sets the step description stored in the process file.</summary>
        /// <param name="step">The step involved in the edit.</param>
        /// <param name="description">The description to store.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation SetStepDescription(IStep step, string description)
        {
            Require(step, nameof(step));
            return Operation("Set step description", edit =>
                Change(edit, () => step.Data.Description, value => step.Data.Description = value, description));
        }

        /// <summary>Inserts a chapter into a process. An index of -1 appends it.</summary>
        /// <param name="process">The process being edited.</param>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <param name="index">The zero-based index; -1 appends when supported.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation AddChapter(IProcess process, IChapter chapter, int index = -1)
        {
            Require(process, nameof(process));
            return Insert(process, () => process.Data.Chapters, chapter, index, "Add chapter");
        }

        /// <summary>Removes a chapter whose subtree has no incoming references from the remaining process.</summary>
        /// <param name="process">The process being edited.</param>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation RemoveChapter(IProcess process, IChapter chapter)
        {
            Require(process, nameof(process));
            return Remove(process, () => process.Data.Chapters, chapter, "Remove chapter");
        }

        /// <summary>Moves a chapter to its final zero-based index.</summary>
        /// <param name="process">The process being edited.</param>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <param name="index">The final zero-based index.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation MoveChapter(IProcess process, IChapter chapter, int index)
        {
            Require(process, nameof(process));
            return Move(process, () => process.Data.Chapters, chapter, index, "Move chapter");
        }

        /// <summary>Inserts a step into a chapter. An index of -1 appends it.</summary>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <param name="step">The step involved in the edit.</param>
        /// <param name="index">The zero-based index; -1 appends when supported.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation AddStep(IChapter chapter, IStep step, int index = -1)
        {
            Require(chapter, nameof(chapter));
            return Insert(chapter, () => chapter.Data.Steps, step, index, "Add step");
        }

        /// <summary>
        /// Removes a step. An optional replacement in the same chapter receives its incoming transitions and entry point.
        /// With no replacement an entry point or editor selection that refers to the removed step is cleared.
        /// </summary>
        /// <param name="chapter">The chapter containing the step.</param>
        /// <param name="step">The step to remove.</param>
        /// <param name="replacement">The step to receive references, or null.</param>
        /// <returns>A reversible operation that removes the step.</returns>
        public static ProcessAuthoringOperation RemoveStep(IChapter chapter, IStep step, IStep replacement = null)
        {
            Require(chapter, nameof(chapter));
            Require(step, nameof(step));
            if (ReferenceEquals(step, replacement))
            {
                throw new ArgumentException("Choose a different replacement step.", nameof(replacement));
            }

            return Remove(chapter, () => chapter.Data.Steps, step, "Remove step", edit =>
            {
                if (replacement != null)
                {
                    FindIndex(chapter.Data.Steps, replacement);
                    foreach (IStep source in chapter.Data.Steps.Where(candidate => !ReferenceEquals(candidate, step)))
                    {
                        foreach (ITransition transition in source.Data.Transitions.Data.Transitions)
                        {
                            if (transition.Data.TargetStepReference.Id == step.Id)
                            {
                                SetTarget(edit, transition.Data.TargetStepReference, replacement);
                            }
                        }
                    }
                }

                if (ReferenceEquals(chapter.Data.FirstStep, step))
                {
                    Change(edit, () => chapter.Data.FirstStep, value => chapter.Data.FirstStep = value, replacement);
                }

                ChapterMetadata metadata = chapter.ChapterMetadata;
                if (metadata != null && ReferenceEquals(metadata.LastSelectedStep, step))
                {
                    Change(edit, () => metadata.LastSelectedStep, value => metadata.LastSelectedStep = value, replacement);
                }
            });
        }

        /// <summary>Moves a step to its final zero-based index within its chapter.</summary>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <param name="step">The step involved in the edit.</param>
        /// <param name="index">The final zero-based index.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation MoveStep(IChapter chapter, IStep step, int index)
        {
            Require(chapter, nameof(chapter));
            return Move(chapter, () => chapter.Data.Steps, step, index, "Move step");
        }

        /// <summary>
        /// Positions steps at chapter-local canvas coordinates. Positive Y points down.
        /// </summary>
        /// <param name="process">The process containing the steps.</param>
        /// <param name="destinations">The destination positions keyed by step identifier.</param>
        /// <returns>A reversible operation that moves the steps.</returns>
        public static ProcessAuthoringOperation MoveStepPositions(IProcess process,
            IReadOnlyDictionary<Guid, Vector2> destinations)
        {
            Require(process, nameof(process));
            Require(destinations, nameof(destinations));
            var requested = destinations.ToDictionary(pair => pair.Key, pair => pair.Value);
            if (requested.Count == 0)
            {
                throw new ArgumentException("Supply at least one step position.", nameof(destinations));
            }

            return Operation("Move step positions", edit =>
            {
                if (requested.Values.Any(position => float.IsNaN(position.x) || float.IsNaN(position.y) ||
                    float.IsInfinity(position.x) || float.IsInfinity(position.y)))
                {
                    throw new ArgumentOutOfRangeException(nameof(destinations), "Step positions must have finite coordinates.");
                }

                var steps = ProcessAuthoringModel.Elements(process).OfType<IChapter>()
                    .SelectMany(chapter => chapter.Data.Steps).Where(step => step != null)
                    .ToDictionary(step => step.Id);
                foreach (Guid id in requested.Keys)
                {
                    if (!steps.ContainsKey(id))
                    {
                        throw new ArgumentException($"Step {id:D} does not belong to the process.", nameof(destinations));
                    }
                }

                Guid[] stepIds = requested.Keys.ToArray();
                void Refresh() => ProcessGraphViewWindow.RefreshStepPositions(process, stepIds);
                edit.Record(() => { }, Refresh);
                foreach (var target in requested)
                {
                    IStep step = steps[target.Key];
                    if (step.StepMetadata == null)
                    {
                        Change(edit, () => step.StepMetadata, value => step.StepMetadata = value, new StepMetadata());
                    }

                    StepMetadata metadata = step.StepMetadata;
                    Change(edit, () => metadata.Position, value => metadata.Position = value, target.Value);
                }
                edit.Record(Refresh, () => { });
            });
        }

        /// <summary>Sets a chapter's entry point, or clears it when the step is null.</summary>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <param name="step">The step involved in the edit.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation SetFirstStep(IChapter chapter, IStep step)
        {
            Require(chapter, nameof(chapter));
            return Operation("Set first step", edit =>
            {
                if (step != null)
                {
                    FindIndex(chapter.Data.Steps, step);
                }

                Change(edit, () => chapter.Data.FirstStep, value => chapter.Data.FirstStep = value, step);
            }, chapter);
        }

        /// <summary>Inserts a supported behavior into a step. An index of -1 appends it.</summary>
        /// <param name="step">The step involved in the edit.</param>
        /// <param name="behavior">The behavior involved in the edit.</param>
        /// <param name="index">The zero-based index; -1 appends when supported.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation AddBehavior(IStep step, IBehavior behavior, int index = -1)
        {
            Require(step, nameof(step));
            RequireSupported(behavior, nameof(behavior));
            return Insert(step.Data.Behaviors, () => step.Data.Behaviors.Data.Behaviors, behavior, index, "Add behavior",
                scope: step);
        }

        /// <summary>Removes a behavior from a step.</summary>
        /// <param name="step">The step involved in the edit.</param>
        /// <param name="behavior">The behavior involved in the edit.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation RemoveBehavior(IStep step, IBehavior behavior)
        {
            Require(step, nameof(step));
            return Remove(step.Data.Behaviors, () => step.Data.Behaviors.Data.Behaviors, behavior, "Remove behavior",
                scope: step);
        }

        /// <summary>Inserts a supported child behavior into a behavior sequence.</summary>
        /// <param name="sequence">The behavior sequence being edited.</param>
        /// <param name="behavior">The behavior involved in the edit.</param>
        /// <param name="index">The zero-based index; -1 appends when supported.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation AddBehavior(BehaviorSequence sequence, IBehavior behavior, int index = -1)
        {
            Require(sequence, nameof(sequence));
            RequireSupported(behavior, nameof(behavior));
            return Insert(sequence, () => sequence.Data.Behaviors, behavior, index, "Add child behavior");
        }

        /// <summary>Removes a child behavior from a behavior sequence.</summary>
        /// <param name="sequence">The behavior sequence being edited.</param>
        /// <param name="behavior">The behavior involved in the edit.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation RemoveBehavior(BehaviorSequence sequence, IBehavior behavior)
        {
            Require(sequence, nameof(sequence));
            return Remove(sequence, () => sequence.Data.Behaviors, behavior, "Remove child behavior");
        }

        /// <summary>Sets or clears the chapter owned by a step-group behavior.</summary>
        /// <param name="behavior">The behavior involved in the edit.</param>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation SetNestedChapter(ExecuteChapterBehavior behavior, IChapter chapter)
        {
            Require(behavior, nameof(behavior));
            return Operation("Set step-group chapter", edit =>
            {
                IChapter previous = behavior.Data.Chapter;
                if (ReferenceEquals(previous, chapter))
                {
                    return;
                }

                if (previous != null)
                {
                    RequireNoIncomingReferences(behavior, Descendants(previous).ToHashSet());
                    Change(edit, () => behavior.Data.Chapter, value => behavior.Data.Chapter = value, null);
                    Change(edit, () => previous.Parent, value => previous.Parent = value, null);
                }

                if (chapter != null)
                {
                    Attach(edit, behavior, chapter);
                    Change(edit, () => behavior.Data.Chapter, value => behavior.Data.Chapter = value, chapter);
                }
            }, behavior);
        }

        /// <summary>Inserts a nested chapter into a parallel chapter behavior with the requested optionality.</summary>
        /// <param name="behavior">The behavior involved in the edit.</param>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <param name="isOptional">Whether the nested chapter is optional.</param>
        /// <param name="index">The zero-based index; -1 appends when supported.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation AddChapter(ExecuteChaptersBehavior behavior, IChapter chapter, bool isOptional = false,
            int index = -1)
        {
            Require(behavior, nameof(behavior));
            Require(chapter, nameof(chapter));
            return Insert(behavior, () => behavior.Data.SubChapters, new SubChapter(chapter, isOptional), index,
                "Add nested chapter", item => item.Chapter);
        }

        /// <summary>Removes a nested chapter and retains its wrapper for Undo.</summary>
        /// <param name="behavior">The behavior involved in the edit.</param>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation RemoveChapter(ExecuteChaptersBehavior behavior, IChapter chapter)
        {
            Require(behavior, nameof(behavior));
            Require(chapter, nameof(chapter));
            return Operation("Remove nested chapter", edit =>
            {
                List<SubChapter> chapters = behavior.Data.SubChapters;
                SubChapter item = FindNestedChapter(chapters, chapter);
                RemoveChild(edit, behavior, chapters, item, chapter);
            }, behavior);
        }

        /// <summary>Moves a nested chapter to its final zero-based position.</summary>
        /// <param name="behavior">The behavior involved in the edit.</param>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <param name="index">The final zero-based index.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation MoveChapter(ExecuteChaptersBehavior behavior, IChapter chapter, int index)
        {
            Require(behavior, nameof(behavior));
            Require(chapter, nameof(chapter));
            RequireIndex(index, false);
            return Operation("Move nested chapter", edit =>
            {
                List<SubChapter> chapters = behavior.Data.SubChapters;
                MoveItem(edit, chapters, FindNestedChapter(chapters, chapter), index);
            }, behavior);
        }

        /// <summary>Changes whether an existing parallel chapter can be skipped.</summary>
        /// <param name="behavior">The behavior involved in the edit.</param>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <param name="isOptional">Whether the nested chapter is optional.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation SetNestedChapterOptional(ExecuteChaptersBehavior behavior, IChapter chapter, bool isOptional)
        {
            Require(behavior, nameof(behavior));
            Require(chapter, nameof(chapter));
            return Operation("Set nested chapter optionality", edit =>
            {
                SubChapter item = FindNestedChapter(behavior.Data.SubChapters, chapter);
                Change(edit, () => item.IsOptional, value => item.IsOptional = value, isOptional);
            }, behavior);
        }

        /// <summary>Inserts a transition into a step. An index of -1 appends it.</summary>
        /// <param name="step">The step involved in the edit.</param>
        /// <param name="transition">The transition involved in the edit.</param>
        /// <param name="index">The zero-based index; -1 appends when supported.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation AddTransition(IStep step, ITransition transition, int index = -1)
        {
            Require(step, nameof(step));
            return Insert(step.Data.Transitions, () => step.Data.Transitions.Data.Transitions, transition, index,
                "Add transition", scope: step);
        }

        /// <summary>Removes a transition and its owned conditions from a step.</summary>
        /// <param name="step">The step involved in the edit.</param>
        /// <param name="transition">The transition involved in the edit.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation RemoveTransition(IStep step, ITransition transition)
        {
            Require(step, nameof(step));
            return Remove(step.Data.Transitions, () => step.Data.Transitions.Data.Transitions, transition, "Remove transition",
                scope: step);
        }

        /// <summary>Inserts a supported condition into a transition. An index of -1 appends it.</summary>
        /// <param name="transition">The transition involved in the edit.</param>
        /// <param name="condition">The condition involved in the edit.</param>
        /// <param name="index">The zero-based index; -1 appends when supported.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation AddCondition(ITransition transition, ICondition condition, int index = -1)
        {
            Require(transition, nameof(transition));
            RequireSupported(condition, nameof(condition));
            return Insert(transition, () => transition.Data.Conditions, condition, index, "Add condition");
        }

        /// <summary>Removes a condition from a transition.</summary>
        /// <param name="transition">The transition involved in the edit.</param>
        /// <param name="condition">The condition involved in the edit.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation RemoveCondition(ITransition transition, ICondition condition)
        {
            Require(transition, nameof(transition));
            return Remove(transition, () => transition.Data.Conditions, condition, "Remove condition");
        }

        /// <summary>Connects a transition to a step in the same chapter. A null target clears the connection.</summary>
        /// <param name="chapter">The chapter involved in the edit.</param>
        /// <param name="transition">The transition involved in the edit.</param>
        /// <param name="target">The target step.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation ConnectTransition(IChapter chapter, ITransition transition, IStep target)
        {
            Require(chapter, nameof(chapter));
            Require(transition, nameof(transition));
            return Operation("Connect transition", edit =>
            {
                if (!chapter.Data.Steps.Any(step => step.Data.Transitions.Data.Transitions.Any(item => ReferenceEquals(item, transition))))
                {
                    throw new InvalidOperationException($"Transition {transition.Id:D} is not in chapter '{chapter.Data.Name}'.");
                }

                if (target != null)
                {
                    FindIndex(chapter.Data.Steps, target);
                }

                SetTarget(edit, transition.Data.TargetStepReference, target);
            }, chapter);
        }

        /// <summary>Sets a native type's parameter using the same case-sensitive name and type as the saved process.</summary>
        /// <param name="entity">The process element being edited.</param>
        /// <param name="name">The parameter name.</param>
        /// <param name="value">The value to assign.</param>
        /// <returns>A reversible operation that applies the edit.</returns>
        public static ProcessAuthoringOperation SetParameter(IEntity entity, string name, object value)
        {
            RequireSupported(entity, nameof(entity));
            RequireName(name);
            object data = Data(entity);
            PefParameterSet parameters = PefParameterCatalogue.Of(data.GetType());
            parameters.ThrowIfMalformed();
            if (!parameters.TryFind(name, out PefParameterMember parameter))
            {
                throw new ArgumentException($"'{name}' is not a persisted parameter on {entity.GetType().Name}.", nameof(name));
            }

            if (entity is GoToChapterBehavior jump && name == "Chapter")
            {
                if (value != null && !(value is IChapter))
                {
                    throw new ArgumentException("Chapter requires a chapter in the same process, or null.", nameof(value));
                }

                return Operation("Set chapter destination", edit =>
                {
                    IChapter chapter = (IChapter)value;
                    if (chapter != null)
                    {
                        if (!(RootOf(jump) is IProcess process))
                        {
                            throw new InvalidOperationException("Add the behavior to a process before setting its chapter destination.");
                        }

                        FindIndex(process.Data.Chapters, chapter);
                    }

                    SetTarget(edit, jump.Data.ChapterReference, chapter);
                }, jump);
            }

            if (!parameter.CanSet || typeof(IEntity).IsAssignableFrom(parameter.ValueType) ||
                typeof(EntityReference).IsAssignableFrom(parameter.ValueType) || parameter.ValueType == typeof(List<SubChapter>))
            {
                throw new ArgumentException($"'{name}' requires a dedicated authoring operation or is read-only.", nameof(name));
            }

            Type valueType = parameter.ValueType;
            if (value == null ? valueType.IsValueType && Nullable.GetUnderlyingType(valueType) == null :
                !valueType.IsInstanceOfType(value))
            {
                throw new ArgumentException($"'{name}' requires a value of type {valueType.Name}.", nameof(value));
            }

            return Operation($"Set {name}", edit =>
            {
                ProcessAuthoringValidation.RequireValidValue(entity, parameter, value);
                Change(edit, () => parameter.Get(data), setting => parameter.Set(data, setting), value);
            });
        }

        internal static void InitializeOwnership(IProcess process)
        {
            Dictionary<IEntity, IEntity> ownership = Ownership(process);
            foreach (KeyValuePair<IEntity, IEntity> item in ownership)
            {
                item.Key.Parent = item.Value;
            }
        }

        private static ProcessAuthoringOperation Insert<T>(IEntity owner, Func<IList<T>> items, T item, int index, string description,
            Func<T, IEntity> entity = null, IEntity scope = null) where T : class
        {
            Require(owner, nameof(owner));
            Require(item, nameof(item));
            RequireIndex(index, true);
            return Operation(description, edit =>
            {
                IList<T> list = items();
                int position = index == -1 ? list.Count : index;
                if (position > list.Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index), "The insertion index is outside the collection.");
                }

                IEntity child = entity == null ? (IEntity)item : entity(item);
                Attach(edit, owner, child, scope);
                InsertItem(edit, list, position, item);
            }, scope ?? owner);
        }

        private static ProcessAuthoringOperation Remove<T>(IEntity owner, Func<IList<T>> items, T child, string description,
            Action<Edit> beforeRemove = null, IEntity scope = null) where T : class, IEntity
        {
            Require(owner, nameof(owner));
            Require(child, nameof(child));
            return Operation(description, edit => RemoveChild(edit, owner, items(), child, child, beforeRemove, scope), scope ?? owner);
        }

        private static void RemoveChild<T>(Edit edit, IEntity owner, IList<T> list, T item, IEntity child,
            Action<Edit> beforeRemove = null, IEntity scope = null) where T : class
        {
            int index = FindIndex(list, item);
            HashSet<IEntity> removed = Descendants(child).ToHashSet();
            beforeRemove?.Invoke(edit);
            RequireNoIncomingReferences(scope ?? owner, removed);
            RemoveItem(edit, list, index, item);
            Change(edit, () => child.Parent, value => child.Parent = value, null);
        }

        private static ProcessAuthoringOperation Move<T>(IEntity owner, Func<IList<T>> items, T child, int index, string description) where T : class
        {
            Require(child, nameof(child));
            RequireIndex(index, false);
            return Operation(description, edit => MoveItem(edit, items(), child, index), owner);
        }

        private static void MoveItem<T>(Edit edit, IList<T> list, T child, int index) where T : class
        {
            int previousIndex = FindIndex(list, child);
            if (index >= list.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index), "The new index is outside the collection.");
            }

            if (previousIndex != index)
            {
                RemoveItem(edit, list, previousIndex, child);
                InsertItem(edit, list, index, child);
            }
        }

        private static void Attach(Edit edit, IEntity owner, IEntity child, IEntity scope = null)
        {
            if (child.Parent != null)
            {
                throw new InvalidOperationException($"Element {child.Id:D} already belongs to another collection.");
            }

            IEntity root = RootOf(scope ?? owner);
            Dictionary<IEntity, IEntity> existing = Ownership(root);
            Dictionary<Guid, IEntity> identities = existing.Keys.ToDictionary(item => item.Id);
            Dictionary<IEntity, IEntity> incoming = Ownership(child, owner);
            if (incoming.Keys.Any(item => item.Id == Guid.Empty || !identities.TryAdd(item.Id, item)))
            {
                throw new InvalidOperationException("The new subtree has a missing or duplicate entity identifier.");
            }

            foreach (ITransition transition in incoming.Keys.OfType<ITransition>())
            {
                EntityReference<IStep> reference = transition.Data.TargetStepReference;
                IStep target = ResolveTarget(reference, identities, transition);
                IChapter sourceChapter = FindChapter(transition, incoming, existing);
                if (target != null && !ReferenceEquals(sourceChapter, FindChapter(target, incoming, existing)))
                {
                    throw new InvalidOperationException($"Transition {transition.Id:D} must target a step in the same chapter.");
                }
            }

            foreach (GoToChapterBehavior jump in incoming.Keys.OfType<GoToChapterBehavior>())
            {
                IChapter target = ResolveTarget(jump.Data.ChapterReference, identities, jump);
                if (target != null && (!(root is IProcess) || !ReferenceEquals(FindOwner(target, incoming, existing), root)))
                {
                    throw new InvalidOperationException($"Behavior {jump.Id:D} must target a top-level chapter of its process.");
                }
            }

            foreach (IChapter chapter in incoming.Keys.OfType<IChapter>())
            {
                if (chapter.Data.FirstStep != null && !ReferenceEquals(FindOwner(chapter.Data.FirstStep, incoming, existing), chapter))
                {
                    throw new InvalidOperationException($"The entry step of chapter {chapter.Id:D} must belong to that chapter.");
                }
            }

            foreach (KeyValuePair<IEntity, IEntity> item in incoming)
            {
                Change(edit, () => item.Key.Parent, value => item.Key.Parent = value, item.Value);
            }
        }

        private static T ResolveTarget<T>(EntityReference<T> reference, Dictionary<Guid, IEntity> entities, IEntity source)
            where T : class, IEntity
        {
            if (reference.Id == Guid.Empty)
            {
                return null;
            }

            if (!entities.TryGetValue(reference.Id, out IEntity entity) || !(entity is T target) ||
                reference.Entity != null && !ReferenceEquals(reference.Entity, target))
            {
                throw new InvalidOperationException($"Element {source.Id:D} refers to {reference.Id:D}, which is outside the destination process.");
            }

            return target;
        }

        private static IChapter FindChapter(IEntity entity, Dictionary<IEntity, IEntity> incoming, Dictionary<IEntity, IEntity> existing)
        {
            while (entity != null && !(entity is IChapter))
            {
                entity = FindOwner(entity, incoming, existing);
            }

            return entity as IChapter;
        }

        private static IEntity FindOwner(IEntity entity, Dictionary<IEntity, IEntity> incoming, Dictionary<IEntity, IEntity> existing)
        {
            return incoming.TryGetValue(entity, out IEntity owner) || existing.TryGetValue(entity, out owner) ? owner : null;
        }

        private static void RequireNoIncomingReferences(IEntity scope, HashSet<IEntity> removed)
        {
            HashSet<Guid> identities = removed.Select(item => item.Id).ToHashSet();
            IEntity root = RootOf(scope);
            PefFormRecord form = root is IProcess process ? new ProcessSerializerV5(null, null).FormRecordOf(process) : null;
            foreach (IEntity entity in Descendants(root))
            {
                if (removed.Contains(entity))
                {
                    continue;
                }

                if (entity is ITransition transition && identities.Contains(transition.Data.TargetStepReference.Id) ||
                    entity is GoToChapterBehavior jump && identities.Contains(jump.Data.ChapterReference.Id) ||
                    entity is IChapter chapter && chapter.Data.FirstStep != null && identities.Contains(chapter.Data.FirstStep.Id) ||
                    entity is FallbackBehavior behavior && ContainsReference(behavior.Parameters, identities) ||
                    entity is FallbackCondition condition && ContainsReference(condition.Parameters, identities) ||
                    entity is IDataOwner owner && HasLiveReference(owner.Data, identities, new HashSet<object>()) ||
                    HasPreservedReference(entity, form, identities))
                {
                    throw new InvalidOperationException($"Element {entity.Id:D} still refers to an element being removed. Clear or replace the reference first.");
                }
            }
        }

        private static bool HasLiveReference(object value, HashSet<Guid> identities, HashSet<object> visited)
        {
            if (value is EntityReference reference) return identities.Contains(reference.ReferencedId);
            if (value == null || value is string || value is UnityEngine.Object || value is IEntity || value.GetType().IsValueType || !visited.Add(value))
            {
                return false;
            }

            if (value is IEnumerable collection)
            {
                foreach (object item in collection)
                {
                    if (HasLiveReference(item, identities, visited)) return true;
                }
                return false;
            }

            return PefParameterCatalogue.Of(value.GetType()).Members.Any(member => HasLiveReference(member.Get(value), identities, visited));
        }

        private static bool HasPreservedReference(IEntity entity, PefFormRecord form, HashSet<Guid> identities)
        {
            if (form == null || !form.TryGetParameters(entity.Id, out PefNode parameters) || !(entity is IDataOwner owner))
            {
                return false;
            }

            PefParameterSet known = PefParameterCatalogue.Of(owner.Data.GetType());
            for (int index = 0; index < parameters.Count; index++)
            {
                if (!known.TryFind(parameters.Keys[index], out _) && ContainsReference(parameters.ValueAt(index), identities))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsReference(PefNode value, HashSet<Guid> identities)
        {
            if (value == null)
            {
                return false;
            }

            switch (value.Kind)
            {
                case PefNodeKind.Mapping:
                    return Enumerable.Range(0, value.Count).Any(index => ContainsReference(value.ValueAt(index), identities));
                case PefNodeKind.Sequence:
                    return value.Items.Any(item => ContainsReference(item, identities));
                case PefNodeKind.Text:
                    return Guid.TryParse(value.AsText, out Guid id) && identities.Contains(id);
                default:
                    return false;
            }
        }

        private static IEnumerable<IEntity> Descendants(IEntity root) => Ownership(root).Keys;

        private static Dictionary<IEntity, IEntity> Ownership(IEntity root, IEntity parent = null)
        {
            var ownership = new Dictionary<IEntity, IEntity>();
            var pending = new Stack<(IEntity Entity, IEntity Parent)>();
            pending.Push((root, parent));
            while (pending.Count != 0)
            {
                (IEntity entity, IEntity owner) = pending.Pop();
                if (!ownership.TryAdd(entity, owner))
                {
                    throw new InvalidOperationException($"Element {entity.Id:D} has more than one owner or forms a cycle.");
                }

                if (Data(entity) is IEntityCollectionData collection)
                {
                    foreach (IEntity child in collection.GetChildren().Where(item => item != null))
                    {
                        pending.Push((child, entity));
                    }
                }
            }

            return ownership;
        }

        private static IEntity RootOf(IEntity entity)
        {
            var ancestors = new HashSet<IEntity>();
            while (entity.Parent != null)
            {
                if (!ancestors.Add(entity))
                {
                    throw new InvalidOperationException($"The parent chain of {entity.Id:D} forms a cycle.");
                }

                entity = entity.Parent;
            }

            return entity;
        }

        private static void SetTarget<T>(Edit edit, EntityReference<T> reference, T target) where T : class, IEntity
        {
            T previous = reference.Entity;
            Guid previousId = reference.Id;
            edit.Record(() => reference.Set(target), () =>
            {
                if (previous == null)
                {
                    reference.Set(previousId);
                }
                else
                {
                    reference.Set(previous);
                }
            });
        }

        private static SubChapter FindNestedChapter(IEnumerable<SubChapter> chapters, IChapter chapter)
        {
            return chapters.FirstOrDefault(item => ReferenceEquals(item.Chapter, chapter)) ??
                throw new InvalidOperationException($"Chapter {chapter.Id:D} is not in the behavior's collection.");
        }

        private static int FindIndex<T>(IList<T> list, T item) where T : class
        {
            for (int index = 0; index < list.Count; index++)
            {
                if (ReferenceEquals(list[index], item))
                {
                    return index;
                }
            }

            throw new InvalidOperationException(item is IEntity entity
                ? $"Element {entity.Id:D} is not in the requested collection."
                : "The element is not in the requested collection.");
        }

        private static void InsertItem<T>(Edit edit, IList<T> list, int index, T item) where T : class
        {
            int count = list.Count;
            edit.Record(() => list.Insert(index, item), () =>
            {
                if (list.Count == count + 1 && ReferenceEquals(list[index], item))
                {
                    list.RemoveAt(index);
                }
            });
        }

        private static void RemoveItem<T>(Edit edit, IList<T> list, int index, T item) where T : class
        {
            int count = list.Count;
            edit.Record(() => list.RemoveAt(index), () =>
            {
                if (list.Count == count - 1)
                {
                    list.Insert(index, item);
                }
            });
        }

        private static void Change<T>(Edit edit, Func<T> get, Action<T> set, T value)
        {
            T previous = get();
            edit.Record(() => set(value), () => set(previous));
        }

        private static ProcessAuthoringOperation Operation(string description, Action<Edit> apply, IEntity graphScope = null)
        {
            var applications = new Stack<Edit>();
            return new ProcessAuthoringOperation(description, () =>
            {
                var edit = new Edit();
                applications.Push(edit);
                apply(edit);
            }, () => applications.Pop().Undo(), graphScope);
        }

        private static IData Data(IEntity entity) => (entity as IDataOwner)?.Data;

        private static void Require<T>(T value, string parameter) where T : class
        {
            if (value == null)
            {
                throw new ArgumentNullException(parameter);
            }
        }

        private static string RequireName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Enter a non-empty name.", nameof(name));
            }

            return name;
        }

        private static void RequireIndex(int index, bool allowAppend)
        {
            if (index < (allowAppend ? -1 : 0))
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        private static void RequireSupported(IEntity entity, string parameter)
        {
            Require(entity, parameter);
            if (!ProcessAuthoringCatalogue.IsSupported(entity.GetType()))
            {
                throw new ArgumentException($"'{entity.GetType().Name}' is not supported by the authoring catalogue.", parameter);
            }
        }

        private sealed class Edit
        {
            private readonly Stack<Action> inverses = new Stack<Action>();

            public void Record(Action apply, Action undo)
            {
                inverses.Push(undo);
                apply();
            }

            public void Undo()
            {
                var failures = new List<Exception>();
                while (inverses.Count != 0)
                {
                    try
                    {
                        inverses.Pop()();
                    }
                    catch (Exception exception)
                    {
                        failures.Add(exception);
                    }
                }

                if (failures.Count != 0)
                {
                    throw new AggregateException("The process edit could not be fully restored.", failures);
                }
            }
        }
    }
}
