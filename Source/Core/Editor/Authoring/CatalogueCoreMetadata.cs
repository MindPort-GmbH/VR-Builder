using System;
using System.Collections.Generic;
using System.Linq;

namespace VRBuilder.Core.Editor.Authoring
{
    internal static class CatalogueCoreMetadata
    {
        private const string CurveFormat = "Use Linear or a list of keyframes with T (time), V (value), In (incoming tangent) and Out (outgoing tangent).";

        private static readonly IReadOnlyDictionary<string, ProcessAuthoringTypeMetadata> Metadata =
            new Dictionary<string, ProcessAuthoringTypeMetadata>(StringComparer.Ordinal)
            {
                ["[VRB]Behaviors.BehaviorSequence"] = Describe("Runs a sequence of child behaviors.",
                    "Runs each child through its lifecycle in order. A nonblocking sequence or a repeating sequence runs while the step is active.",
                    ("PlaysOnRepeat", Parameter("Repeat the sequence while the step is active.")),
                    ("IsBlocking", Parameter("Wait for the initial sequence to finish before activating the step."))),
                ["[VRB]Behaviors.Confetti"] = Describe("Spawns a confetti particle effect.",
                    "Spawns the effect when the selected execution stage begins, and stops emission after the configured duration.",
                    ("IsAboveUser", Parameter("Place the effect above the user's head.")),
                    ("ConfettiPosition", Parameter("Placement object used when IsAboveUser is false.", false,
                        constraints: "Required when IsAboveUser is false.")),
                    ("ConfettiMachinePrefabPath", Parameter("Resources path of the confetti emitter prefab. The configured scene may supply one by default.",
                        constraints: "Use a Resources-relative path without a file extension. The prefab must implement IParticleMachine.")),
                    ("AreaRadius", Parameter("Radius of the emission area.", units: "Unity units", minimum: 0)),
                    ("Duration", Seconds("Time to emit confetti.")),
                    ("ExecutionStages", Parameter("Select the step lifecycle stages that spawn the effect."))),
                ["[VRB]Behaviors.ControlParticleEmission"] = Describe("Starts or stops emission from particle-system properties.",
                    "Changes emission at the start of step activation.",
                    ("Targets", Parameter("Particle systems to change.", true)),
                    ("EmitParticles", Parameter("Set true to start emission or false to stop emission."))),
                ["[VRB]Behaviors.Delay"] = Describe("Waits for a fixed duration.",
                    "Holds step activation until the delay expires.",
                    ("DelayTime", Seconds("Delay before the behavior finishes activating."))),
                ["[VRB]Behaviors.ExecuteChapter"] = Describe("Executes an embedded chapter as a step group.",
                    "Activates the embedded chapter and waits for it to end. Deactivation or abort shuts down the chapter.",
                    ("Chapter", Parameter("Embedded chapter to run.", true, constraints: "Use the GUID of a chapter owned by this behavior."))),
                ["[VRB]Behaviors.ExecuteChapters"] = Describe("Executes embedded chapters in parallel.",
                    "Each child begins when the behavior activates. Optional children may be interrupted when the required children complete.",
                    ("SubChapters", Parameter("Embedded chapters and their optional flags, in order.", true,
                        constraints: "Use a list of mappings with Chapter (the GUID of an owned chapter) and IsOptional (boolean)."))),
                ["[VRB]Behaviors.GoToChapter"] = Describe("Jumps to another process chapter.",
                    "Requests a chapter change during activation and aborts the current chapter.",
                    ("Chapter", Parameter("GUID of the chapter to jump to.", true, constraints: "Use an existing chapter in the same process."))),
                ["[VRB]Behaviors.HighlightObject"] = Describe("Highlights scene objects for visual guidance.",
                    "Turns on the highlight during activation and turns it off on deactivation.",
                    ("TargetObjects", Parameter("Scene objects to highlight.", true)),
                    ("Color", Parameter("Highlight color as #RRGGBB or #RRGGBBAA."))),
                ["[VRB]Behaviors.LoadScene"] = Describe("Loads a Unity scene.",
                    "Starts loading during activation. Asynchronous mode waits for loading to finish.",
                    ("ScenePath", Parameter("Asset path of the scene to load.", true, constraints: "Use the path of a scene enabled in the build settings.")),
                    ("LoadAdditively", Parameter("Keep currently loaded scenes and add this scene.")),
                    ("LoadAsynchronously", Parameter("Load asynchronously during step activation."))),
                ["[VRB]Behaviors.MoveObject"] = Describe("Moves and rotates an object to a destination transform.",
                    "Moves the object during step activation and leaves it at the destination. A duration of zero is instantaneous.",
                    ("TargetObject", Parameter("Scene object to move.", true)),
                    ("FinalPosition", Parameter("Scene object whose position and rotation define the destination.", true)),
                    ("Duration", Seconds("Duration of the movement.")),
                    ("AnimationCurve", Parameter("Interpolation curve over normalized movement time.", constraints: CurveFormat))),
                ["[VRB]Behaviors.PlayAudio"] = Describe("Plays audio from a Resources file or text-to-speech.",
                    "Plays at the selected step stages. The default configuration waits for playback and stops it if the step aborts.",
                    ("AudioData", Parameter("Audio source data.", true,
                        constraints: "Use Type [VRB]Audio.Resource with ResourcesPath as a { Mime, Path } resource mapping, or [VRB]Audio.TextToSpeech with Text and optional Speaker.",
                        allowedValues: new[] { "[VRB]Audio.Resource", "[VRB]Audio.TextToSpeech" })),
                    ("ExecutionStages", Parameter("Select the step lifecycle stages that play the audio.", true, constraints: "None disables playback.")),
                    ("Volume", Parameter("Relative audio volume.", minimum: 0, maximum: 1))),
                ["[VRB]Behaviors.ResetValue"] = Describe("Resets process variables to their configured initial values.",
                    "Resets each referenced data property at the start of step activation.",
                    ("Properties", Parameter("Scene data properties to reset.", true))),
                ["[VRB]Behaviors.Scaling"] = Describe("Changes the local scale of scene objects.",
                    "Scales the objects during step activation and leaves them at the requested scale.",
                    ("Targets", Parameter("Scene objects to scale.", true)),
                    ("TargetScale", Parameter("Target local scale as a list of three multipliers in x, y, z order.")),
                    ("Duration", Seconds("Duration of the scale change. Zero is instantaneous.")),
                    ("AnimationCurve", Parameter("Interpolation curve over normalized scale-change time.", constraints: CurveFormat))),
                ["[VRB]Behaviors.SetComponentEnabled"] = Describe("Enables or disables Unity components of a specified type.",
                    "Changes components at activation. When requested, sets the opposite enabled state at deactivation.",
                    ("TargetObjects", Parameter("Scene objects containing components of the specified type.", true)),
                    ("ComponentType", Parameter("Unity component class name, without namespace or assembly.", true, constraints: "The type must expose a writable enabled property.")),
                    ("SetEnabled", Parameter("Set true to enable matching components or false to disable them.")),
                    ("RevertOnDeactivation", Parameter("Set the opposite enabled state at deactivation."))),
                ["[VRB]Behaviors.SetObjectsEnabled"] = Describe("Activates or deactivates scene GameObjects.",
                    "Changes the GameObject active state at activation. When requested, sets the opposite active state at deactivation.",
                    ("TargetObjects", Parameter("Scene objects whose active state changes.", true)),
                    ("SetEnabled", Parameter("Set true to activate the GameObjects or false to deactivate them.")),
                    ("RevertOnDeactivation", Parameter("Set the opposite active state at deactivation."))),
                ["[VRB]Behaviors.SetParent"] = Describe("Changes a scene object's parent.",
                    "Reparents at the start of step activation.",
                    ("TargetObject", Parameter("Object to reparent.", true)),
                    ("ParentObject", Parameter("New parent. Leave empty to place the target at the scene root.", constraints: "When supplied, use an object outside the target's hierarchy.")),
                    ("SnapToParentTransform", Parameter("Snap the object to its new parent's transform."))),
                ["[VRB]Behaviors.Unsnap"] = Describe("Detaches an object from a snap zone.",
                    "Unsnap takes place when the step starts activating.",
                    ("TargetObject", Parameter("Snappable object to detach.", true)),
                    ("TargetSnapZone", Parameter("Snap zone to clear.", true))),
                ["[VRB]Conditions.Grabbed"] = Describe("Checks whether any listed object is grabbed.",
                    "Completes as soon as any of the listed objects is held while the transition is active.",
                    ("Targets", Parameter("Objects that can satisfy the grab condition.", true)),
                    ("KeepUnlocked", Parameter("Keep the configured objects grabbable after the step ends."))),
                ["[VRB]Conditions.Released"] = Describe("Checks whether all listed objects are released.",
                    "Completes as soon as all referenced objects are no longer held while the transition is active.",
                    ("GrabbableProperties", Parameter("Grabbable objects that must be released.", true)),
                    ("KeepUnlocked", Parameter("Keep the configured objects grabbable after the step ends."))),
                ["[VRB]Conditions.ObjectInCollider"] = Describe("Checks whether enough objects enter a trigger collider.",
                    "Completes after the required object count stays inside continuously for the configured duration.",
                    ("TargetObjects", Parameter("Objects to count inside the trigger.", true)),
                    ("TriggerObject", Parameter("Trigger collider against which targets are checked.", true)),
                    ("RequiredTimeInside", Seconds("Continuous time the required count must remain inside.")),
                    ("ObjectsRequiredInTrigger", Parameter("Number of objects that must be inside simultaneously.", minimum: 1,
                        constraints: "Use a whole number no greater than the number of available target objects."))),
                ["[VRB]Conditions.ObjectInRange"] = Describe("Checks whether an object comes within range of another one.",
                    "Completes after the object remains within range of the reference continuously for the configured duration.",
                    ("TargetObject", Parameter("Object whose position is tested.", true)),
                    ("ReferenceObject", Parameter("Object measuring distance to the target.", true)),
                    ("Range", Parameter("Maximum distance between the target and reference.", units: "Unity units", minimum: 0)),
                    ("RequiredTimeInside", Seconds("Continuous time the target must remain in range."))),
                ["[VRB]Conditions.Poked"] = Describe("Checks whether scene objects are poked.",
                    "Completes after any or all configured objects reach the requested poke depth for the requested hold duration.",
                    ("PokableProperties", Parameter("Objects that can satisfy the poke condition.", true)),
                    ("MustPokeAllObjects", Parameter("If true, all listed objects must satisfy the poke requirement.")),
                    ("PokeDepthThreshold", Parameter("Required normalized poke depth.", minimum: 0, maximum: 1)),
                    ("RequiredHoldDuration", Seconds("Time the poke must be held."))),
                ["[VRB]Conditions.Snapped"] = Describe("Checks whether an object is snapped to the selected snap zone.",
                    "Completes as soon as any configured object is snapped to the configured zone.",
                    ("TargetObjects", Parameter("Snappable objects that can satisfy the condition.", true)),
                    ("TargetSnapZone", Parameter("Zone where a configured object must be snapped.", true))),
                ["[VRB]Conditions.Teleport"] = Describe("Checks whether the user teleports to one of the selected points.",
                    "Completes after the user teleports to any listed point while the condition is active.",
                    ("TeleportationPoints", Parameter("Teleport points that can satisfy the condition.", true))),
                ["[VRB]Conditions.Timeout"] = Describe("Waits for a fixed duration before completing.",
                    "Starts counting when the transition becomes active and completes when the duration expires.",
                    ("Timeout", Seconds("Time before the condition completes."))),
                ["[VRB]Conditions.Touched"] = Describe("Checks whether scene objects are touched.",
                    "Completes while any or all listed objects are being touched, according to MustTouchAllObjects.",
                    ("TouchableProperties", Parameter("Objects that can satisfy the touch condition.", true)),
                    ("MustTouchAllObjects", Parameter("If true, all listed objects must be touched."))),
                ["[VRB]Conditions.Used"] = Describe("Checks whether scene objects are used.",
                    "Completes while any or all listed objects are being used, according to MustUseAllObjects.",
                    ("UsableObjects", Parameter("Objects that can satisfy the use condition.", true)),
                    ("MustUseAllObjects", Parameter("If true, all listed objects must be used."))),
            };

        private static readonly ProcessAuthoringTypeMetadata SetValue = Describe("Sets process variables to a chosen value.",
            "Changes each referenced property during step activation.",
            ("DataProperties", Parameter("Scene data properties to update, of the type named in the key.", true)),
            ("NewValue", Parameter("New value to assign to each property.")));

        private static readonly ProcessAuthoringTypeMetadata CompareBool = CompareValues("Bool");
        private static readonly ProcessAuthoringTypeMetadata CompareFloat = CompareValues("Float");
        private static readonly ProcessAuthoringTypeMetadata CompareString = CompareValues("String");

        internal static ProcessAuthoringTypeMetadata For(string key)
        {
            if (Metadata.TryGetValue(key, out ProcessAuthoringTypeMetadata metadata))
            {
                return metadata;
            }

            switch (key)
            {
                case "[VRB]Behaviors.SetValueBool":
                case "[VRB]Behaviors.SetValueFloat":
                case "[VRB]Behaviors.SetValueString":
                    return SetValue;
                case "[VRB]Conditions.CompareValuesBool":
                    return CompareBool;
                case "[VRB]Conditions.CompareValuesFloat":
                    return CompareFloat;
                case "[VRB]Conditions.CompareValuesString":
                    return CompareString;
                default:
                    return null;
            }
        }

        private static ProcessAuthoringTypeMetadata Describe(string description, string lifecycle,
            params (string Name, ProcessAuthoringParameterMetadata Metadata)[] parameters)
        {
            return new ProcessAuthoringTypeMetadata
            {
                Description = description,
                Lifecycle = lifecycle,
                Parameters = parameters.ToDictionary(parameter => parameter.Name, parameter => parameter.Metadata, StringComparer.Ordinal),
            };
        }

        private static ProcessAuthoringParameterMetadata Seconds(string description)
        {
            return Parameter(description, units: "seconds", minimum: 0);
        }

        private static ProcessAuthoringTypeMetadata CompareValues(string suffix)
        {
            var choices = new[]
            {
                "EqualTo", "NotEqualTo", "GreaterThan", "GreaterOrEqual", "LessThan", "LessThanOrEqual",
            }.Select(name => "[VRB]Operations." + name + suffix).ToList();
            if (suffix == "Bool")
            {
                choices.Add("[VRB]Operations.And");
                choices.Add("[VRB]Operations.Or");
            }

            const string operand = "For a constant, set IsFirstValueSelected true and supply FirstValue. For a scene data property, set IsFirstValueSelected false and supply SecondValue as a list containing one GUID.";
            return Describe("Compares two constants or scene data properties.",
                "Evaluates the comparison while the transition is active and completes when it returns true.",
                ("Left", Parameter("Left side of the comparison.", true, constraints: operand)),
                ("Right", Parameter("Right side of the comparison.", true, constraints: operand)),
                ("Operation", Parameter("Comparison operator.", constraints: "Supply a mapping with Type set to one of the allowed operation keys.",
                    allowedValues: choices.AsReadOnly())));
        }

        private static ProcessAuthoringParameterMetadata Parameter(string description, bool required = false,
            string units = null, double? minimum = null, double? maximum = null, string constraints = null, IReadOnlyList<string> allowedValues = null)
        {
            return new ProcessAuthoringParameterMetadata
            {
                Description = description,
                Units = units,
                Minimum = minimum,
                Maximum = maximum,
                Constraints = constraints,
                AllowedValues = allowedValues,
                IsRequired = required,
            };
        }
    }
}
