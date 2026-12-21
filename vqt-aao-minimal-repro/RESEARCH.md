# Source and issue notes

Checked on 2026-12-21. This fixture investigates Unity renderer material object curves separately from the reported Animator Override and blendshape issues.

## Official source and release findings

- AAO `Internal/MeshInfo2/MeshInfo2Holder.cs` currently wraps `Holder.SaveToMesh()` in `EvacuateAnimatorController`. It saves each child Animator controller, assigns `null`, writes the mesh, then restores the saved references. Its comment links this to [AAO #804](https://github.com/anatawa12/AvatarOptimizer/issues/804).
- AAO `Editor/Processors/AnimatorAvatarRoot.cs` reflects `Animator.Rebind(bool)` and calls it with `false`, with a comment that parameterless `Rebind()` writes default values and can alter animated properties. If the method is missing, it throws an AAO bug exception.
- [AAO #804](https://github.com/anatawa12/AvatarOptimizer/issues/804) is closed and linked to #820. The report describes an `Array index ... is out of bounds` error during Play Mode entry with blendshape freezing/controller conditions. This is separate evidence from a material slot changing.
- [AAO #1664](https://github.com/anatawa12/AvatarOptimizer/issues/1664) remains open in the inspected GitHub state. It reports an AnimatorOverrideController replacement being lost with Trace and Optimize. Its discussion says the final revert occurs during NDMF `VirtualControllerContext.OnDeactivate`.
- [NDMF #761](https://github.com/bdunderscore/ndmf/issues/761) and [#800](https://github.com/bdunderscore/ndmf/issues/800) trace the override issue to a wrong original-clip mapping in `ObjectRegistry`. [PR #801](https://github.com/bdunderscore/ndmf/pull/801) is merged and closes both; NDMF changelog records the fix in 1.13.1.
- [NDMF #860](https://github.com/bdunderscore/ndmf/issues/860) is closed. It describes broken AnimatorOverrideController transitions. NDMF changelog associates the fix with #884 in 1.15.3.
- Latest requested versions checked: AAO 1.9.26, VRCQuestTools 3.0.6, NDMF 1.15.4. VQT 3.0.6 release notes specifically mention a material conversion fix involving shared materials across ParticleSystemRenderer/Trail/Line and mesh renderers.

## Local source availability

No Unity Editor/Hub process was running. No Unity Editor installation was found in the standard Unity Hub or local application install paths checked, and no installed AAO/VQT/NDMF source tree was available to compare. No Varg or user project files were read.

## Probe boundary

`RendererMaterialProbe.Run` creates fresh objects for each MeshRenderer, ParticleSystemRenderer, and SkinnedMeshRenderer scenario. It writes only generated content under `Assets/Generated` and captures material identity plus float/transform values, Animator initialization, active/enabled state, and Unity errors before/after each operation. It does not call VRChat upload APIs.


Independent review found that an earlier probe draft mislabeled a renderer-material null/restore operation as controller null/restore, and placed the same Animated material at both object-reference keys. The current runner separates `renderer-material-null-restore` from `controller-null-restore`, authors Original at t=0 and Animated at t=1, and explicitly evaluates through the second key. Controller-null cases require an initialized active Animator; the material-curve case additionally requires the observed material instance to equal Animated. They save the controller, assign the Animator's `runtimeAnimatorController` to null, snapshot immediately, restore that same controller, then snapshot immediately and after another deterministic evaluation. A control repeats this without a material curve. Result booleans and aggregate summary counts report precondition success, whether null assignment exposed Original, and whether restore/update changed material identity. These are reported observations, not assertions that Unity must restore Original.

Each generated case owns an asset subfolder and generated mesh; its `finally` block destroys the GameObject and mesh and deletes the folder. The outer runner removes `Assets/Generated` on completion. The reported 99 cases are derived from 3 renderer kinds x (1 no-Animator case + 8 scenarios x 4 flag combinations). `Animator.Play` selects `Base Layer.GeneratedState`, followed by `Animator.Update(0)` and `Animator.Update(1)`; the generated clip is configured to stop at t=1 with looping disabled. These Unity Editor API calls and lifecycle behavior have not been runtime-verified here.

The Unity-only command and exact execution requirement are documented in [README.md](README.md): Unity 2022.3.22f1 batchmode, with the target project closed in any other Editor process. It has not been run because Unity 2022.3.22f1 is absent. Therefore this repository contains a probe, not evidence that Unity alone does or does not reproduce the behavior. The edit-mode runner marks cases inconclusive if the material/controller preconditions are not observed; even successful observations cover Editor batchmode only and do not verify Play Mode. No AAO/VQT/NDMF package preprocessing was run; that also needs Unity and the VRChat SDK package setup.
