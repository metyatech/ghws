# Unity renderer material probe

Disposable Unity 2022.3.22f1 project for isolating Animator material object-curve behavior. It creates meshes, materials, clips, controllers, and objects locally; it uses no avatar assets and contains no upload code.

## Versions

The core probe uses Unity only. `Packages/packages-aao-vqt-ndmf.json` records AAO 1.9.26, VRCQuestTools 3.0.6, and NDMF 1.15.4 with their VPM registries. Those packages and the VRChat SDK are not enabled by the Unity-only run.

## Run

Use Unity 2022.3.22f1 in batch mode with a fresh project copy for each run:

```powershell
Unity.exe -batchmode -nographics -projectPath . -executeMethod RendererMaterialProbe.Run -logFile unity-only.log
```

The probe writes `Results/probe-results.json`, removes all generated `Assets/Generated` assets when it exits, and exits nonzero for a failed precondition assertion or an uncaught error. Unity must be closed for the project being run; this command does not request or perform an upload.

The runner derives the count from its matrix: 3 renderer kinds x (1 no-Animator case + 8 scenarios x 4 flag combinations) = 99 cases. Every case creates fresh objects and destroys its generated mesh, material, clip, and controller assets. Results record renderer material IDs/names, a float property, Transform values, Animator/controller identity and initialization state, enabled/active state, and logged errors.

The object-reference curve changes from Original at t=0 to Animated at t=1. Evaluation explicitly plays `Base Layer.GeneratedState`, updates at time zero, then advances by one second with looping disabled. The `controller-null-restore` case requires and records Animated before assigning `animator.runtimeAnimatorController = null`, snapshots immediately, restores the same controller, snapshots immediately and after another evaluation, and reports whether null assignment restored Original and whether controller assignment or subsequent evaluation changed the material. `controller-null-restore-control` repeats the controller operation with no material object curve. `renderer-material-null-restore` separately nulls/restores `Renderer.sharedMaterials`.

This command runs Editor batchmode, not Play Mode. Cases whose animated-material or controller-null precondition cannot be established are marked `inconclusive`; `observed-editmode` results are observations of EditMode behavior and do not establish Play Mode behavior. The summary JSON contains the derived case count, inconclusive and failed assertion counts, and aggregate controller-null flags. Since Unity is unavailable in the preparation environment, no output exists yet and no behavior is claimed verified.

Independent review caught two coverage defects in the initial probe: it had nulled `Renderer.sharedMaterials` while labeling the operation as a direct-null case, and its object-reference curve used Animated at both keys. The corrected fixture now names that renderer operation `renderer-material-null-restore`, uses Original at t=0 and Animated at t=1, and performs the actual `animator.runtimeAnimatorController = null` operation in `controller-null-restore`. The controller case records the saved/observed controller IDs and material IDs at each step; its flags expose the animated precondition, whether null restores Original, and whether reassigning the controller or evaluating it changes the material. The control case performs the same controller operation without a material curve.

## Package integration regression fixture

The package-stage fixture prepares two isolated project copies with genuine official VPM archives embedded as local UPM folder dependencies. It does not register VPM repositories or change user VPM settings. Both copies pin Unity 2022.3.22f1, SDK Base/Avatars 3.10.7, AAO 1.9.26, VQT 3.0.6, and NDMF 1.15.4. Common AAO controller-boundary instrumentation is applied identically to both. Only candidate AAO source adds the test behavior: a public helper in the shared `internal.utils` assembly performs the existing reflected `Rebind(false)` inside `TemporaryActivateInHierarchy` and reads the avatar root before the temporary activation scope exits; Editor `AnimatorAvatarRootUtils` delegates to it, and MeshInfo2 calls it immediately before controller evacuation. Both AAO Editor and MeshInfo2 already reference `internal.utils`, so this introduces no assembly dependency cycle. The setup script verifies each archive SHA-256 and package name/version before installing it. Unity resolves the pinned UPM dependencies from the normal Unity registry.

Prepare new copies in an absent or empty directory:

```powershell
.\scripts\Prepare-PackageIntegrationCopies.ps1 -Destination .\package-run
```

Run the PC and Android NDMF builds in batchmode, sequentially, against separate baseline and candidate copies:

```powershell
.\scripts\Run-PackageIntegrationCopies.ps1 -UnityEditor 'C:\Path\To\Unity.exe' -CopiesRoot .\package-run
```

The runner invokes Unity 2022.3.22f1 with `-batchmode -nographics`, `-buildTarget StandaloneWindows64` and `-buildTarget Android`, and `-executeMethod PackageIntegrationProbe.Run`. It makes three fresh generated avatars per copy: MeshRenderer, ParticleSystemRenderer, and SkinnedMeshRenderer. Each target uses its own generated mesh with no blendshapes. A separate AAOTrigger SkinnedMeshRenderer has a separate generated mesh containing animated `ProbeShape` and frozen `FrozenShape`, plus an AAO FreezeBlendShape component selecting FrozenShape. The probe requires both shapes before AAO, then requires ProbeShape to remain and FrozenShape to be removed after AAO for every renderer kind. This matches AAO FreezeBlendShape processing, which removes the selected frozen shapes while retaining the animated shape. An AnimatorOverrideController switches Original to Animated at t=1 and binds a float, local position, and ProbeShape. VQT uses a generated material-replacement setting targeting a distinct Converted material. A probe NDMF pass snapshots VQT output and writes a third Replacement material plus distinct float, position, and scale immediately before AAO; a later pass captures the state after AAO. Test-only AAO source instrumentation records controller identity and material/float/transform snapshots immediately before and after controller clear and restore.

Each platform result is written to `Results/package-integration-results-PC.json` or `Results/package-integration-results-Android.json` inside each copy. It records package versions, source/converted/replacement material identities and shaders, AnimatorOverrideController mappings, object-reference curve keys and remapping, float/transform/blendshape bindings, controller identity/state, AAO clear/restore events, and the values at each phase. PC cases require Original-to-Animated material evaluation; Android cases require VQT-converted material evaluation. The batch script asserts this per case, along with both blendshape preconditions/results and AAO clear/restore identity. It requires all three baseline cases to lose Replacement and the candidate to preserve Replacement, float, and transform. An absent AAO clear/restore event, missing shader, failed precondition, or processing exception is reported as inconclusive/error and fails the runner. Before each Unity launch the script checks whether any `Unity.exe` process is running and fails closed if process enumeration fails. This guard runs before creating the Results directory or deleting that run's exact old result and log files, so refusal preserves prior outputs. The script checks again immediately before launch and never stops or interacts with an existing Unity process. Generated case assets and NDMF temporary assets are deleted in the Editor runner's `finally` block.

This command invokes the public NDMF `AvatarProcessor.ProcessAvatar` entry point under the current Unity target. It does not invoke the VRChat SDK's `Build` or `BuildAndTest` operation. The official SDK builder API obtains a builder only after the SDK panel has been enabled; this fixture deliberately does not open the panel in batchmode, so `sdkBuildStatus` remains `inconclusive` in its result. No SDK preprocessing result is claimed. Neither path uploads anything.

The package archives and generated-only fixture have not been run in Unity in the preparation VM. The host run is required before accepting any baseline-red/candidate-green result or claiming the candidate patch works. `sdkBuildStatus` remains `inconclusive`; this fixture does not open the SDK panel or claim SDK Build/BuildAndTest preprocessing.

## External-write follow-up probe

Run the focused second-stage probe in Unity 2022.3.22f1 batchmode:

```powershell
Unity.exe -batchmode -nographics -projectPath . -executeMethod ExternalWriteProbe.Run -logFile external-write.log
```

It writes `Results/external-write-probe-results.json` and cleans `Assets/GeneratedExternalWrite` before exiting. Its 162 cases are 3 renderer kinds x 6 configurations x 9 operation scenarios. Configurations independently vary Animator enabled state and Renderer enabled state (including each disabled alone and both disabled), active/inactive GameObject, and Write Defaults on/off. Scenarios cover no material curve, assigned without explicit evaluation, evaluated, `Rebind(false/true)` before or after the external write, controller clear before the write and restore after it, and a two-clear/restore cycle.

The external write assigns a third Replacement material and distinct float, local position, and local scale values, then snapshots immediately. Result snapshots include those values, material and controller instance IDs, Animator initialization, enabled/active state, and accumulated Unity errors. Per-case flags capture explicit evaluation attempted/skipped, Animated observed before the write, immediate write success, controller-null identity, saved-controller identity on restore, and whether each clear/restore changed material identity. `status` is `observed`, `inconclusive`, `error`, or `assertion-failed`; errors are not treated as inconclusive. The probe does not reevaluate after controller restoration. Unity execution of this second-stage probe is pending host review; no behavior is claimed verified by the VM-only static checks.
