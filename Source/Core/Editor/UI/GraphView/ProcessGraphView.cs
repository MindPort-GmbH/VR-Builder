using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Editor.Configuration;
using VRBuilder.Core.Editor.UI.GraphView.Instantiators;
using VRBuilder.Core.Editor.UI.GraphView.Nodes;
using VRBuilder.Core.Editor.UndoRedo;
using VRBuilder.Core.Entities.Factories;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;
using static UnityEditor.TypeCache;

namespace VRBuilder.Core.Editor.UI.GraphView
{
    /// <summary>
    /// Graphical representation of a process chapter.
    /// </summary>
    public class ProcessGraphView : UnityEditor.Experimental.GraphView.GraphView
    {
        private Vector2 defaultViewTransform = new Vector2(400, 100);
        private IChapter currentChapter;
        private EntryPointNode entryNode;
        private const float StartPanThresholdSquared = 16f;
        private EntryPointNode startPanNode;
        private Vector2 startPanPointer;
        private Vector3 startPanViewPosition;
        private bool startPanning;
        private List<IStepNodeInstantiator> instantiators = new List<IStepNodeInstantiator>();

        /// <summary>
        /// True when the configured editor serializer is the V5 pef YAML serializer.
        /// </summary>
        private static bool UsesPef
        {
            get
            {
                IProcessSerializer serializer = EditorConfigurator.Instance.Serializer;
                return serializer is ProcessSerializerV5 || (serializer != null && serializer.FileFormat == "yaml");
            }
        }

        /// <summary>
        /// Max zoom level ot the Process Graph View
        /// </summary>
        public static readonly float MaxZoomScale = 3f;

        public ProcessGraphView()
        {
            StyleSheet styleSheet = Resources.Load<StyleSheet>("ProcessGraph");
            if (styleSheet != null)
            {
                styleSheets.Add(styleSheet);
            }

            SetupZoom(ContentZoomer.DefaultMinScale, MaxZoomScale);

            this.AddManipulator(new ContentDragger());
            RegisterCallback<MouseDownEvent>(BeginStartPan, TrickleDown.TrickleDown);
            RegisterCallback<MouseMoveEvent>(MoveStartPan, TrickleDown.TrickleDown);
            RegisterCallback<MouseUpEvent>(EndStartPan, TrickleDown.TrickleDown);
            RegisterCallback<MouseCaptureOutEvent>(_ => startPanNode = null);
            this.AddManipulator(new SelectionDragger());
            this.AddManipulator(new RectangleSelector());

            GridBackground grid = new GridBackground();
            Insert(0, grid);
            grid.StretchToParentSize();

            SetupInstantiators();

            graphViewChanged += OnGraphChanged;
            viewTransformChanged += _ =>
            {
                if (currentChapter?.ChapterMetadata != null)
                {
                    currentChapter.ChapterMetadata.ViewTransform = new ViewTransform(viewTransform.position, viewTransform.scale);
                }
            };
            serializeGraphElements += OnElementsSerialized;
            unserializeAndPaste += OnElementsPasted;
        }

        private void BeginStartPan(MouseDownEvent evt)
        {
            if (evt.button != 0 || evt.altKey || !(evt.target is VisualElement target))
            {
                return;
            }

            while (target != null && target != this)
            {
                if (target is Port)
                {
                    return;
                }

                if (target is EntryPointNode start)
                {
                    startPanNode = start;
                    startPanPointer = this.WorldToLocal(evt.mousePosition);
                    startPanViewPosition = viewTransform.position;
                    startPanning = false;
                    this.CaptureMouse();
                    evt.StopImmediatePropagation();
                    return;
                }

                target = target.parent;
            }
        }

        private void MoveStartPan(MouseMoveEvent evt)
        {
            if (startPanNode == null)
            {
                return;
            }

            Vector2 delta = this.WorldToLocal(evt.mousePosition) - startPanPointer;
            if (startPanning || delta.sqrMagnitude >= StartPanThresholdSquared)
            {
                startPanning = true;
                UpdateViewTransform(startPanViewPosition + (Vector3)delta, viewTransform.scale);
            }

            evt.StopImmediatePropagation();
        }

        private void EndStartPan(MouseUpEvent evt)
        {
            if (evt.button != 0 || startPanNode == null)
            {
                return;
            }

            EntryPointNode start = startPanNode;
            startPanNode = null;
            this.ReleaseMouse();
            if (!startPanning)
            {
                if (!evt.actionKey)
                {
                    ClearSelection();
                    AddToSelection(start);
                }
                else if (selection.Contains(start))
                {
                    RemoveFromSelection(start);
                }
                else
                {
                    AddToSelection(start);
                }
            }

            evt.StopImmediatePropagation();
        }

        /// <summary>Selects and frames exactly one step after navigation.</summary>
        internal void SelectStep(IStep step, float leftInset)
        {
            ProcessGraphNode node = nodes.OfType<ProcessGraphNode>().FirstOrDefault(candidate => candidate.EntryPoint == step);
            if (node == null) return;
            ClearSelection();
            // Composite nodes intentionally clear the inspector through their OnSelected callback.
            AddToSelection(node);
            currentChapter.ChapterMetadata.LastSelectedStep = step;
            // New chapter nodes have no measured geometry until the next layout pass.
            bool finished = false;
            node.schedule.Execute(() =>
            {
                if (node.panel == null || !selection.Contains(node) || node.EntryPoint != currentChapter.ChapterMetadata.LastSelectedStep)
                {
                    finished = true;
                    return;
                }

                // localBound already includes the node position. Convert a zero-origin local rect
                // so ChangeCoordinatesTo applies that position exactly once.
                Rect bounds = node.ChangeCoordinatesTo(contentViewContainer, new Rect(Vector2.zero, node.layout.size));
                Rect viewport = contentRect;
                if (!(bounds.width > 0 && bounds.height > 0 && viewport.width > leftInset && viewport.height > 0) ||
                    float.IsNaN(bounds.center.x) || float.IsNaN(bounds.center.y)) return;

                // Keep the current zoom and center in the visible canvas, excluding the chapter sidebar.
                Vector3 scale = viewTransform.scale;
                Vector2 center = new Vector2((viewport.width + leftInset) * 0.5f, viewport.height * 0.5f);
                Vector2 offset = center - Vector2.Scale(bounds.center, new Vector2(scale.x, scale.y));
                UpdateViewTransform(new Vector3(offset.x, offset.y, 0), scale);
                finished = true;
            }).Every(16).Until(() => finished);
        }

        private void SetupInstantiators()
        {
            TypeCollection instantiatorTypes = GetTypesDerivedFrom<IStepNodeInstantiator>();
            foreach (Type instantiatorType in instantiatorTypes)
            {
                instantiators.Add((IStepNodeInstantiator)Activator.CreateInstance(instantiatorType));
            }
        }

        /// <summary>
        /// Updates visualization of the node selected in the step inspector.
        /// </summary>
        public void RefreshSelectedNode()
        {
            ProcessGraphNode node = nodes.ToList().Where(n => n is ProcessGraphNode).Select(n => n as ProcessGraphNode).Where(n => n.EntryPoint == currentChapter.ChapterMetadata.LastSelectedStep).FirstOrDefault();

            if (node != null)
            {
                RefreshNode(node);
            }
        }

        private void RefreshNode(ProcessGraphNode node)
        {
            node.Refresh();

            LinkNode(node);

            UpdateLeadingNodes(node);
        }

        private void UpdateLeadingNodes(ProcessGraphNode node)
        {
            foreach (ProcessGraphNode leadingNode in GetLeadingNodes(node))
            {
                foreach (IStep output in leadingNode.Outputs)
                {
                    if (output != node)
                    {
                        continue;
                    }

                    Port port = leadingNode.outputContainer[Array.IndexOf(leadingNode.Outputs, output)].Q<Port>();

                    leadingNode.UpdateOutputPortName(port, node);
                }
            }
        }

        /// <inheritdoc/>
        public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter nodeAdapter)
        {
            List<Port> compatiblePorts = new List<Port>();
            ports.ForEach(port =>
            {
                if (startPort != port && startPort.node != port.node && startPort.direction != port.direction)
                {
                    compatiblePorts.Add(port);
                }
            });

            return compatiblePorts;
        }


        /// <inheritdoc/>
        public override void BuildContextualMenu(ContextualMenuPopulateEvent evt)
        {
            if (GlobalEditorHandler.GetCurrentProcess() == null)
            {
                // No VR Builder scene is currently open
                return;
            }

            foreach (IStepNodeInstantiator instantiator in instantiators.Where(i => i.IsInNodeMenu).OrderBy(i => i.Priority))
            {
                evt.menu.AppendAction($"New/{instantiator.Name}", (status) =>
                {
                    IStep step = EntityFactory.CreateStep(instantiator.Name, contentViewContainer.WorldToLocal(status.eventInfo.mousePosition), instantiator.StepType);
                    currentChapter.Data.Steps.Add(step);
                    CreateStepNodeWithUndo(step);
                    GlobalEditorHandler.CurrentStepModified(step);
                }, instantiator.GetContextMenuStatus(evt.target, currentChapter));
            }

            evt.menu.AppendAction("Make group", (status) =>
            {
                MakeStepGroup(selection.Where(selected => selected is StepGraphNode).Cast<StepGraphNode>(), status);
            }, selection.Any(selected => selected is StepGraphNode) ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);

            evt.menu.AppendSeparator();
            evt.menu.AppendAction("Search Process...", _ => ProcessStepSearchProvider.Show());
            evt.menu.AppendSeparator();

            int editingStart = evt.menu.MenuItems().Count;
            base.BuildContextualMenu(evt);
            // Retain Unity's callbacks and enabled states, but keep editing commands in one group.
            for (int index = evt.menu.MenuItems().Count - 1; index >= editingStart; index--)
            {
                if (evt.menu.MenuItems()[index] is DropdownMenuSeparator)
                    evt.menu.RemoveItemAt(index);
            }

            if (evt.target is IContextMenuActions menuActions)
            {
                evt.menu.AppendSeparator();
                menuActions.AddContextMenuActions(evt.menu);
            }
        }

        private void MakeStepGroup(IEnumerable<StepGraphNode> stepNodes, DropdownMenuAction status)
        {
            IEnumerable<IStep> groupedSteps = stepNodes.Select(node => node.EntryPoint);
            IStepNodeInstantiator instantiator = instantiators.First(instantiator => instantiator is StepGroupNodeInstantiator);

            IStep stepGroup = EntityFactory.CreateStep(instantiator.Name, contentViewContainer.WorldToLocal(status.eventInfo.mousePosition), instantiator.StepType);
            ExecuteChapterBehavior behavior = stepGroup.Data.Behaviors.Data.Behaviors.First(behavior => behavior is ExecuteChapterBehavior) as ExecuteChapterBehavior;

            List<ITransition> leadingTransitions = currentChapter.Data.Steps
                       .Where(step => groupedSteps.Contains(step) == false)
                       .SelectMany(step => step.Data.Transitions.Data.Transitions).ToList();

            List<IStep> storedTargetSteps = new List<IStep>(leadingTransitions.Select(transition => transition.Data.TargetStepReference.Entity));
            Dictionary<IStep, List<IStep>> storedTransitions = new Dictionary<IStep, List<IStep>>();

            foreach (IStep step in groupedSteps)
            {
                storedTransitions.Add(step, new List<IStep>(step.Data.Transitions.Data.Transitions.Select(transition => transition.Data.TargetStepReference.Entity)));
            }

            RevertableChangesHandler.Do(new ProcessCommand(() =>
            {
                foreach (IStep groupedStep in groupedSteps)
                {
                    if (currentChapter.Data.Steps.Remove(groupedStep))
                    {
                        List<ITransition> transitionsToStep = leadingTransitions.Where(transition => transition.Data.TargetStepReference.Entity == groupedStep).ToList();

                        if (currentChapter.Data.FirstStep == groupedStep)
                        {
                            currentChapter.Data.FirstStep = stepGroup;
                            behavior.Data.Chapter.Data.FirstStep = groupedStep;
                        }

                        foreach (ITransition transition in groupedStep.Data.Transitions.Data.Transitions)
                        {
                            if (groupedSteps.Contains(transition.Data.TargetStepReference.Entity) == false)
                            {
                                if (stepGroup.Data.Transitions.Data.Transitions[0].Data.TargetStepReference.Entity == null)
                                {
                                    stepGroup.Data.Transitions.Data.Transitions[0].Data.TargetStepReference.Set(transition.Data.TargetStepReference.Entity);
                                }

                                transition.Data.TargetStepReference.Set((IStep)null);
                            }
                        }

                        behavior.Data.Chapter.Data.Steps.Add(groupedStep);

                        if (behavior.Data.Chapter.Data.FirstStep == null && leadingTransitions.Count() > 0)
                        {
                            behavior.Data.Chapter.Data.FirstStep = groupedStep;
                        }

                        foreach (ITransition transition in transitionsToStep)
                        {
                            if (transition.Data.TargetStepReference.Entity == behavior.Data.Chapter.Data.FirstStep)
                            {
                                transition.Data.TargetStepReference.Set(stepGroup);
                            }
                            else
                            {
                                transition.Data.TargetStepReference.Set((IStep)null);
                            }
                        }
                    }
                }

                currentChapter.Data.Steps.Add(stepGroup);
                CreateStepNode(stepGroup);
                SetChapter(currentChapter);
            },
            () =>
            {
                foreach (IStep addedStep in behavior.Data.Chapter.Data.Steps)
                {
                    currentChapter.Data.Steps.Add(addedStep);
                }

                for (int i = 0; i < leadingTransitions.Count(); i++)
                {
                    leadingTransitions[i].Data.TargetStepReference.Set(storedTargetSteps[i]);
                }

                foreach (IStep step in storedTransitions.Keys)
                {
                    for (int i = 0; i < storedTransitions[step].Count(); i++)
                    {
                        step.Data.Transitions.Data.Transitions[i].Data.TargetStepReference.Set(storedTransitions[step][i]);
                    }
                }

                if (currentChapter.Data.FirstStep == stepGroup)
                {
                    currentChapter.Data.FirstStep = behavior.Data.Chapter.Data.FirstStep;
                }

                currentChapter.Data.Steps.Remove(stepGroup);
                SetChapter(currentChapter);
            }
            ));
        }

        /// <summary>
        /// Displays the specified chapter.
        /// </summary>        
        public void SetChapter(IChapter chapter)
        {
            IChapter previousChapter = GlobalEditorHandler.GetCurrentChapter();
            currentChapter = chapter;

            if (chapter != previousChapter)
            {
                if (previousChapter != null)
                {
                    previousChapter.ChapterMetadata.ViewTransform = new ViewTransform(viewTransform.position, viewTransform.scale);
                }

                GlobalEditorHandler.SetCurrentChapter(chapter);

                if (chapter?.ChapterMetadata.ViewTransform != null)
                {
                    viewTransform.position = chapter.ChapterMetadata.ViewTransform.Position;
                    viewTransform.scale = chapter.ChapterMetadata.ViewTransform.Scale;
                }
                else
                {
                    viewTransform.scale = Vector3.one;

                    if (contentRect.height > 0)
                    {
                        viewTransform.position = new Vector2(defaultViewTransform.x, (int)(contentRect.height / 2));
                    }
                    else
                    {
                        viewTransform.position = defaultViewTransform;
                    }
                }
            }

            nodes.ForEach(RemoveElement);
            edges.ForEach(RemoveElement);

            if (chapter == null)
            {
                entryNode = null;
                return;
            }

            entryNode = new EntryPointNode { Position = Vector2.zero };
            AddElement(entryNode);

            GenerateNodes(currentChapter);

            foreach (ProcessGraphNode node in nodes.ToList().Where(n => n is ProcessGraphNode).Select(n => n as ProcessGraphNode))
            {
                RefreshNode(node);
            }
        }

        private void OnElementsPasted(string operationName, string data)
        {
            IProcessSerializer serializer = EditorConfigurator.Instance.Serializer;
            IProcess clipboardProcess = null;

            try
            {
                clipboardProcess = serializer.ProcessFromByteArray(Encoding.UTF8.GetBytes(data));
            }
#pragma warning disable 168
            catch (JsonReaderException exception)
            {
                EditorUtility.DisplayDialog("Excessive serialization depth", "It was not possible to paste the clipboard data as it contains too many nested entities.", "Ok");
                return;
            }
            catch (PefSyntaxException exception) when (UsesPef)
            {
                UnityEngine.Debug.LogException(exception);
                EditorUtility.DisplayDialog("Clipboard", "Could not read clipboard content.", "Ok");
                return;
            }
            catch (InvalidDataException exception) when (UsesPef)
            {
                UnityEngine.Debug.LogException(exception);
                EditorUtility.DisplayDialog("Clipboard", "Could not read clipboard content.", "Ok");
                return;
            }
#pragma warning restore 168

            IChapter storedChapter = currentChapter;
            Vector2 pasteOrigin = new Vector2
                (
                    clipboardProcess.Data.FirstChapter.Data.Steps.Select(step => step.StepMetadata.Position).Min(position => position.x),
                    clipboardProcess.Data.FirstChapter.Data.Steps.Select(step => step.StepMetadata.Position).Min(position => position.y)
                );

            RevertableChangesHandler.Do(new ProcessCommand(
            () =>
            {
                ClearSelection();

                foreach (IStep step in clipboardProcess.Data.FirstChapter.Data.Steps)
                {
                    foreach (ITransition transition in step.Data.Transitions.Data.Transitions.Where(transition => clipboardProcess.Data.FirstChapter.Data.Steps.Contains(transition.Data.TargetStepReference.Entity) == false))
                    {
                        transition.Data.TargetStepReference.Set((IStep)null);
                    }

#if ENABLE_INPUT_SYSTEM
                    step.StepMetadata.Position += contentViewContainer.WorldToLocal(UnityEngine.InputSystem.Mouse.current.position.ReadValue() / EditorGUIUtility.pixelsPerPoint) - pasteOrigin;
#else
                    step.StepMetadata.Position += new Vector2(20, 20);
#endif
                    currentChapter.Data.Steps.Add(step);
                }

                IEnumerable<ProcessGraphNode> steps = GenerateNodes(clipboardProcess.Data.FirstChapter);

                foreach (ProcessGraphNode step in steps)
                {
                    AddToSelection(step);
                    RefreshNode(step);
                }
            },
            () =>
            {
                foreach (IStep step in clipboardProcess.Data.FirstChapter.Data.Steps)
                {
                    SetChapter(storedChapter);
                    DeleteStep(step);
                    SetChapter(currentChapter);
                }
            }
            ));
        }

        private string OnElementsSerialized(IEnumerable<GraphElement> elements)
        {
            IProcess clipboardProcess = EntityFactory.CreateProcess("Clipboard Process");

            clipboardProcess.Data.FirstChapter.Data.Steps = elements.Where(node => node is ProcessGraphNode)
                .Select(node => ((ProcessGraphNode)node).EntryPoint)
                .Where(entryPoint => entryPoint != null)
                .ToList();

            IProcess clonedProcess = EditorConfigurator.Instance.EntityCloner.Clone(clipboardProcess);
            byte[] bytes = EditorConfigurator.Instance.Serializer.ProcessToByteArray(clonedProcess);

            return Encoding.UTF8.GetString(bytes);
        }

        private GraphViewChange OnGraphChanged(GraphViewChange change)
        {
            if (change.elementsToRemove != null)
            {
                IEnumerable<Edge> removedEdges = change.elementsToRemove.Where(e => e is Edge).Select(e => e as Edge);
                IEnumerable<ProcessGraphNode> removedNodes = change.elementsToRemove.Where(e => e is ProcessGraphNode).Select(e => e as ProcessGraphNode);
                Dictionary<Edge, List<Port>> storedEdgeIO = new Dictionary<Edge, List<Port>>();
                Dictionary<ProcessGraphNode, List<ITransition>> incomingTransitions = new Dictionary<ProcessGraphNode, List<ITransition>>();
                IChapter storedChapter = currentChapter;

                foreach (ProcessGraphNode node in removedNodes)
                {
                    if (node.EntryPoint != null)
                    {
                        incomingTransitions.Add(node, currentChapter.Data.Steps.SelectMany(s => s.Data.Transitions.Data.Transitions).Where(transition => transition.Data.TargetStepReference.Entity == node.EntryPoint).ToList());
                    }
                }

                foreach (Edge edge in removedEdges)
                {
                    List<Port> nodes = new List<Port>() { edge.output, edge.input };
                    storedEdgeIO.Add(edge, nodes);
                }

                RevertableChangesHandler.Do(new ProcessCommand(
                    () =>
                    {
                        foreach (Edge edge in removedEdges)
                        {
                            ProcessGraphNode node = edge.output.node as ProcessGraphNode;

                            if (node == null)
                            {
                                continue;
                            }

                            if (node.IsEntryPoint)
                            {
                                currentChapter.Data.FirstStep = null;
                            }
                            else
                            {
                                node.SetOutput(node.outputContainer.IndexOf(edge.output), null);
                            }

                            node.UpdateOutputPortName(edge.output, null);
                        }

                        foreach (ProcessGraphNode node in removedNodes)
                        {
                            foreach (ITransition transition in incomingTransitions[node])
                            {
                                transition.Data.TargetStepReference.Set((IStep)null);
                            }

                            node.RemoveFromChapter(currentChapter);
                            node.RemoveFromHierarchy();

                            UpdateLeadingNodes(node);
                        }
                    },
                    () =>
                    {
                        SetChapter(storedChapter);

                        foreach (ProcessGraphNode node in removedNodes)
                        {
                            node.AddToChapter(storedChapter);
                            AddElement(node);

                            foreach (ITransition transition in incomingTransitions[node])
                            {
                                transition.Data.TargetStepReference.Set(node.EntryPoint);
                            }
                        }

                        foreach (Edge edge in removedEdges)
                        {
                            Port outputPort = storedEdgeIO[edge][0];
                            ProcessGraphNode output = outputPort.node as ProcessGraphNode;
                            ProcessGraphNode input = storedEdgeIO[edge][1].node as ProcessGraphNode;

                            if (output == null || input == null)
                            {
                                continue;
                            }

                            if (output.IsEntryPoint)
                            {
                                storedChapter.Data.FirstStep = input.EntryPoint;
                            }
                            else
                            {
                                IStep targetStep = output.Outputs[output.outputContainer.IndexOf(outputPort)];

                                if (targetStep == null)
                                {
                                    output.SetOutput(output.outputContainer.IndexOf(outputPort), input.EntryPoint);
                                }
                            }

                            ((ProcessGraphNode)outputPort.node).UpdateOutputPortName(outputPort, input);
                            SetChapter(currentChapter);
                        }
                    }
                    ));
            }

            if (change.movedElements != null)
            {
                Dictionary<ProcessGraphNode, Vector2> oldPositions = new Dictionary<ProcessGraphNode, Vector2>();
                Dictionary<ProcessGraphNode, Vector2> newPositions = new Dictionary<ProcessGraphNode, Vector2>();
                foreach (ProcessGraphNode node in change.movedElements.OfType<ProcessGraphNode>().Where(node => node.EntryPoint != null))
                {
                    // GraphView layout rounds to screen pixels. The inline offsets still hold the drag's canvas coordinates.
                    Vector2 position = new Vector2(node.style.left.value.value, node.style.top.value.value);
                    if (!node.Position.Equals(position))
                    {
                        oldPositions.Add(node, node.Position);
                        newPositions.Add(node, position);
                    }
                }

                if (oldPositions.Count > 0)
                {
                    IChapter storedChapter = currentChapter;
                    RevertableChangesHandler.Do(new ProcessCommand(
                        () => ApplyMovedPositions(newPositions),
                        () =>
                        {
                            ApplyMovedPositions(oldPositions);
                            if (storedChapter != currentChapter)
                            {
                                SetChapter(storedChapter);
                            }
                        }
                        ));
                }
            }

            if (change.edgesToCreate != null)
            {
                foreach (Edge edge in change.edgesToCreate)
                {
                    CreateEdgeWithUndo(edge);
                }
            }

            return change;
        }

        private void ApplyMovedPositions(Dictionary<ProcessGraphNode, Vector2> positions)
        {
            foreach (KeyValuePair<ProcessGraphNode, Vector2> pair in positions)
            {
                pair.Key.Position = pair.Value;
                ProcessGraphNode visibleNode = FindStepNode(pair.Key.EntryPoint);
                if (visibleNode != null)
                {
                    visibleNode.SetPosition(new Rect(pair.Value, visibleNode.contentRect.size));
                }
            }
        }

        internal bool TryReadStepSize(IStep step, out Vector2 size)
        {
            ProcessGraphNode node = FindStepNode(step);
            size = node == null ? Vector2.zero : node.layout.size;
            return node?.panel != null && size.x > 0 && size.y > 0 &&
                !float.IsInfinity(size.x) && !float.IsInfinity(size.y);
        }

        internal void RefreshStepPositions(IReadOnlyCollection<Guid> stepIds)
        {
            foreach (ProcessGraphNode node in nodes.OfType<ProcessGraphNode>())
            {
                if (node.EntryPoint != null && stepIds.Contains(node.EntryPoint.Id))
                {
                    Rect rect = node.GetPosition();
                    rect.position = node.Position;
                    node.SetPosition(rect);
                }
            }
        }

        internal void RefreshChapterStructure(IChapter chapter)
        {
            IStep inspectedStep = GlobalEditorHandler.GetCurrentStep();
            HashSet<Guid> selectedSteps = selection.OfType<ProcessGraphNode>()
                .Where(node => node.EntryPoint != null)
                .Select(node => node.EntryPoint.Id)
                .ToHashSet();
            bool keepSelection = ReferenceEquals(chapter, currentChapter);
            ClearSelection();
            SetChapter(chapter);

            if (inspectedStep != null && (chapter == null || !chapter.Data.Steps.Contains(inspectedStep)))
            {
                GlobalEditorHandler.ChangeCurrentStep(null);
            }

            if (keepSelection)
            {
                foreach (ProcessGraphNode node in nodes.OfType<ProcessGraphNode>())
                {
                    if (node.EntryPoint != null && selectedSteps.Contains(node.EntryPoint.Id))
                    {
                        AddToSelection(node);
                    }
                }
            }
        }

        private void CreateEdgeWithUndo(Edge edge)
        {
            ProcessGraphNode targetNode = edge.input.node as ProcessGraphNode;

            if (targetNode == null)
            {
                UnityEngine.Debug.LogError("Connected non-step node");
                return;
            }

            ProcessGraphNode startNode = edge.output.node as ProcessGraphNode;

            if (startNode == null)
            {
                UnityEngine.Debug.LogError("Connected non-step node");
                return;
            }

            IChapter storedChapter = currentChapter;

            RevertableChangesHandler.Do(new ProcessCommand(
                () =>
                {
                    if (startNode.IsEntryPoint)
                    {
                        currentChapter.Data.FirstStep = targetNode.EntryPoint;
                        ((ProcessGraphNode)edge.output.node).UpdateOutputPortName(edge.output, targetNode);
                    }
                    else
                    {
                        startNode.SetOutput(startNode.outputContainer.IndexOf(edge.output), targetNode.EntryPoint);
                        ((ProcessGraphNode)edge.output.node).UpdateOutputPortName(edge.output, targetNode);
                    }
                },
                () =>
                {
                    if (startNode.IsEntryPoint)
                    {
                        storedChapter.Data.FirstStep = null;
                        ((ProcessGraphNode)edge.output.node).UpdateOutputPortName(edge.output, null);
                    }
                    else
                    {
                        startNode.SetOutput(startNode.outputContainer.IndexOf(edge.output), null);
                        ((ProcessGraphNode)edge.output.node).UpdateOutputPortName(edge.output, null);
                    }

                    RemoveElement(edge);

                    if (currentChapter != storedChapter)
                    {
                        SetChapter(storedChapter);
                    }
                }
                ));
        }

        private void DeleteStep(IStep step)
        {
            if (currentChapter.ChapterMetadata.LastSelectedStep == step)
            {
                currentChapter.ChapterMetadata.LastSelectedStep = null;
                GlobalEditorHandler.ChangeCurrentStep(null);
            }

            currentChapter.Data.Steps.Remove(step);
        }

        private void LinkNodes(Port output, Port input)
        {
            Edge edge = new Edge
            {
                output = output,
                input = input,
            };

            AddElement(edge);
            edge.input.Connect(edge);
            edge.output.Connect(edge);

            ((ProcessGraphNode)output.node).UpdateOutputPortName(output, input.node);
        }

        private IEnumerable<ProcessGraphNode> GenerateNodes(IChapter chapter)
        {
            return chapter.Data.Steps.Select(CreateStepNode).ToList();
        }

        private ProcessGraphNode FindStepNode(IStep step)
        {
            if (step == null)
            {
                return null;
            }

            return nodes.ToList().FirstOrDefault(n => n is ProcessGraphNode && ((ProcessGraphNode)n).EntryPoint == step) as ProcessGraphNode;
        }

        private void LinkNode(ProcessGraphNode node)
        {
            if (node.EntryPoint != null)
            {
                LinkStepNode(node.EntryPoint);
            }
            else if (node is EntryPointNode)
            {
                ProcessGraphNode firstNode = FindStepNode(currentChapter.Data.FirstStep);

                if (firstNode != null)
                {
                    LinkNodes(node.outputContainer[0].Query<Port>(), firstNode.inputContainer[0].Query<Port>());
                }
            }
        }

        private void LinkStepNode(IStep step)
        {
            foreach (ITransition transition in step.Data.Transitions.Data.Transitions)
            {
                Port outputPort = FindStepNode(step).outputContainer[step.Data.Transitions.Data.Transitions.IndexOf(transition)] as Port;

                if (transition.Data.TargetStepReference.Entity != null && outputPort != null)
                {
                    ProcessGraphNode target = FindStepNode(transition.Data.TargetStepReference.Entity);
                    LinkNodes(outputPort, target.inputContainer[0].Query<Port>());
                }
            }
        }

        private void CreateStepNodeWithUndo(IStep step)
        {
            IChapter storedChapter = currentChapter;

            RevertableChangesHandler.Do(new ProcessCommand(
            () =>
            {
                CreateStepNode(step);
            },
            () =>
            {
                DeleteStep(step);
                SetChapter(storedChapter);
            }
            ));
        }

        private ProcessGraphNode CreateStepNode(IStep step)
        {
            // Legacy steps use the default node without changing the saved step type.
            string stepType = string.IsNullOrEmpty(step.StepMetadata.StepType) ? "default" : step.StepMetadata.StepType;
            IStepNodeInstantiator instantiator = instantiators.FirstOrDefault(i => i.StepType == stepType);

            if (instantiator == null)
            {
                UnityEngine.Debug.LogError($"Impossible to find correct visualization for type '{step.StepMetadata.StepType}' used in step '{step.Data.Name}'. Things might not look as expected.");
                instantiator = instantiators.First(i => i.StepType == "default");
            }

            ProcessGraphNode node = instantiator.InstantiateNode(step);
            AddElement(node);
            return node;
        }

        private IEnumerable<ProcessGraphNode> GetLeadingNodes(ProcessGraphNode targetNode)
        {
            List<ProcessGraphNode> leadingNodes = new List<ProcessGraphNode>();

            if (targetNode.EntryPoint == null)
            {
                return leadingNodes;
            }

            foreach (Node node in nodes.ToList())
            {
                ProcessGraphNode processGraphNode = node as ProcessGraphNode;

                if (processGraphNode != null && processGraphNode.Outputs.Contains(targetNode.EntryPoint))
                {
                    leadingNodes.Add(processGraphNode);
                }
            }

            return leadingNodes;
        }
    }
}
