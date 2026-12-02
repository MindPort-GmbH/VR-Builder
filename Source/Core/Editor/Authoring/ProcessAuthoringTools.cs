// Copyright (c) 2026 MindPort GmbH

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Conditions;
using VRBuilder.Core.Editor.ProcessAssets;
using VRBuilder.Core.SceneObjects;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>JSON actions shared by integrations running on the Unity editor thread.</summary>
    public static class ProcessAuthoringTools
    {
        private static readonly Dictionary<Guid, ProcessAuthoringDocument> Documents = new Dictionary<Guid, ProcessAuthoringDocument>();

        /// <summary>Executes one authoring action and returns its result or a structured error.</summary>
        public static JObject Execute(string action, JObject args)
        {
            try
            {
                JObject result = Dispatch(action, args ?? new JObject());
                result.Add("ok", true);
                return result;
            }
            catch (Exception exception)
            {
                var error = new JObject
                {
                    ["action"] = action,
                    ["message"] = exception.Message,
                };
                for (Exception cause = exception; cause != null; cause = cause.InnerException)
                {
                    if (cause is OperationFailure operation)
                    {
                        error["operationIndex"] = operation.Index;
                        break;
                    }
                }

                return new JObject { ["ok"] = false, ["error"] = error };
            }
        }

        private static JObject Dispatch(string action, JObject args)
        {
            switch (action)
            {
                case "discover":
                    return new JObject
                    {
                        ["actions"] = new JObject
                        {
                            ["discover"] = "List type and action metadata.",
                            ["describe"] = "Supply typeKey to describe one supported type.",
                            ["create"] = "Supply directory and name to create an unsaved process and return its handle.",
                            ["open"] = "Supply directory and name to open a saved process and return its handle.",
                            ["read"] = "Supply handle to list the process graph.",
                            ["apply"] = "Supply handle, optional name, and a nonempty operations array.",
                            ["save"] = "Supply handle to persist a process.",
                            ["close"] = "Supply handle to release it. Save first to retain edits on disk.",
                        },
                        ["operations"] = new JObject
                        {
                            ["addChapter"] = "parentId of process or parallel chapter behavior, name, optional index and isOptional.",
                            ["addStep"] = "parentId of chapter, name, optional index.",
                            ["addTransition"] = "parentId of step, optional index.",
                            ["addBehavior"] = "parentId of step or behavior sequence, typeKey, optional index.",
                            ["addCondition"] = "parentId of transition, typeKey, optional index.",
                            ["setNestedChapter"] = "parentId of single-chapter behavior, targetId of existing chapter or name to create one.",
                            ["setNestedChapterOptional"] = "parentId of parallel chapter behavior, id of child chapter, isOptional.",
                            ["removeChapter"] = "parentId of process or parallel chapter behavior, id of chapter.",
                            ["removeStep"] = "parentId of chapter, id of step, optional targetId of replacement.",
                            ["removeTransition"] = "parentId of step, id of transition.",
                            ["removeBehavior"] = "parentId of step or behavior sequence, id of behavior.",
                            ["removeCondition"] = "parentId of transition, id of condition.",
                            ["moveChapter"] = "parentId of process or parallel chapter behavior, id of chapter, index.",
                            ["moveStep"] = "parentId of chapter, id of step, index.",
                            ["setFirstStep"] = "parentId of chapter, id of first step.",
                            ["connect"] = "parentId of chapter, id of transition, targetId of step. Omit targetId to disconnect.",
                            ["rename"] = "id of renameable element, name.",
                            ["setStepDescription"] = "id of step, value with the description text.",
                            ["setParameter"] = "id of element, parameter using the exact persisted name, value in PEF-compatible JSON.",
                            ["fixIt"] = "id of element, parameter of its scene reference, targetId of a scene GameObject as Unity GlobalObjectId or VR Builder GUID.",
                            ["bind"] = "id of element, parameter of its scene reference, value as an array of GameObject GlobalObjectIds or VR Builder GUIDs.",
                        },
                        ["batchAliases"] = "For an add or a newly created nested chapter, set id to a unique alias beginning with $. Use that alias in any other ID field in the same batch.",
                        ["types"] = JArray.FromObject(ProcessAuthoringCatalogue.List(), Serializer()),
                    };
                case "describe":
                    string key = String(args, "typeKey");
                    var description = ProcessAuthoringCatalogue.Describe(key) ??
                        throw new ArgumentException($"Unsupported type key '{key}'. Use discover to list supported keys.");
                    return new JObject { ["type"] = JObject.FromObject(description, Serializer()) };
                case "create":
                    return Track(ProcessAuthoringDocument.Create(String(args, "directory"), String(args, "name")));
                case "open":
                    return Track(ProcessAuthoringDocument.Open(String(args, "directory"), String(args, "name")));
                case "read":
                    return Read(Document(args));
                case "apply":
                    return Apply(Document(args), args);
                case "save":
                    ProcessAuthoringDocument document = Document(args);
                    document.Save();
                    return Summary(document);
                case "close":
                    ProcessAuthoringDocument closed = Document(args);
                    Documents.Remove(closed.Process.Id);
                    return Summary(closed);
                default:
                    throw new ArgumentException($"Unknown authoring action '{action}'. Use discover to list actions.");
            }
        }

        private static JObject Track(ProcessAuthoringDocument document)
        {
            if (!Documents.TryAdd(document.Process.Id, document))
            {
                throw new InvalidOperationException($"Process '{document.Process.Id:D}' is already open. Use its existing handle.");
            }

            return Summary(document);
        }

        private static ProcessAuthoringDocument Document(JObject args)
        {
            string handle = String(args, "handle");
            if (!Guid.TryParse(handle, out Guid id) || !Documents.TryGetValue(id, out ProcessAuthoringDocument document))
            {
                throw new ArgumentException($"Unknown process handle '{handle}'. Open or create a process first.");
            }

            return document;
        }

        private static JObject Summary(ProcessAuthoringDocument document)
        {
            return new JObject
            {
                ["handle"] = document.Process.Id.ToString("D"),
                ["name"] = document.Process.Data.Name,
                ["directory"] = document.Directory,
                ["diagnostics"] = new JArray(document.Diagnostics),
            };
        }

        private static JObject Read(ProcessAuthoringDocument document)
        {
            var result = Summary(document);
            var elements = new JArray();
            PefValueContext context = ValueContext();
            foreach (IEntity entity in PefProcessMapper.Shared.Walk(document.Process))
            {
                var data = ((IDataOwner)entity).Data;
                IEntity parent = entity.Parent;
                if (parent is IBehaviorCollection || parent is ITransitionCollection)
                {
                    parent = parent.Parent;
                }

                var element = new JObject
                {
                    ["id"] = entity.Id.ToString("D"),
                    ["parentId"] = parent?.Id.ToString("D"),
                    ["name"] = PefProcessMapper.Shared.NameOf(data),
                };
                switch (entity)
                {
                    case IProcess _:
                        element["kind"] = "process";
                        break;
                    case IChapter chapter:
                        element["kind"] = "chapter";
                        element["firstStepId"] = chapter.Data.FirstStep?.Id.ToString("D");
                        if (parent is ExecuteChaptersBehavior parallel)
                        {
                            element["isOptional"] = parallel.Data.SubChapters.First(item => ReferenceEquals(item.Chapter, chapter)).IsOptional;
                        }
                        break;
                    case IStep step:
                        element["kind"] = "step";
                        element["description"] = step.Data.Description;
                        break;
                    case ITransition transition:
                        element["kind"] = "transition";
                        Guid target = transition.Data.TargetStepReference.Id;
                        element["targetId"] = target == Guid.Empty ? null : target.ToString("D");
                        break;
                    default:
                        ReadTyped(entity, data, context, element);
                        break;
                }

                elements.Add(element);
            }

            result["elements"] = elements;
            return result;
        }

        private static void ReadTyped(IEntity entity, IData data, PefValueContext context, JObject element)
        {
            element["kind"] = entity is IBehavior ? "behavior" : "condition";
            bool supported = ProcessAuthoringCatalogue.IsSupported(entity.GetType());
            element["supported"] = supported;
            switch (entity)
            {
                case FallbackBehavior behavior:
                    element["typeKey"] = behavior.TypeKey;
                    element["parameters"] = ToJson(behavior.Parameters);
                    return;
                case FallbackCondition condition:
                    element["typeKey"] = condition.TypeKey;
                    element["parameters"] = ToJson(condition.Parameters);
                    return;
            }

            context.Registry.TryGetKey(entity.GetType(), out string key);
            element["typeKey"] = key;
            if (!supported)
            {
                return;
            }

            var parameters = new JObject();
            var diagnostics = new JArray();
            foreach (PefParameterMember parameter in PefParameterCatalogue.Of(data.GetType()).Members)
            {
                try
                {
                    int previous = context.Messages.Count;
                    parameters[parameter.Name] = ToJson(PefMemberValues.ToNode(parameter, data, parameter.Get(data), parameter.Name, context));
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

            element["parameters"] = parameters;
            if (diagnostics.Count != 0)
            {
                element["diagnostics"] = diagnostics;
            }
        }

        private static JObject Apply(ProcessAuthoringDocument document, JObject args)
        {
            if (!(args["operations"] is JArray list) || list.Count == 0)
            {
                throw new ArgumentException("Supply at least one operation in the operations array.");
            }

            var entities = PefProcessMapper.Shared.Walk(document.Process).ToDictionary(entity => entity.Id);
            var aliases = new Dictionary<string, IEntity>(StringComparer.Ordinal);
            var created = new Dictionary<int, IEntity>();
            for (int index = 0; index < list.Count; index++)
            {
                try
                {
                    JObject operation = RequireObject(list[index]);
                    IEntity entity = CreateDetached(operation);
                    if (entity == null)
                    {
                        continue;
                    }

                    string alias = String(operation, "id", optional: true);
                    if (alias != null && (!alias.StartsWith("$", StringComparison.Ordinal) || alias.Length < 2 || !aliases.TryAdd(alias, entity)))
                    {
                        throw new ArgumentException("A new element id must be a unique alias beginning with $.");
                    }

                    entities.Add(entity.Id, entity);
                    created.Add(index, entity);
                }
                catch (Exception exception)
                {
                    throw new OperationFailure(index, exception);
                }
            }

            PefValueContext context = ValueContext(new PefEntityLookup(entities));
            var operations = new ProcessAuthoringOperation[list.Count];
            for (int index = 0; index < list.Count; index++)
            {
                try
                {
                    created.TryGetValue(index, out IEntity entity);
                    operations[index] = Locate(Parse((JObject)list[index], entity, entities, aliases, context), index);
                }
                catch (Exception exception)
                {
                    throw new OperationFailure(index, exception);
                }
            }

            document.Apply(String(args, "name", optional: true) ?? "Author VR Builder process", operations);
            var result = Summary(document);
            result["created"] = new JArray(created.OrderBy(item => item.Key).Select(item => new JObject
            {
                ["operationIndex"] = item.Key,
                ["alias"] = (string)list[item.Key]["id"],
                ["id"] = item.Value.Id.ToString("D"),
            }));
            return result;
        }

        private static JObject RequireObject(JToken token) =>
            token as JObject ?? throw new ArgumentException("Each operation must be a JSON object.");

        private static IEntity CreateDetached(JObject operation)
        {
            switch (String(operation, "operation"))
            {
                case "addChapter":
                    return ProcessAuthoringOperations.CreateChapter(String(operation, "name"));
                case "addStep":
                    return ProcessAuthoringOperations.CreateStep(String(operation, "name"));
                case "addTransition":
                    return ProcessAuthoringOperations.CreateTransition();
                case "addBehavior":
                case "addCondition":
                    return ProcessAuthoringOperations.CreateEntity(String(operation, "typeKey"));
                case "setNestedChapter" when operation["name"] != null:
                    if (operation["targetId"] != null)
                    {
                        throw new ArgumentException("Supply name to create a nested chapter or targetId for an existing chapter.");
                    }

                    return ProcessAuthoringOperations.CreateChapter(String(operation, "name"));
                default:
                    return null;
            }
        }

        private static ProcessAuthoringOperation Parse(JObject operation, IEntity created, Dictionary<Guid, IEntity> entities,
            Dictionary<string, IEntity> aliases, PefValueContext context)
        {
            IEntity Find(string field, bool optional = false)
            {
                string text = String(operation, field, optional);
                if (text == null)
                {
                    return null;
                }

                if (aliases.TryGetValue(text, out IEntity alias))
                {
                    return alias;
                }

                if (Guid.TryParse(text, out Guid id) && entities.TryGetValue(id, out IEntity existing))
                {
                    return existing;
                }

                throw new ArgumentException($"'{field}' references unknown element '{text}'. Use a process element ID or a batch alias.");
            }

            T As<T>(IEntity entity, string field) where T : class, IEntity =>
                entity as T ?? throw new ArgumentException($"'{field}' must be an element of type {typeof(T).Name}.");

            IEntity Id() => Find("id");
            IEntity Parent() => Find("parentId");
            int Index(bool optional = true) => Integer(operation, "index", optional ? -1 : (int?)null);
            string verb = String(operation, "operation");
            switch (verb)
            {
                case "addChapter":
                    if (Parent() is ExecuteChaptersBehavior parallel)
                    {
                        return ProcessAuthoringOperations.AddChapter(parallel, (IChapter)created, Boolean(operation, "isOptional", false), Index());
                    }

                    return ProcessAuthoringOperations.AddChapter(As<IProcess>(Parent(), "parentId"), (IChapter)created, Index());
                case "addStep":
                    return ProcessAuthoringOperations.AddStep(As<IChapter>(Parent(), "parentId"), (IStep)created, Index());
                case "addTransition":
                    return ProcessAuthoringOperations.AddTransition(As<IStep>(Parent(), "parentId"), (ITransition)created, Index());
                case "addBehavior":
                    IBehavior behavior = As<IBehavior>(created, "typeKey");
                    return Parent() is BehaviorSequence sequence
                        ? ProcessAuthoringOperations.AddBehavior(sequence, behavior, Index())
                        : ProcessAuthoringOperations.AddBehavior(As<IStep>(Parent(), "parentId"), behavior, Index());
                case "addCondition":
                    return ProcessAuthoringOperations.AddCondition(As<ITransition>(Parent(), "parentId"), As<ICondition>(created, "typeKey"), Index());
                case "setNestedChapter":
                    IEntity chapter = created ?? Find("targetId", optional: true);
                    return ProcessAuthoringOperations.SetNestedChapter(As<ExecuteChapterBehavior>(Parent(), "parentId"),
                        chapter == null ? null : As<IChapter>(chapter, "targetId"));
                case "setNestedChapterOptional":
                    return ProcessAuthoringOperations.SetNestedChapterOptional(As<ExecuteChaptersBehavior>(Parent(), "parentId"),
                        As<IChapter>(Id(), "id"), Boolean(operation, "isOptional"));
                case "removeChapter":
                    return Parent() is ExecuteChaptersBehavior nested
                        ? ProcessAuthoringOperations.RemoveChapter(nested, As<IChapter>(Id(), "id"))
                        : ProcessAuthoringOperations.RemoveChapter(As<IProcess>(Parent(), "parentId"), As<IChapter>(Id(), "id"));
                case "removeStep":
                    IEntity replacement = Find("targetId", optional: true);
                    return ProcessAuthoringOperations.RemoveStep(As<IChapter>(Parent(), "parentId"), As<IStep>(Id(), "id"),
                        replacement == null ? null : As<IStep>(replacement, "targetId"));
                case "removeTransition":
                    return ProcessAuthoringOperations.RemoveTransition(As<IStep>(Parent(), "parentId"), As<ITransition>(Id(), "id"));
                case "removeBehavior":
                    return Parent() is BehaviorSequence fromSequence
                        ? ProcessAuthoringOperations.RemoveBehavior(fromSequence, As<IBehavior>(Id(), "id"))
                        : ProcessAuthoringOperations.RemoveBehavior(As<IStep>(Parent(), "parentId"), As<IBehavior>(Id(), "id"));
                case "removeCondition":
                    return ProcessAuthoringOperations.RemoveCondition(As<ITransition>(Parent(), "parentId"), As<ICondition>(Id(), "id"));
                case "moveChapter":
                    return Parent() is ExecuteChaptersBehavior moveNested
                        ? ProcessAuthoringOperations.MoveChapter(moveNested, As<IChapter>(Id(), "id"), Index(false))
                        : ProcessAuthoringOperations.MoveChapter(As<IProcess>(Parent(), "parentId"), As<IChapter>(Id(), "id"), Index(false));
                case "moveStep":
                    return ProcessAuthoringOperations.MoveStep(As<IChapter>(Parent(), "parentId"), As<IStep>(Id(), "id"), Index(false));
                case "setFirstStep":
                    return ProcessAuthoringOperations.SetFirstStep(As<IChapter>(Parent(), "parentId"), As<IStep>(Id(), "id"));
                case "connect":
                    IEntity target = Find("targetId", optional: true);
                    return ProcessAuthoringOperations.ConnectTransition(As<IChapter>(Parent(), "parentId"), As<ITransition>(Id(), "id"),
                        target == null ? null : As<IStep>(target, "targetId"));
                case "rename":
                    return ProcessAuthoringOperations.Rename(Id(), String(operation, "name"));
                case "setStepDescription":
                    return ProcessAuthoringOperations.SetStepDescription(As<IStep>(Id(), "id"), String(operation, "value", allowEmpty: true));
                case "setParameter":
                    return SetParameter(Id(), operation, context, () => Find("value", optional: true));
                case "fixIt":
                case "bind":
                    return SceneOperation(Id(), operation, verb == "fixIt", context);
                default:
                    throw new ArgumentException($"Unknown operation '{verb}'. Use discover to list available operations.");
            }
        }

        private static ProcessAuthoringOperation SetParameter(IEntity entity, JObject operation, PefValueContext context, Func<IEntity> reference)
        {
            string name = String(operation, "parameter");
            PefParameterMember parameter = Parameter(entity, name);
            JToken token = operation["value"] ?? throw new ArgumentException("Supply value for the parameter. Use null to clear a nullable parameter.");
            context.Registry.TryGetKey(entity.GetType(), out string key);
            ProcessAuthoringParameterDescriptor descriptor = ProcessAuthoringCatalogue.Describe(key).Parameters.First(item => item.Name == name);
            ValidateValue(descriptor, token);
            if (entity is GoToChapterBehavior && name == "Chapter")
            {
                return ProcessAuthoringOperations.SetParameter(entity, name, reference());
            }

            object value = token.Type == JTokenType.Null ? null :
                PefMemberValues.FromNode(parameter, FromJson(token, entity.GetType(), context.Registry), name, context);
            return ProcessAuthoringOperations.SetParameter(entity, name, value);
        }

        private static void ValidateValue(ProcessAuthoringParameterDescriptor parameter, JToken value)
        {
            if (value.Type == JTokenType.Float || value.Type == JTokenType.Integer)
            {
                double number = (double)value;
                if (parameter.Minimum.HasValue && number < parameter.Minimum.Value)
                {
                    throw new ArgumentException($"'{parameter.Name}' must be at least {parameter.Minimum.Value:G}.");
                }

                if (parameter.Maximum.HasValue && number > parameter.Maximum.Value)
                {
                    throw new ArgumentException($"'{parameter.Name}' must be at most {parameter.Maximum.Value:G}.");
                }
            }

            if (parameter.AllowedValues.Count == 0 || value.Type == JTokenType.Null)
            {
                return;
            }

            JToken choice = value is JObject mapping ? mapping[PefValueConverters.TypeKey] : value;
            if (choice?.Type == JTokenType.String)
            {
                string text = (string)choice;
                if (parameter.AllowedValues.Contains(text, StringComparer.Ordinal) ||
                    parameter.ValueType.IsDefined(typeof(FlagsAttribute), false) &&
                    text.Split(',').All(name => parameter.AllowedValues.Contains(name.Trim(), StringComparer.Ordinal)))
                {
                    return;
                }
            }

            throw new ArgumentException($"'{parameter.Name}' must use an allowed value: {string.Join(", ", parameter.AllowedValues)}.");
        }

        private static ProcessAuthoringOperation SceneOperation(IEntity entity, JObject operation, bool fixIt, PefValueContext context)
        {
            string name = String(operation, "parameter");
            PefParameterMember parameter = Parameter(entity, name);
            if (!typeof(ProcessSceneReferenceBase).IsAssignableFrom(parameter.ValueType))
            {
                throw new ArgumentException($"Parameter '{name}' does not hold a scene reference.");
            }

            var data = ((IDataOwner)entity).Data;
            var fresh = (ProcessSceneReferenceBase)context.FromNode(PefNode.Sequence(), parameter.ValueType, name);
            if (fixIt)
            {
                return ProcessAuthoringSceneOperations.FixIt(SceneObject(String(operation, "targetId")), fresh.GetReferenceType());
            }

            if (!(operation["value"] is JArray targets))
            {
                throw new ArgumentException("Supply value as an array of scene object IDs. An empty array clears the reference.");
            }

            GameObject[] objects = targets.Select(token => SceneObject(RequiredString(token, "value"))).ToArray();
            if (!fresh.AllowMultipleValues && objects.Length > 1)
            {
                throw new ArgumentException($"Parameter '{name}' accepts a single scene object.");
            }

            ProcessAuthoringOperation initialize = null;
            ProcessAuthoringOperation bind = null;
            return new ProcessAuthoringOperation($"Bind {name}", () =>
            {
                initialize = null;
                bind = null;
                var reference = (ProcessSceneReferenceBase)parameter.Get(data);
                if (reference == null)
                {
                    initialize = ProcessAuthoringOperations.SetParameter(entity, name, fresh);
                    initialize.Apply();
                    reference = fresh;
                }

                bind = ProcessAuthoringSceneOperations.Bind(reference, objects);
                bind.Apply();
            }, () =>
            {
                bind?.Undo();
                initialize?.Undo();
            });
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

        private static GameObject SceneObject(string text)
        {
            GameObject found = null;
            if (GlobalObjectId.TryParse(text, out GlobalObjectId global))
            {
                found = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(global) as GameObject;
            }
            else if (Guid.TryParse(text, out Guid id) && id != Guid.Empty)
            {
                ProcessSceneObject[] matches = UnityEngine.Object.FindObjectsByType<ProcessSceneObject>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .Where(item => item.Guid == id && item.gameObject.scene.IsValid() && item.gameObject.scene.isLoaded).ToArray();
                if (matches.Length > 1)
                {
                    throw new ArgumentException($"VR Builder scene GUID '{text}' is ambiguous. Use a GameObject GlobalObjectId.");
                }

                found = matches.SingleOrDefault()?.gameObject;
            }

            return found != null && found.scene.IsValid() && found.scene.isLoaded && !EditorUtility.IsPersistent(found) ? found :
                throw new ArgumentException($"'{text}' does not identify a GameObject in a loaded scene. Use its GlobalObjectId or VR Builder scene GUID.");
        }

        private static ProcessAuthoringOperation Locate(ProcessAuthoringOperation operation, int index)
        {
            void ApplyWithIndex()
            {
                try
                {
                    operation.Apply();
                }
                catch (Exception exception)
                {
                    throw new OperationFailure(index, exception);
                }
            }

            return operation.IsSceneOperation
                ? ProcessAuthoringOperation.Scene(operation.Description, ApplyWithIndex)
                : new ProcessAuthoringOperation(operation.Description, ApplyWithIndex, operation.Undo);
        }

        private static PefValueContext ValueContext(IPefEntityLookup lookup = null)
        {
            return new PefValueContext(PefValueConverters.Standard(PefRuntimeValueConverters.All()),
                ProcessSerializerV5.GetDefaultRegistry(), new PefParameterObjectMapper(), lookup, new PefAssetResourceLocator());
        }

        private static PefNode FromJson(JToken token, Type owner, ProcessTypeRegistry registry)
        {
            switch (token)
            {
                case JObject mapping:
                    var node = PefNode.Mapping();
                    foreach (JProperty property in mapping.Properties())
                    {
                        if (property.Name == PefValueConverters.TypeKey)
                        {
                            string key = RequiredString(property.Value, "Type");
                            if (!registry.TryGetType(key, out Type type) ||
                                type.Assembly != typeof(IProcess).Assembly && type.Assembly != owner.Assembly)
                            {
                                throw new ArgumentException($"Unsupported parameter type key '{key}'. Use a built-in value type.");
                            }
                        }

                        node.Add(property.Name, FromJson(property.Value, owner, registry));
                    }

                    return node;
                case JArray array:
                    var sequence = PefNode.Sequence();
                    foreach (JToken item in array)
                    {
                        sequence.Add(FromJson(item, owner, registry));
                    }

                    return sequence;
                default:
                    switch (token.Type)
                    {
                        case JTokenType.String: return PefNode.Text((string)token);
                        case JTokenType.Boolean: return PefNode.Bool((bool)token);
                        case JTokenType.Integer: return PefNode.Integer((long)token);
                        case JTokenType.Float: return PefValueConverters.FloatNode((double)token, "value");
                        default: throw new ArgumentException($"'{token.Type}' is not a supported PEF value. Omit optional nested keys.");
                    }
            }
        }

        private static JToken ToJson(PefNode node)
        {
            switch (node?.Kind)
            {
                case PefNodeKind.Mapping:
                    return new JObject(node.Keys.Select((key, index) => new JProperty(key, ToJson(node.ValueAt(index)))));
                case PefNodeKind.Sequence: return new JArray(node.Items.Select(ToJson));
                case PefNodeKind.Text: return new JValue(node.AsText);
                case PefNodeKind.Boolean: return new JValue(node.AsBool);
                case PefNodeKind.Integer: return new JValue(node.AsInteger);
                case PefNodeKind.Float: return new JValue(node.AsFloat);
                default: return JValue.CreateNull();
            }
        }

        private static string String(JObject args, string name, bool optional = false, bool allowEmpty = false)
        {
            JToken token = args[name];
            return optional && (token == null || token.Type == JTokenType.Null) ? null : RequiredString(token, name, allowEmpty);
        }

        private static string RequiredString(JToken token, string name, bool allowEmpty = false)
        {
            if (token?.Type == JTokenType.String && (allowEmpty || !string.IsNullOrWhiteSpace((string)token)))
            {
                return (string)token;
            }

            throw new ArgumentException($"Supply '{name}' as {(allowEmpty ? "a" : "a nonempty")} string.");
        }

        private static int Integer(JObject args, string name, int? fallback)
        {
            JToken value = args[name];
            if (value == null && fallback.HasValue)
            {
                return fallback.Value;
            }

            return value?.Type == JTokenType.Integer ? (int)value :
                throw new ArgumentException($"Supply '{name}' as an integer.");
        }

        private static bool Boolean(JObject args, string name, bool? fallback = null)
        {
            JToken value = args[name];
            if (value == null && fallback.HasValue)
            {
                return fallback.Value;
            }

            return value?.Type == JTokenType.Boolean ? (bool)value :
                throw new ArgumentException($"Supply '{name}' as a boolean.");
        }

        private static JsonSerializer Serializer() => JsonSerializer.Create(new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.None });

        private sealed class OperationFailure : Exception
        {
            public OperationFailure(int index, Exception inner) : base($"Operation {index}: {inner.Message}", inner)
            {
                Index = index;
            }

            public int Index { get; }
        }
    }
}
