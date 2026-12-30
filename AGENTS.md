# VR Builder Core

This package owns the VR Builder editor, runtime integrations, setup and XR interaction support. Shared process execution and serialization live in `co.mindport.processengine`. Keep Core usable with the Unity version and dependencies declared in `package.json`. Core must be installable without Pro, Desktop, AI adapters or the development host.

- Preserve public extension points, serialized component identities and asset GUIDs used by customer scenes and prefabs. For a breaking change, include the migration and exercise it against existing content.
- For dependency changes, inspect `Source/PackageManager/`, the relevant feature's dependency enablers and assembly definitions together. Preserve install priorities, post-install hooks, scripting defines and layer setup.
- Edit sample sources in `Samples~/`. Preserve the layout used by imported samples and packaged processes. Treat `Source/XRInteraction/External/` as vendored XRI sample content and change it only when explicitly in scope.
- Use the Unity Test Runner or the Unity integration available in the consuming project. Run relevant Core tests in `co.mindport.vrbuilder.tests` when available. For setup or distribution changes, install the customer artifact in a clean compatible project and exercise the changed setup or sample. Report the editor version and checks completed.
