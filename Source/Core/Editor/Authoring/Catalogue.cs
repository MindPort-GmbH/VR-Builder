using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VRBuilder.Core.Attributes;
using VRBuilder.Core.Behaviors;
using VRBuilder.Core.Conditions;
using VRBuilder.Core.SceneObjects;
using VRBuilder.Core.Serialization;
using VRBuilder.Core.Serialization.Pef;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>Discovers the supported VR Builder process types and their persisted parameters.</summary>
    public static class ProcessAuthoringCatalogue
    {
        private static readonly Dictionary<Assembly, IReadOnlyDictionary<Type, ProcessAuthoringTypeMetadata>> Extensions =
            new Dictionary<Assembly, IReadOnlyDictionary<Type, ProcessAuthoringTypeMetadata>>();

        private static Dictionary<string, Type> types;
        /// <summary>Registers a product assembly and its semantic metadata on the editor thread.</summary>
        public static void RegisterExtension(Assembly assembly, IReadOnlyDictionary<Type, ProcessAuthoringTypeMetadata> metadata)
        {
            if (assembly == null)
            {
                throw new ArgumentNullException(nameof(assembly));
            }

            if (metadata != null && metadata.Keys.Any(type => type.Assembly != assembly))
            {
                throw new ArgumentException("Extension metadata must describe types from the registered assembly.", nameof(metadata));
            }

            Extensions[assembly] = metadata;
            types = null;
        }

        /// <summary>Returns the type for a supported PEF key, or null if the key cannot be authored.</summary>
        public static Type ResolveType(string key)
        {
            types ??= Discover();
            return key != null && types.TryGetValue(key, out Type type) ? type : null;
        }

        internal static bool IsSupported(Type type)
        {
            return type != null && ProcessSerializerV5.GetDefaultRegistry().TryGetKey(type, out string key) &&
                ResolveType(key) == type;
        }

        /// <summary>Returns the description of a supported PEF key, or null if the key cannot be authored.</summary>
        public static ProcessAuthoringTypeDescriptor Describe(string key)
        {
            Type type = ResolveType(key);
            return type == null ? null : Describe(key, type);
        }

        /// <summary>Lists all supported PEF keys in ordinal order, with their authoring metadata.</summary>
        public static IReadOnlyList<ProcessAuthoringTypeDescriptor> List()
        {
            types ??= Discover();
            return types.Keys.OrderBy(key => key, StringComparer.Ordinal).Select(Describe).ToList().AsReadOnly();
        }

        private static Dictionary<string, Type> Discover()
        {
            ProcessTypeRegistry registry = ProcessSerializerV5.GetDefaultRegistry();
            var result = new Dictionary<string, Type>(StringComparer.Ordinal);
            // The Core editor assembly has no dependency on BasicInteraction or the Unity runtime assembly.
            foreach (Type declaration in TypeCache.GetTypesWithAttribute<ProcessTypeKeyAttribute>())
            {
                Assembly assembly = declaration.Assembly;
                string assemblyName = assembly.GetName().Name;
                bool builtIn = assembly == typeof(IProcess).Assembly ||
                    assemblyName == "VRBuilder.BasicInteraction" || assemblyName == "VRBuilder.Unity";
                if (!builtIn && !Extensions.ContainsKey(assembly))
                {
                    continue;
                }

                foreach (ProcessTypeKeyAttribute attribute in declaration.GetCustomAttributes<ProcessTypeKeyAttribute>())
                {
                    Type type = attribute.ClosedType ?? declaration;
                    if ((typeof(IBehavior).IsAssignableFrom(type) || typeof(ICondition).IsAssignableFrom(type)) &&
                        registry.TryGetType(attribute.Key, out Type registered) && registered == type)
                    {
                        result[attribute.Key] = type;
                    }
                }
            }

            return result;
        }

        private static ProcessAuthoringTypeDescriptor Describe(string key, Type type)
        {
            ProcessAuthoringTypeMetadata metadata = CatalogueCoreMetadata.For(key);
            if (Extensions.TryGetValue(type.Assembly, out var extension) && extension != null &&
                extension.TryGetValue(type, out var extensionMetadata))
            {
                metadata = extensionMetadata;
            }

            var gaps = new List<string>();
            string description = metadata?.Description ?? type.GetCustomAttribute<DisplayTooltipAttribute>()?.Tooltip;
            if (string.IsNullOrEmpty(description))
            {
                gaps.Add("Type purpose is undocumented.");
            }

            if (string.IsNullOrEmpty(metadata?.Lifecycle))
            {
                gaps.Add("Execution and completion behavior are undocumented.");
            }

            Type dataType = type.GetProperty(nameof(IDataOwner.Data))?.PropertyType;
            IData data = null;
            try
            {
                data = ((IDataOwner)PefProcessMapper.Shared.CreateInstance(type)).Data;
                dataType = data?.GetType() ?? dataType;
            }
            catch (Exception exception)
            {
                gaps.Add("Native defaults could not be read. " + exception.GetBaseException().Message);
            }

            var context = new PefValueContext(PefValueConverters.Standard(PefRuntimeValueConverters.All()),
                ProcessSerializerV5.GetDefaultRegistry(), new PefParameterObjectMapper());
            PefParameterSet parameterSet = dataType == null ? null : PefParameterCatalogue.Of(dataType);
            var parameters = new List<ProcessAuthoringParameterDescriptor>();
            if (parameterSet != null)
            {
                gaps.AddRange(parameterSet.Errors.Select(error => error.Message));
                foreach (PefParameterMember parameter in parameterSet.Members)
                {
                    ProcessAuthoringParameterMetadata parameterMetadata = null;
                    metadata?.Parameters?.TryGetValue(parameter.Name, out parameterMetadata);
                    parameters.Add(DescribeParameter(dataType, data, parameter, parameterMetadata, context, gaps));
                }

                if (metadata?.Parameters != null)
                {
                    gaps.AddRange(metadata.Parameters.Keys.Where(name => !parameterSet.TryFind(name, out _))
                        .Select(name => $"Metadata mentions unknown PEF parameter '{name}'."));
                }
            }
            else
            {
                gaps.Add("The native type does not expose a data type.");
            }

            return new ProcessAuthoringTypeDescriptor
            {
                Key = key,
                Kind = typeof(IBehavior).IsAssignableFrom(type) ? ProcessAuthoringTypeKind.Behavior : ProcessAuthoringTypeKind.Condition,
                ClrType = type,
                DisplayName = dataType?.GetCustomAttribute<DisplayNameAttribute>()?.Name ??
                    type.GetCustomAttribute<DisplayNameAttribute>()?.Name ?? type.Name.Split('`')[0],
                Description = description,
                Lifecycle = metadata?.Lifecycle,
                DocumentationUrl = type.GetCustomAttribute<HelpLinkAttribute>()?.HelpLink ??
                    dataType?.GetCustomAttribute<HelpLinkAttribute>()?.HelpLink,
                Parameters = parameters.AsReadOnly(),
                CoverageGaps = gaps.AsReadOnly(),
            };
        }

        private static ProcessAuthoringParameterDescriptor DescribeParameter(Type dataType, IData data, PefParameterMember parameter,
            ProcessAuthoringParameterMetadata metadata, PefValueContext context, List<string> gaps)
        {
            MemberInfo member = FindMember(dataType, parameter.Member);
            string description = metadata?.Description ?? member?.GetCustomAttribute<DisplayTooltipAttribute>()?.Tooltip;
            if (string.IsNullOrEmpty(description))
            {
                gaps.Add($"Parameter '{parameter.Name}' has no description.");
            }

            var range = member?.GetCustomAttribute<RangeAttribute>();
            var min = member?.GetCustomAttribute<MinAttribute>();
            var valueType = parameter.ValueType;
            GetSceneReference(valueType, out string capability, out string cardinality);
            if (cardinality != null && metadata?.IsRequired == null)
            {
                gaps.Add($"Parameter '{parameter.Name}' does not document when a scene reference is required.");
            }

            JToken defaultValue = null;
            if (data != null)
            {
                try
                {
                    int messageCount = context.Messages.Count;
                    var node = PefMemberValues.ToNode(parameter, data, parameter.Get(data), parameter.Name, context);
                    defaultValue = ToJson(node);
                    if (messageCount != context.Messages.Count)
                    {
                        gaps.Add($"Parameter '{parameter.Name}' has a default that PEF cannot represent completely.");
                    }
                }
                catch (Exception exception)
                {
                    gaps.Add($"Parameter '{parameter.Name}' default could not be represented. " + exception.GetBaseException().Message);
                }
            }

            string constraints = metadata?.Constraints;
            if (cardinality != null)
            {
                string shape = cardinality == "Single"
                    ? "Use a list holding at most one scene-object GUID."
                    : "Use a list of scene-object GUIDs.";
                constraints = string.IsNullOrEmpty(constraints) ? shape : $"{shape} {constraints}";
            }

            return new ProcessAuthoringParameterDescriptor
            {
                Name = parameter.Name,
                DisplayName = member?.GetCustomAttribute<DisplayNameAttribute>()?.Name ?? parameter.Name,
                ValueType = valueType,
                Description = description,
                DefaultValue = defaultValue,
                Units = metadata?.Units,
                Minimum = metadata?.Minimum ?? range?.min ?? min?.min,
                Maximum = metadata?.Maximum ?? range?.max,
                Constraints = constraints,
                AllowedValues = Array.AsReadOnly(metadata?.AllowedValues?.ToArray() ??
                    (valueType.IsEnum ? Enum.GetNames(valueType) : Array.Empty<string>())),
                SceneCapability = capability,
                SceneCardinality = cardinality,
                IsWritable = parameter.CanSet,
                IsRequired = metadata?.IsRequired,
            };
        }

        private static MemberInfo FindMember(Type dataType, string declaringMember)
        {
            int split = declaringMember.IndexOf('.');
            string declaring = declaringMember.Substring(0, split);
            string name = declaringMember.Substring(split + 1);
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (Type type = dataType; type != null; type = type.BaseType)
            {
                if (type.Name == declaring)
                {
                    return type.GetMember(name, MemberTypes.Field | MemberTypes.Property, flags).FirstOrDefault();
                }
            }

            return null;
        }

        private static void GetSceneReference(Type valueType, out string capability, out string cardinality)
        {
            for (Type type = valueType; type != null; type = type.BaseType)
            {
                Type generic = type.IsGenericType ? type.GetGenericTypeDefinition() : null;
                if (generic == typeof(SingleSceneReference<>) || generic == typeof(MultipleSceneReference<>))
                {
                    capability = type.GetGenericArguments()[0].ToString();
                    cardinality = generic == typeof(SingleSceneReference<>) ? "Single" : "Multiple";
                    return;
                }
            }

            capability = null;
            cardinality = null;
        }

        private static JToken ToJson(PefNode node)
        {
            if (node == null)
            {
                return JValue.CreateNull();
            }

            switch (node.Kind)
            {
                case PefNodeKind.Mapping:
                    return new JObject(node.Keys.Select((key, index) => new JProperty(key, ToJson(node.ValueAt(index)))));
                case PefNodeKind.Sequence:
                    return new JArray(node.Items.Select(ToJson));
                case PefNodeKind.Text:
                    return new JValue(node.AsText);
                case PefNodeKind.Boolean:
                    return new JValue(node.AsBool);
                case PefNodeKind.Integer:
                    return new JValue(node.AsInteger);
                case PefNodeKind.Float:
                    return new JValue(node.AsFloat);
                default:
                    throw new ArgumentOutOfRangeException(nameof(node));
            }
        }
    }
}
