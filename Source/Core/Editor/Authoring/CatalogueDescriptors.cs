using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

namespace VRBuilder.Core.Editor.Authoring
{
    /// <summary>A type that can be installed on a step or transition.</summary>
    [JsonConverter(typeof(StringEnumConverter))]
    public enum ProcessAuthoringTypeKind
    {
        Behavior,
        Condition,
    }

    /// <summary>The parameters and execution semantics of a process type.</summary>
    public sealed class ProcessAuthoringTypeDescriptor
    {
        public string Key { get; internal set; }
        public ProcessAuthoringTypeKind Kind { get; internal set; }

        [JsonIgnore]
        public Type ClrType { get; internal set; }

        public string ClrTypeName => ClrType.ToString();
        public string DisplayName { get; internal set; }
        public string Description { get; internal set; }
        public string Lifecycle { get; internal set; }
        public string DocumentationUrl { get; internal set; }
        public IReadOnlyList<ProcessAuthoringParameterDescriptor> Parameters { get; internal set; }
        public IReadOnlyList<string> CoverageGaps { get; internal set; }
    }

    /// <summary>One persisted process parameter in the form accepted by PEF.</summary>
    public sealed class ProcessAuthoringParameterDescriptor
    {
        private JToken defaultValue;

        public string Name { get; internal set; }
        public string DisplayName { get; internal set; }

        [JsonIgnore]
        public Type ValueType { get; internal set; }

        public string ValueTypeName => ValueType.ToString();
        public string Description { get; internal set; }

        /// <summary>The value on a newly constructed entity, represented as PEF-compatible JSON.</summary>
        public JToken DefaultValue
        {
            get => defaultValue?.DeepClone();
            internal set => defaultValue = value;
        }

        public string Units { get; internal set; }
        public double? Minimum { get; internal set; }
        public double? Maximum { get; internal set; }
        public string Constraints { get; internal set; }
        public IReadOnlyList<string> AllowedValues { get; internal set; }
        public string SceneCapability { get; internal set; }
        public string SceneCardinality { get; internal set; }
        public bool IsWritable { get; internal set; }

        /// <summary>Whether authors must supply a value. Null means the requirement has yet to be documented.</summary>
        public bool? IsRequired { get; internal set; }
    }

    /// <summary>Semantic information supplied by a package for a supported process type.</summary>
    public sealed class ProcessAuthoringTypeMetadata
    {
        public string Description { get; set; }
        public string Lifecycle { get; set; }
        public IReadOnlyDictionary<string, ProcessAuthoringParameterMetadata> Parameters { get; set; }
    }

    /// <summary>Semantic information keyed by a parameter's exact PEF name.</summary>
    public sealed class ProcessAuthoringParameterMetadata
    {
        public string Description { get; set; }
        public string Units { get; set; }
        public double? Minimum { get; set; }
        public double? Maximum { get; set; }
        public bool? IsRequired { get; set; }
        public string Constraints { get; set; }
        public IReadOnlyList<string> AllowedValues { get; set; }
    }
}
