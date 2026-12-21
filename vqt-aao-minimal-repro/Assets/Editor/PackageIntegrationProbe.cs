using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using nadena.dev.ndmf;
using nadena.dev.ndmf.fluent;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

[assembly: ExportsPlugin(typeof(PackageIntegrationProbePlugin))]

public sealed class PackageIntegrationProbePlugin : Plugin<PackageIntegrationProbePlugin>
{
    public override string DisplayName => "Disposable package integration probe";
    public override string QualifiedName => "org.codex.vqt-aao-package-probe";

    protected override void Configure()
    {
        InPhase(BuildPhase.Optimizing)
            .AfterPlugin("com.github.kurotu.vrc-quest-tools")
            .BeforePlugin("com.anatawa12.avatar-optimizer")
            .Run("Snapshot converted avatar, then write Replacement and controls", PackageIntegrationProbe.BeforeAao);

        InPhase(BuildPhase.Optimizing)
            .AfterPlugin("com.anatawa12.avatar-optimizer")
            .Run("Snapshot after AAO and NDMF context deactivation", PackageIntegrationProbe.AfterAao);
    }
}

public static class PackageIntegrationProbe
{
    private const string GeneratedRoot = "Assets/GeneratedPackageIntegration";
    private static readonly List<CaseResult> Results = new List<CaseResult>();
    private static readonly MethodInfo RebindWithoutWriteDefaultsMethod = typeof(Animator).GetMethod(
        "Rebind", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(bool) }, null);
    private static ActiveCase active;

    [Serializable]
    private sealed class Snapshot
    {
        public string phase;
        public int controllerId;
        public string controllerName;
        public string controllerType;
        public string[] overrideMappings;
        public bool animatorInitialized;
        public bool animatorEnabled;
        public bool animatorActiveInHierarchy;
        public int currentStateHash;
        public float normalizedStateTime;
        public string animationStateReadError;
        public int materialId;
        public string materialName;
        public string shaderName;
        public float controlFloat;
        public Vector3 localPosition;
        public Vector3 localScale;
        public string[] objectCurveBindings;
        public string[] objectCurveKeys;
        public string[] floatCurveBindings;
        public string[] blendShapeNames;
    }

    [Serializable]
    private sealed class CaseResult
    {
        public string rendererKind;
        public string target;
        public string status;
        public string inconclusiveReason;
        public bool animatedPreconditionObserved;
        public bool originalAnimatedMaterialObserved;
        public bool convertedAnimatedMaterialObserved;
        public bool materialPlatformPreconditionObserved;
        public bool replacementWriteObserved;
        public bool replacementSurvivedAao;
        public bool floatWriteSurvivedAao;
        public bool transformWriteSurvivedAao;
        public bool blendshapeInputPreconditionObserved;
        public bool probeShapeRetainedAfterAao;
        public bool frozenShapeRemovedAfterAao;
        public bool controllerClearObserved;
        public bool controllerRestoreObserved;
        public bool controllerIdentityRestored;
        public int controllerIdBeforeClear;
        public int controllerIdAfterClear;
        public int controllerIdAfterRestore;
        public List<string> animatorLifecycleEvents = new List<string>();
        public List<string> errors = new List<string>();
        public List<Snapshot> snapshots = new List<Snapshot>();
    }

    private sealed class ActiveCase
    {
        public CaseResult result;
        public GameObject root;
        public Renderer renderer;
        public SkinnedMeshRenderer aaoRenderer;
        public Animator animator;
        public ReproFloatTarget floatTarget;
        public Material animated;
        public Material converted;
        public Material replacement;
    }

    [Serializable]
    private sealed class ResultFile
    {
        public string fixtureVersion = "package-integration-v1";
        public string unityVersion;
        public string sdkBaseVersion;
        public string sdkAvatarsVersion;
        public string aaoVersion;
        public string vqtVersion;
        public string ndmfVersion;
        public string sdkBuildStatus = "inconclusive";
        public string sdkBuildReason = "The supported SDK Build/BuildAndTest API requires a registered builder from the SDK panel; this batchmode runner does not open that GUI. NDMF processing below is invoked directly through AvatarProcessor.ProcessAvatar.";
        public int caseCount;
        public int observedCount;
        public int inconclusiveCount;
        public int errorCount;
        public List<CaseResult> cases;
    }

    public static void Run()
    {
        Results.Clear();
        active = null;
        DeleteGenerated();
        var target = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android ? "Android" : "PC";
        var resultsDirectory = ProjectPath("Results");
        Directory.CreateDirectory(resultsDirectory);
        var outputPath = Path.Combine(resultsDirectory, "package-integration-results-" + target + ".json");
        var exitCode = 1;
        Application.logMessageReceived += OnLogMessage;
        try
        {
            if (!Directory.Exists(GeneratedRoot)) AssetDatabase.CreateFolder("Assets", "GeneratedPackageIntegration");
            foreach (var kind in new[] { "MeshRenderer", "ParticleSystemRenderer", "SkinnedMeshRenderer" })
                RunCase(kind, target);

            var packages = ReadPackageVersions();
            var resultFile = new ResultFile
            {
                unityVersion = Application.unityVersion,
                sdkBaseVersion = packages["com.vrchat.base"],
                sdkAvatarsVersion = packages["com.vrchat.avatars"],
                aaoVersion = packages["com.anatawa12.avatar-optimizer"],
                vqtVersion = packages["com.github.kurotu.vrc-quest-tools"],
                ndmfVersion = packages["nadena.dev.ndmf"],
                cases = Results,
                caseCount = Results.Count,
                observedCount = Results.Count(c => c.status == "observed"),
                inconclusiveCount = Results.Count(c => c.status == "inconclusive"),
                errorCount = Results.Count(c => c.status == "error")
            };
            File.WriteAllText(outputPath, JsonUtility.ToJson(resultFile, true));
            exitCode = resultFile.errorCount != 0 || resultFile.inconclusiveCount != 0 ? 1 : 0;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            exitCode = 1;
            try
            {
                File.WriteAllText(outputPath, JsonUtility.ToJson(new ResultFile
                {
                    unityVersion = Application.unityVersion,
                    cases = Results,
                    caseCount = Results.Count,
                    observedCount = Results.Count(c => c.status == "observed"),
                    inconclusiveCount = Results.Count(c => c.status == "inconclusive"),
                    errorCount = Results.Count(c => c.status == "error") + 1
                }, true));
            }
            catch (Exception outputError)
            {
                Debug.LogException(outputError);
            }
        }
        finally
        {
            Application.logMessageReceived -= OnLogMessage;
            active = null;
            try
            {
                AvatarProcessor.CleanTemporaryAssets();
                DeleteGenerated();
                AssetDatabase.Refresh();
            }
            catch (Exception cleanupError)
            {
                Debug.LogException(cleanupError);
                exitCode = 1;
            }
        }
        EditorApplication.Exit(exitCode);
    }

    internal static void BeforeAao(BuildContext context)
    {
        if (active == null) return;
        var result = active.result;
        active.root = context.AvatarRootObject;
        active.renderer = context.AvatarRootObject.transform.Find("Target")?.GetComponent<Renderer>();
        active.aaoRenderer = FindAaoRenderer(context.AvatarRootObject);
        active.floatTarget = context.AvatarRootObject.GetComponentInChildren<ReproFloatTarget>(true);
        if (active.renderer == null || active.aaoRenderer == null || active.floatTarget == null)
            throw new InvalidOperationException("VQT removed a required generated renderer or control target.");
        var beforeAao = Snapshot(context, "after-vqt-before-external-write");
        result.blendshapeInputPreconditionObserved = beforeAao.blendShapeNames.Contains("ProbeShape") &&
                                                     beforeAao.blendShapeNames.Contains("FrozenShape");
        if (!result.blendshapeInputPreconditionObserved)
            throw new InvalidOperationException("AAOTrigger input mesh must contain animated ProbeShape and frozen FrozenShape before AAO.");
        var avatarAnimator = context.AvatarRootObject.GetComponent<Animator>();
        if (avatarAnimator == null) throw new InvalidOperationException("Animator disappeared before the external write.");
        active.animator = avatarAnimator;
        avatarAnimator.enabled = true;
        context.AvatarRootObject.SetActive(true);
        RebindWithoutWriteDefaults(avatarAnimator);
        avatarAnimator.Play("Base Layer.GeneratedState", 0, 1f);
        avatarAnimator.Update(1f);
        var evaluated = active.renderer.sharedMaterial;
        result.originalAnimatedMaterialObserved = evaluated == active.animated;
        result.convertedAnimatedMaterialObserved = evaluated == active.converted;
        result.materialPlatformPreconditionObserved = result.target == "Android"
            ? result.convertedAnimatedMaterialObserved
            : result.originalAnimatedMaterialObserved;
        result.animatedPreconditionObserved = result.materialPlatformPreconditionObserved;
        Snapshot(context, "animated-precondition-before-external-write");

        active.renderer.sharedMaterial = active.replacement;
        active.floatTarget.value = 4.37f;
        active.floatTarget.transform.localPosition = new Vector3(9f, 8f, 7f);
        active.floatTarget.transform.localScale = new Vector3(2f, 3f, 4f);
        result.replacementWriteObserved = active.renderer.sharedMaterial == active.replacement &&
                                          Mathf.Approximately(active.floatTarget.value, 4.37f) &&
                                          active.floatTarget.transform.localPosition == new Vector3(9f, 8f, 7f) &&
                                          active.floatTarget.transform.localScale == new Vector3(2f, 3f, 4f);
        Snapshot(context, "external-replacement-write");
    }

    internal static void AfterAao(BuildContext context)
    {
        if (active == null) return;
        var after = Snapshot(context, "after-aao-and-ndmf-contexts");
        active.result.replacementSurvivedAao = after.materialId == active.replacement.GetInstanceID();
        active.result.floatWriteSurvivedAao = Mathf.Approximately(after.controlFloat, 4.37f);
        active.result.transformWriteSurvivedAao = after.localPosition == new Vector3(9f, 8f, 7f) &&
                                                  after.localScale == new Vector3(2f, 3f, 4f);
        active.result.probeShapeRetainedAfterAao = after.blendShapeNames.Contains("ProbeShape");
        active.result.frozenShapeRemovedAfterAao = !after.blendShapeNames.Contains("FrozenShape");
        active.result.status = active.result.errors.Count == 0 && active.result.animatedPreconditionObserved && active.result.replacementWriteObserved &&
                               active.result.controllerClearObserved && active.result.controllerRestoreObserved &&
                               active.result.controllerIdentityRestored && active.result.blendshapeInputPreconditionObserved &&
                               active.result.probeShapeRetainedAfterAao && active.result.frozenShapeRemovedAfterAao
            ? "observed"
            : "inconclusive";
        if (active.result.status == "inconclusive")
            active.result.inconclusiveReason = "NDMF completed, but the platform-specific animated material, external-write, controller clear/restore, or AAO blendshape precondition/result was not observed.";
        active = null;
    }

    private static void RunCase(string kind, string target)
    {
        var result = new CaseResult { rendererKind = kind, target = target, status = "inconclusive" };
        Results.Add(result);
        GameObject root = null;
        string folder = null;
        try
        {
            var id = Results.Count.ToString("D2");
            folder = GeneratedRoot + "/case-" + id;
            AssetDatabase.CreateFolder(GeneratedRoot, "case-" + id);
            var original = CreateMaterial(folder + "/Original.mat", "Original", Shader.Find("Standard"));
            var animated = CreateMaterial(folder + "/Animated.mat", "Animated", Shader.Find("Standard"));
            var replacement = CreateMaterial(folder + "/Replacement.mat", "Replacement", Shader.Find("Standard"));
            var converted = CreateMaterial(folder + "/Converted.mat", "Converted", Shader.Find("VRChat/Mobile/Toon Standard"));
            if (original == null || animated == null || replacement == null || converted == null)
                throw new InvalidOperationException("Required generated source or SDK shader is unavailable.");

            root = new GameObject("PackageProbeAvatar-" + id);
            var descriptor = root.AddComponent<VRCAvatarDescriptor>();
            descriptor.ViewPosition = new Vector3(0f, 1.6f, 0f);
            root.AddComponent<VRC.SDKBase.PipelineManager>();
            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = CreateController(folder + "/controller.controller", kind, animated, original, root);

            var targetObject = new GameObject("Target");
            targetObject.transform.SetParent(root.transform, false);
            var targetMesh = CreateMesh(folder + "/target-mesh.asset", false);
            Renderer renderer;
            if (kind == "MeshRenderer")
            {
                targetObject.AddComponent<MeshFilter>().sharedMesh = targetMesh;
                renderer = targetObject.AddComponent<MeshRenderer>();
            }
            else if (kind == "ParticleSystemRenderer")
            {
                targetObject.AddComponent<ParticleSystem>();
                var particle = targetObject.GetComponent<ParticleSystemRenderer>();
                particle.renderMode = ParticleSystemRenderMode.Mesh;
                particle.mesh = targetMesh;
                renderer = particle;
            }
            else
            {
                var skinned = targetObject.AddComponent<SkinnedMeshRenderer>();
                skinned.sharedMesh = targetMesh;
                renderer = skinned;
            }
            renderer.sharedMaterial = original;

            var aaoTrigger = new GameObject("AAOTrigger");
            aaoTrigger.transform.SetParent(root.transform, false);
            var aaoRenderer = aaoTrigger.AddComponent<SkinnedMeshRenderer>();
            aaoRenderer.sharedMesh = CreateMesh(folder + "/aao-trigger-mesh.asset", true);
            aaoRenderer.sharedMaterial = original;
            aaoRenderer.enabled = false;
            // A generated AAO tag enables Trace and Optimize and forces its MeshInfo2 lifecycle around this blendshape.
            var freezeType = Type.GetType("Anatawa12.AvatarOptimizer.FreezeBlendShape, com.anatawa12.avatar-optimizer.runtime");
            if (freezeType == null) throw new InvalidOperationException("AAO FreezeBlendShape type was not loaded.");
            var freezeComponent = aaoTrigger.AddComponent(freezeType);
            var shapeSetField = freezeType.GetField("shapeKeysSet", BindingFlags.Instance | BindingFlags.Public);
            var shapeSet = shapeSetField?.GetValue(freezeComponent);
            var setShapeNames = shapeSet?.GetType().GetMethod("SetValueNonPrefab", BindingFlags.Instance | BindingFlags.Public);
            if (setShapeNames == null) throw new InvalidOperationException("AAO FreezeBlendShape set API was not found.");
            setShapeNames.Invoke(shapeSet, new object[] { new[] { "FrozenShape" } });

            var floatObject = new GameObject("Control");
            floatObject.transform.SetParent(root.transform, false);
            var floatTarget = floatObject.AddComponent<ReproFloatTarget>();
            var vqtSettings = root.AddComponent<KRT.VRCQuestTools.Components.AvatarConverterSettings>();
            vqtSettings.defaultMaterialConvertSettings = new KRT.VRCQuestTools.Models.MaterialReplaceSettings { material = converted };
            vqtSettings.assignNetworkIds = false;
            vqtSettings.removeAvatarDynamics = false;

            root.SetActive(true);
            RebindWithoutWriteDefaults(animator);
            animator.Play("Base Layer.GeneratedState", 0, 1f);
            animator.Update(1f);
            result.animatedPreconditionObserved = renderer.sharedMaterial == animated;
            active = new ActiveCase
            {
                result = result,
                root = root,
                renderer = renderer,
                aaoRenderer = aaoRenderer,
                animator = animator,
                floatTarget = floatTarget,
                animated = animated,
                converted = converted,
                replacement = replacement
            };
            SnapshotLocal(result, "before-ndmf", animator, renderer, floatTarget, aaoRenderer);
            AvatarProcessor.ProcessAvatar(root, nadena.dev.ndmf.AmbientPlatform.CurrentPlatform);
            if (active != null)
                throw new InvalidOperationException("Expected package integration passes did not bracket the AAO phase.");

        }
        catch (Exception e)
        {
            result.status = "error";
            result.errors.Add(e.GetType().FullName + ": " + e.Message);
            active = null;
            Debug.LogException(e);
        }
        finally
        {
            active = null;
            if (root != null) UnityEngine.Object.DestroyImmediate(root);
            if (folder != null && AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
        }
    }

    private static Snapshot Snapshot(BuildContext context, string phase)
    {
        var renderer = context.AvatarRootObject.transform.Find("Target")?.GetComponent<Renderer>();
        var animator = context.AvatarRootObject.GetComponent<Animator>();
        var floatTarget = context.AvatarRootObject.GetComponentInChildren<ReproFloatTarget>(true);
        var aaoRenderer = FindAaoRenderer(context.AvatarRootObject);
        if (renderer == null || animator == null || floatTarget == null || aaoRenderer == null)
            throw new InvalidOperationException("A required generated probe component was removed during processing.");
        active.root = context.AvatarRootObject;
        active.renderer = renderer;
        active.animator = animator;
        active.floatTarget = floatTarget;
        active.aaoRenderer = aaoRenderer;
        var snapshot = SnapshotLocal(active.result, phase, animator, renderer, floatTarget, aaoRenderer);
        return snapshot;
    }

    private static void OnLogMessage(string message, string stackTrace, LogType type)
    {
        if (active != null && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
            active.result.errors.Add(type + ": " + message);
        if (active == null || !message.StartsWith("VQT_AAO_PROBE|", StringComparison.Ordinal)) return;
        active.result.animatorLifecycleEvents.Add(message);
        var phase = message.Split('|')[1];
        var controllerField = message.Split('|').LastOrDefault(part => part.StartsWith("controller=", StringComparison.Ordinal));
        var controllerId = 0;
        if (controllerField != null) int.TryParse(controllerField.Substring("controller=".Length), out controllerId);
        if (active.result.replacementWriteObserved && phase == "before-clear")
            active.result.controllerIdBeforeClear = controllerId;
        if (active.result.replacementWriteObserved && phase == "after-clear")
        {
            active.result.controllerClearObserved = controllerId == 0;
            active.result.controllerIdAfterClear = controllerId;
        }
        if (active.result.replacementWriteObserved && phase == "after-restore")
        {
            active.result.controllerRestoreObserved = controllerId != 0;
            active.result.controllerIdAfterRestore = controllerId;
            active.result.controllerIdentityRestored = active.result.controllerIdBeforeClear != 0 &&
                                                       active.result.controllerIdBeforeClear == controllerId;
        }
        if (active.root == null || active.renderer == null || active.floatTarget == null || active.animator == null) return;
        SnapshotLocal(active.result, "aao-" + phase, active.animator, active.renderer, active.floatTarget, active.aaoRenderer);
    }

    private static Snapshot SnapshotLocal(CaseResult result, string phase, Animator animator, Renderer renderer, ReproFloatTarget floatTarget, SkinnedMeshRenderer aaoRenderer)
    {
        var material = renderer.sharedMaterial;
        var controller = animator.runtimeAnimatorController;
        var currentStateHash = 0;
        var normalizedStateTime = 0f;
        string animationStateReadError = null;
        if (animator.isInitialized)
        {
            try
            {
                var stateInfo = animator.GetCurrentAnimatorStateInfo(0);
                currentStateHash = stateInfo.fullPathHash;
                normalizedStateTime = stateInfo.normalizedTime;
            }
            catch (Exception e)
            {
                animationStateReadError = e.GetType().FullName + ": " + e.Message;
                result.errors.Add("Animator state snapshot failed: " + animationStateReadError);
            }
        }
        var bindings = new List<string>();
        var objectKeys = new List<string>();
        var floatBindings = new List<string>();
        var clips = new List<AnimationClip>();
        var overrideMappings = new List<string>();
        if (controller is AnimatorOverrideController overrideController)
        {
            var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            overrideController.GetOverrides(overrides);
            foreach (var pair in overrides)
            {
                overrideMappings.Add((pair.Key == null ? "<null>" : pair.Key.name) + "=>" + (pair.Value == null ? "<null>" : pair.Value.name));
                if (pair.Value != null) clips.Add(pair.Value);
            }
        }
        else if (controller is AnimatorController animatorController)
        {
            foreach (var layer in animatorController.layers)
            foreach (var state in layer.stateMachine.states)
                if (state.state.motion is AnimationClip clip) clips.Add(clip);
        }
        foreach (var clip in clips)
        {
            foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
            {
                bindings.Add(binding.path + "|" + binding.propertyName + "|" + clip.name);
                foreach (var key in AnimationUtility.GetObjectReferenceCurve(clip, binding))
                {
                    var keyMaterial = key.value as Material;
                    objectKeys.Add(binding.path + "|" + binding.propertyName + "|t=" + key.time.ToString("R") + "|" +
                                   (keyMaterial == null ? "<null>" : keyMaterial.GetInstanceID() + "|" + keyMaterial.name + "|" +
                                    (keyMaterial.shader == null ? "<null>" : keyMaterial.shader.name)));
                }
            }
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
                floatBindings.Add(binding.path + "|" + binding.type.FullName + "|" + binding.propertyName + "|" + clip.name);
        }
        var snapshot = new Snapshot
        {
            phase = phase,
            controllerId = controller == null ? 0 : controller.GetInstanceID(),
            controllerName = controller == null ? "<null>" : controller.name,
            controllerType = controller == null ? "<null>" : controller.GetType().FullName,
            overrideMappings = overrideMappings.ToArray(),
            animatorInitialized = animator.isInitialized,
            animatorEnabled = animator.enabled,
            animatorActiveInHierarchy = animator.gameObject.activeInHierarchy,
            currentStateHash = currentStateHash,
            normalizedStateTime = normalizedStateTime,
            animationStateReadError = animationStateReadError,
            materialId = material == null ? 0 : material.GetInstanceID(),
            materialName = material == null ? "<null>" : material.name,
            shaderName = material == null || material.shader == null ? "<null>" : material.shader.name,
            controlFloat = floatTarget.value,
            localPosition = floatTarget.transform.localPosition,
            localScale = floatTarget.transform.localScale,
            objectCurveBindings = bindings.ToArray(),
            objectCurveKeys = objectKeys.ToArray(),
            floatCurveBindings = floatBindings.ToArray(),
            blendShapeNames = aaoRenderer == null || aaoRenderer.sharedMesh == null
                ? Array.Empty<string>()
                : Enumerable.Range(0, aaoRenderer.sharedMesh.blendShapeCount).Select(aaoRenderer.sharedMesh.GetBlendShapeName).ToArray()
        };
        result.snapshots.Add(snapshot);
        return snapshot;
    }

    private static SkinnedMeshRenderer FindAaoRenderer(GameObject avatarRoot)
    {
        return avatarRoot.transform.Find("AAOTrigger")?.GetComponent<SkinnedMeshRenderer>();
    }

    private static RuntimeAnimatorController CreateController(string path, string rendererKind, Material animated, Material original, GameObject root)
    {
        var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
        var state = controller.layers[0].stateMachine.states[0].state;
        state.name = "GeneratedState";
        state.writeDefaultValues = false;
        var baseClip = new AnimationClip { name = "GeneratedBaseClip" };
        AssetDatabase.CreateAsset(baseClip, path.Replace("controller.controller", "base.anim"));
        state.motion = baseClip;
        controller.layers = new[] { controller.layers[0] };
        EditorUtility.SetDirty(controller);

        var clip = new AnimationClip { name = "GeneratedMaterialSwitch" };
        var pathToRenderer = "Target";
        var binding = new EditorCurveBinding
        {
            path = pathToRenderer,
            type = rendererKind == "ParticleSystemRenderer" ? typeof(ParticleSystemRenderer) : rendererKind == "SkinnedMeshRenderer" ? typeof(SkinnedMeshRenderer) : typeof(MeshRenderer),
            propertyName = "m_Materials.Array.data[0]"
        };
        AnimationUtility.SetObjectReferenceCurve(clip, binding, new[]
        {
            new ObjectReferenceKeyframe { time = 0f, value = original },
            new ObjectReferenceKeyframe { time = 1f, value = animated }
        });
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Control", typeof(ReproFloatTarget), "value"),
            AnimationCurve.Linear(0f, 0f, 1f, 1f));
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Control", typeof(Transform), "m_LocalPosition.x"),
            AnimationCurve.Linear(0f, 0f, 1f, 1f));
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("AAOTrigger", typeof(SkinnedMeshRenderer), "blendShape.ProbeShape"),
            AnimationCurve.Linear(0f, 0f, 1f, 100f));
        var clipSettings = AnimationUtility.GetAnimationClipSettings(clip);
        clipSettings.loopTime = false;
        AnimationUtility.SetAnimationClipSettings(clip, clipSettings);
        AssetDatabase.CreateAsset(clip, path.Replace("controller.controller", "clip.anim"));
        var overrideController = new AnimatorOverrideController(controller) { name = "GeneratedOverrideController" };
        AssetDatabase.CreateAsset(overrideController, path.Replace("controller.controller", "override.controller"));
        overrideController[baseClip] = clip;
        EditorUtility.SetDirty(overrideController);
        return overrideController;
    }

    private static Mesh CreateMesh(string path, bool blendShape)
    {
        var mesh = new Mesh { name = "GeneratedMesh" };
        mesh.vertices = new[] { new Vector3(-0.1f, 0f, 0f), new Vector3(0.1f, 0f, 0f), new Vector3(0f, 0.2f, 0f) };
        mesh.triangles = new[] { 0, 1, 2 };
        mesh.RecalculateBounds();
        mesh.RecalculateNormals();
        if (blendShape)
        {
            mesh.AddBlendShapeFrame("ProbeShape", 100f, new[] { Vector3.up, Vector3.up, Vector3.up }, new Vector3[3], new Vector3[3]);
            mesh.AddBlendShapeFrame("FrozenShape", 100f, new[] { Vector3.down, Vector3.down, Vector3.down }, new Vector3[3], new Vector3[3]);
        }
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    private static Material CreateMaterial(string path, string name, Shader shader)
    {
        var material = new Material(shader) { name = name };
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static void RebindWithoutWriteDefaults(Animator animator)
    {
        if (RebindWithoutWriteDefaultsMethod == null)
            throw new MissingMethodException("Unity 2022.3 Animator.Rebind(bool) was not found.");
        RebindWithoutWriteDefaultsMethod.Invoke(animator, new object[] { false });
    }

    private static Dictionary<string, string> ReadPackageVersions()
    {
        var result = new Dictionary<string, string>();
        foreach (var id in new[] { "com.vrchat.base", "com.vrchat.avatars", "com.anatawa12.avatar-optimizer", "com.github.kurotu.vrc-quest-tools", "nadena.dev.ndmf" })
        {
            var json = File.ReadAllText(ProjectPath("Packages/" + id + "/package.json"));
            var metadata = JsonUtility.FromJson<PackageMetadata>(json);
            result[id] = metadata.version;
        }
        return result;
    }

    [Serializable]
    private sealed class PackageMetadata { public string version; }

    private static void DeleteGenerated()
    {
        if (AssetDatabase.IsValidFolder(GeneratedRoot)) AssetDatabase.DeleteAsset(GeneratedRoot);
        AssetDatabase.Refresh();
    }

    private static string ProjectPath(string relativePath)
    {
        return Path.Combine(Directory.GetParent(Application.dataPath).FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
    }
}
