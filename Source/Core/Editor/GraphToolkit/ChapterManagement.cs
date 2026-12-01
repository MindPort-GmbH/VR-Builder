using System;
using System.Collections.Generic;
using System.Linq;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Cloning;
using VRBuilder.Core.Editor.Configuration;
using VRBuilder.Core.Editor.UI.GraphView;
using VRBuilder.Core.Editor.UndoRedo;
using VRBuilder.Core.Entities.Factories;
using VRBuilder.Core.EntityOwners;

namespace VRBuilder.Core.Editor.GraphToolkit
{
    /// <summary>Creates undoable commands for managing the top-level chapters of the active process.</summary>
    internal static class ChapterManagement
    {
        internal static IRevertableCommand CreateAddCommand(ChapterPreviewGraph graph, IChapter active, out string message)
        {
            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            if (!SaveBeforeMoving(graph, active, out message))
            {
                return null;
            }

            IList<IChapter> chapters = process.Data.Chapters;
            int suffix = chapters.Count + 1;
            string name;
            do
            {
                name = $"Chapter {suffix++}";
            } while (chapters.Any(chapter => chapter.Data.Name == name));

            return InsertChapter(process, EntityFactory.CreateChapter(name), chapters.Count);
        }

        internal static IRevertableCommand CreateDuplicateCommand(ChapterPreviewGraph graph, IChapter active, IChapter source, out string message)
        {
            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            int index = process?.Data.Chapters.IndexOf(source) ?? -1;
            if (index < 0)
            {
                message = "Select a top-level chapter to duplicate.";
                return null;
            }

            if (!SaveBeforeMoving(graph, active, out message))
            {
                return null;
            }

            try
            {
                IChapter duplicate = CloneChapter(process, source);
                duplicate.Data.SetName(source.Data.Name + " - Copy");
                IChapter[] sourceChapters = OwnedEntities(source).OfType<IChapter>().ToArray();
                IChapter[] duplicateChapters = OwnedEntities(duplicate).OfType<IChapter>().ToArray();
                if (sourceChapters.Length != duplicateChapters.Length)
                {
                    throw new InvalidOperationException("The duplicate did not preserve the nested chapters.");
                }

                ChapterGraphFiles.CopyAnnotations(process.Data.Name, sourceChapters.Zip(duplicateChapters, (original, copy) => (original, copy)));
                return InsertChapter(process, duplicate, index + 1);
            }
            catch (Exception exception)
            {
                message = $"Could not duplicate '{source.Data.Name}'. {exception.Message}";
                return null;
            }
        }

        internal static IRevertableCommand CreateMoveCommand(IChapter chapter, int offset, out string message)
        {
            IList<IChapter> chapters = GlobalEditorHandler.GetCurrentProcess()?.Data.Chapters;
            int index = chapters?.IndexOf(chapter) ?? -1;
            int destination = index + offset;
            if (index < 0 || offset == 0 || destination < 0 || destination >= chapters.Count)
            {
                message = "The chapter cannot move any farther in that direction.";
                return null;
            }

            message = null;
            return new ProcessCommand(() => Move(index, destination), () => Move(destination, index));

            void Move(int from, int to)
            {
                chapters.RemoveAt(from);
                chapters.Insert(to, chapter);
            }
        }

        internal static IRevertableCommand CreateDeleteCommand(ChapterPreviewGraph graph, IChapter active, IChapter chapter,
            IChapter replacement, out string message)
        {
            IProcess process = GlobalEditorHandler.GetCurrentProcess();
            IList<IChapter> chapters = process?.Data.Chapters;
            int index = chapters?.IndexOf(chapter) ?? -1;
            if (index < 0 || chapters.Count < 2)
            {
                message = "A process must keep at least one top-level chapter.";
                return null;
            }

            var targets = FindAffectedEndChapters(process, chapter)
                .SelectMany(entry => entry.References).Distinct()
                .Select(reference => (Reference: reference, Id: reference.Id, Chapter: reference.Entity))
                .ToArray();
            if (replacement != null && (replacement == chapter || !chapters.Contains(replacement)) ||
                replacement == null && targets.Length > 0)
            {
                message = "Choose a surviving top-level chapter for the affected End Chapter nodes.";
                return null;
            }

            if (IsInside(process, active, chapter) && !SaveBeforeMoving(graph, active, out message))
            {
                return null;
            }

            message = null;
            IChapter fallback = index + 1 < chapters.Count ? chapters[index + 1] : chapters[index - 1];
            IChapter previousChapter = null;
            IStep previousStep = null;
            return new ProcessCommand(() =>
            {
                IChapter current = GlobalEditorHandler.GetCurrentChapter();
                previousChapter = null;
                previousStep = null;
                if (IsInside(process, current, chapter))
                {
                    previousChapter = current;
                    previousStep = GlobalEditorHandler.GetCurrentStep();
                    OpenChapter(fallback, fallback.ChapterMetadata.LastSelectedStep);
                }

                foreach (var target in targets)
                {
                    target.Reference.Set(replacement);
                }
                chapters.RemoveAt(index);
                UnityEngine.Debug.Assert(!FindAffectedEndChapters(process, chapter).Any());
            }, () =>
            {
                chapters.Insert(index, chapter);
                foreach (var target in targets)
                {
                    if (target.Chapter != null)
                    {
                        target.Reference.Set(target.Chapter);
                    }
                    else
                    {
                        target.Reference.Set(target.Id);
                    }
                }

                if (previousChapter != null && GlobalEditorHandler.GetCurrentChapter() == fallback)
                {
                    OpenChapter(previousChapter, previousStep);
                }
            });
        }

        internal static IEnumerable<string> GetAffectedEndChapters(IProcess process, IChapter chapter)
        {
            return FindAffectedEndChapters(process, chapter).Select(entry =>
                string.Join(" > ", entry.Route.Select(item => item.Data.Name).Append(entry.Step.Data.Name)));
        }

        private static IEnumerable<(IChapter[] Route, IStep Step, IEnumerable<EntityReference<IChapter>> References)> FindAffectedEndChapters(
            IProcess process, IChapter chapter)
        {
            if (chapter == null)
            {
                yield break;
            }

            var seen = new HashSet<IStep>();
            foreach (IChapter[] route in ProcessStepSearch.EnumerateChapterRoutes(process).Where(route => route[0] != chapter))
            {
                foreach (IStep step in route[^1].Data.Steps)
                {
                    if (step == null || !seen.Add(step))
                    {
                        continue;
                    }

                    EntityReference<IChapter>[] references = step.Data.Behaviors.Data.Behaviors.OfType<GoToChapterBehavior>()
                        .Select(behavior => behavior.Data.ChapterReference)
                        .Where(reference => reference.Id == chapter.Id).ToArray();
                    if (references.Length > 0)
                    {
                        yield return (route, step, references);
                    }
                }
            }
        }

        private static IRevertableCommand InsertChapter(IProcess process, IChapter chapter, int index)
        {
            IList<IChapter> chapters = process.Data.Chapters;
            IChapter previousChapter = null;
            IStep previousStep = null;
            return new ProcessCommand(() =>
            {
                previousChapter = GlobalEditorHandler.GetCurrentChapter();
                previousStep = GlobalEditorHandler.GetCurrentStep();
                chapters.Insert(index, chapter);
                try
                {
                    OpenChapter(chapter, chapter.ChapterMetadata.LastSelectedStep);
                }
                catch
                {
                    chapters.RemoveAt(index);
                    throw;
                }
            }, () =>
            {
                if (IsInside(process, GlobalEditorHandler.GetCurrentChapter(), chapter))
                {
                    OpenChapter(previousChapter, previousStep);
                }
                chapters.RemoveAt(index);
            });
        }

        private static IChapter CloneChapter(IProcess process, IChapter source)
        {
            var references = OwnedEntities(source).OfType<ITransition>().Select(transition => transition.Data.TargetStepReference)
                .Where(reference => reference.Entity == null && reference.Id != Guid.Empty).Distinct()
                .Select(reference => (Reference: reference, Id: reference.Id)).ToArray();
            if (references.Length == 0)
            {
                return EditorConfigurator.Instance.EntityCloner.Clone(source);
            }

            Dictionary<Guid, IStep> steps = OwnedEntities(process).OfType<IStep>().ToDictionary(step => step.Id);
            try
            {
                // The legacy TargetStep field can overwrite an ID-only reference during deserialization.
                foreach (var target in references)
                {
                    if (steps.TryGetValue(target.Id, out IStep step))
                    {
                        target.Reference.Set(step);
                    }
                }
                return EditorConfigurator.Instance.EntityCloner.Clone(source);
            }
            finally
            {
                foreach (var target in references)
                {
                    target.Reference.Set(target.Id);
                }
            }
        }

        private static IEnumerable<IEntity> OwnedEntities(IEntity root)
        {
            var visited = new HashSet<IEntity>();
            return Walk(root);

            IEnumerable<IEntity> Walk(IEntity entity)
            {
                if (entity == null || !visited.Add(entity))
                {
                    yield break;
                }

                yield return entity;
                if (entity is IDataOwner owner && owner.Data is IEntityCollectionData data)
                {
                    foreach (IEntity child in data.GetChildren().SelectMany(Walk))
                    {
                        yield return child;
                    }
                }
            }
        }

        private static bool IsInside(IProcess process, IChapter active, IChapter topLevel) => active != null &&
            ProcessStepSearch.EnumerateChapterRoutes(process).Any(route => route[0] == topLevel && route[^1] == active);

        private static bool SaveBeforeMoving(ChapterPreviewGraph graph, IChapter active, out string message)
        {
            bool saved = ProcessGraphCommands.Save(graph, active, onlyIfModified: true);
            message = saved ? null : "The active chapter could not be saved.";
            return saved;
        }

        private static void OpenChapter(IChapter chapter, IStep selection)
        {
            if (chapter == null || GlobalEditorHandler.GetCurrentChapter() == chapter)
            {
                return;
            }

            IGraphToolkitProcessView view = ProcessEditorMode.GraphToolkit;
            bool hasOpenView = view?.IsOpen == true && ProcessEditorMode.UseGraphToolkit;
            // Navigation was saved before the command. Saving again here would change the undo stack during Undo/Redo.
            if (hasOpenView && !view.Open(chapter))
            {
                throw new InvalidOperationException($"Could not open '{chapter.Data.Name}'.");
            }

            GlobalEditorHandler.RestoreGraphToolkitChapter(chapter, selection);
            if (hasOpenView)
            {
                view.RememberSelection(chapter, selection);
            }
        }
    }
}
