# Unity renderer material probe

Disposable Unity 2022.3.22f1 project for isolating Animator material object-curve behavior. It creates all scenes, meshes, materials, clips, and controllers locally; it uses no avatar assets and contains no upload code.

## Versions

The core probe uses Unity only. Optional package manifests pin the requested AAO, VQT, and NDMF versions for a later package comparison. These packages are deliberately not enabled by the Unity-only run.

## Run

Use Unity 2022.3.22f1 in batch mode with a fresh project copy for each run:

```powershell
Unity.exe -batchmode -nographics -projectPath . -executeMethod RendererMaterialProbe.Run -logFile unity-only.log
```

The probe writes `Results/probe-results.json` and exits nonzero on an uncaught error. Unity must be closed for the project being run; this command does not request or perform an upload.

Each scenario creates a fresh GameObject and renderer. Results capture renderer material instance IDs/names, the animated float and Transform state, `Animator.isInitialized`, enabled/active state, and logged Unity errors before and after each operation. Cases cover no Animator, no binding, assigned but unevaluated controller, evaluated controller, `Rebind(true/false)`, renderer/Animator enabled states, active/inactive objects, Write Defaults on/off, and direct null/restore of the material slot.

The local environment used to prepare this fixture did not contain a Unity installation, so no Unity output is checked in. Run the command above before drawing conclusions about engine behavior. Package integration additionally requires the official VRChat SDK packages; it is intentionally not represented as verified by the Unity-only fixture.
