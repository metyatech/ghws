using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class RendererMaterialProbe
{
    private const string Root = "Assets/Generated";
    private static readonly List<string> Errors = new List<string>();

    [Serializable]
    private sealed class Snapshot
    {
        public string step;
        public string rendererType;
        public string[] materialNames;
        public int[] materialInstanceIds;
        public bool hasGlossiness;
        public float glossiness;
        public float probeFloat;
        public Vector3 localPosition;
        public Vector3 localScale;
        public bool animatorPresent;
        public bool animatorEnabled;
        public bool animatorInitialized;
        public bool controllerAssigned;
        public string controllerName;
        public int controllerInstanceId;
        public bool gameObjectActive;
        public bool rendererEnabled;
        public string[] errors;
    }

    [Serializable]
    private sealed class Result
    {
        public string scenario;
        public string evaluationStatus;
        public bool requiresAnimatedMaterialPrecondition;
        public bool preconditionMaterialAnimated;
        public bool assertionsPassed;
        public bool controllerNullPreconditionMet;
        public bool controllerNullRestoredOriginal;
        public bool controllerRestoreChangedMaterial;
        public bool controllerRestoreUpdateChangedMaterial;
        public string inconclusiveReason;
        public List<Snapshot> snapshots = new List<Snapshot>();
        public List<string> assertions = new List<string>();
    }

    public static void Run()
    {
        try
        {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var resultsDirectory = Path.Combine(projectRoot, "Results");
            Directory.CreateDirectory(resultsDirectory);
            File.Delete(Path.Combine(resultsDirectory, "probe-failure.txt"));
            AssetDatabase.DeleteAsset(Root);
            AssetDatabase.CreateFolder("Assets", "Generated");
            Application.logMessageReceived += OnLog;
            var results = new List<Result>();
            foreach (var rendererType in new[] { "MeshRenderer", "ParticleSystemRenderer", "SkinnedMeshRenderer" })
            {
                results.Add(RunCase(rendererType, "none", "enabled-active-wd-on"));
                foreach (var scenario in new[]
                {
                    "no-binding", "assigned", "evaluated", "rebind-true", "rebind-false",
                    "renderer-material-null-restore", "controller-null-restore", "controller-null-restore-control"
                })
                foreach (var flags in new[] { "enabled-active-wd-on", "disabled-active-wd-on", "enabled-inactive-wd-on", "enabled-active-wd-off" })
                    results.Add(RunCase(rendererType, scenario, flags));
            }

            var summary = new Wrapper { cases = results };
            summary.caseCount = results.Count;
            summary.inconclusiveCount = results.FindAll(c => c.evaluationStatus == "inconclusive").Count;
            summary.failedAssertionCount = results.FindAll(c => !c.assertionsPassed).Count;
            summary.controllerNullCaseCount = results.FindAll(c => c.scenario.Contains("/controller-null-restore/")).Count;
            summary.animatedControllerNullPreconditionCount = results.FindAll(c => c.scenario.Contains("/controller-null-restore/") && c.preconditionMaterialAnimated).Count;
            summary.controllerNullRestoredOriginalCount = results.FindAll(c => c.scenario.Contains("/controller-null-restore/") && c.controllerNullRestoredOriginal).Count;
            summary.controllerRestoreChangedMaterialCount = results.FindAll(c => c.scenario.Contains("/controller-null-restore/") && c.controllerRestoreChangedMaterial).Count;
            summary.controllerRestoreUpdateChangedMaterialCount = results.FindAll(c => c.scenario.Contains("/controller-null-restore/") && c.controllerRestoreUpdateChangedMaterial).Count;
            summary.controllerNullControlCaseCount = results.FindAll(c => c.scenario.Contains("/controller-null-restore-control/")).Count;
            File.WriteAllText(Path.Combine(resultsDirectory, "probe-results.json"), JsonUtility.ToJson(summary, true));
            Debug.Log("Renderer material probe finished: " + summary.caseCount + " cases; " + summary.inconclusiveCount + " inconclusive; " + summary.failedAssertionCount + " failed assertions");
            if (summary.failedAssertionCount > 0) EditorApplication.Exit(1);
        }
        catch (Exception e)
        {
            var resultsDirectory = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Results");
            Directory.CreateDirectory(resultsDirectory);
            File.WriteAllText(Path.Combine(resultsDirectory, "probe-failure.txt"), e.ToString());
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
        finally
        {
            Application.logMessageReceived -= OnLog;
            AssetDatabase.DeleteAsset(Root);
        }
    }

    [Serializable]
    private sealed class Wrapper
    {
        public int caseCount;
        public int inconclusiveCount;
        public int failedAssertionCount;
        public int controllerNullCaseCount;
        public int animatedControllerNullPreconditionCount;
        public int controllerNullRestoredOriginalCount;
        public int controllerRestoreChangedMaterialCount;
        public int controllerRestoreUpdateChangedMaterialCount;
        public int controllerNullControlCaseCount;
        public List<Result> cases;
    }

    private static Result RunCase(string rendererType, string scenario, string flags)
    {
        Errors.Clear();
        var result = new Result { scenario = rendererType + "/" + scenario + "/" + flags };
        result.requiresAnimatedMaterialPrecondition = scenario == "evaluated" || scenario.StartsWith("rebind-", StringComparison.Ordinal) ||
            scenario == "renderer-material-null-restore" || scenario == "controller-null-restore";
        var requiresEvaluation = result.requiresAnimatedMaterialPrecondition || scenario == "controller-null-restore-control";
        var folderName = result.scenario.Replace('/', '_');
        var folder = Root + "/" + folderName;
        AssetDatabase.CreateFolder(Root, folderName);
        var root = new GameObject("Case_" + result.scenario.Replace('/', '_'));
        Renderer renderer = null;
        GameObject rendererObject = null;
        Mesh generatedMesh = null;
        try
        {
            rendererObject = new GameObject("Renderer");
            rendererObject.transform.SetParent(root.transform, false);
            renderer = AddRenderer(rendererObject, rendererType);
            generatedMesh = renderer is SkinnedMeshRenderer skinnedMeshRenderer ? skinnedMeshRenderer.sharedMesh :
                renderer is ParticleSystemRenderer particleSystemRenderer ? particleSystemRenderer.mesh : rendererObject.GetComponent<MeshFilter>().sharedMesh;
            rendererObject.AddComponent<ReproFloatTarget>();
            var original = MakeMaterial("Original", 0.17f, folder + "/Original.mat");
            var animated = MakeMaterial("Animated", 0.43f, folder + "/Animated.mat");
            var replacement = MakeMaterial("Replacement", 0.79f, folder + "/Replacement.mat");
            renderer.sharedMaterial = original;
            rendererObject.transform.localPosition = new Vector3(1, 2, 3);
            rendererObject.transform.localScale = Vector3.one;

            var hasAnimator = scenario != "none";
            Animator animator = null;
            RuntimeAnimatorController controller = null;
            if (hasAnimator)
            {
                animator = root.AddComponent<Animator>();
                animator.applyRootMotion = false;
                animator.enabled = !flags.StartsWith("disabled", StringComparison.Ordinal);
                var hasMaterialCurve = scenario != "no-binding" && scenario != "controller-null-restore-control";
                CreateController(folder, scenario == "no-binding" ? null : rendererObject.transform, original, animated,
                    flags.EndsWith("wd-off", StringComparison.Ordinal), hasMaterialCurve);
                controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(folder + "/Controller.controller");
                animator.runtimeAnimatorController = controller;
            }
            if (flags.Contains("inactive")) root.SetActive(false);
            if (flags.StartsWith("disabled", StringComparison.Ordinal)) renderer.enabled = false;

            Take(result, "initial", renderer, animator, rendererObject);
            if (requiresEvaluation)
            {
                if (root.activeInHierarchy && animator != null) Attempt("evaluate-at-animated-key", () => EvaluateAtAnimatedKey(animator));
                Take(result, "after-evaluate-at-animated-key", renderer, animator, rendererObject);
                result.preconditionMaterialAnimated = renderer.sharedMaterial == animated;
                if (result.requiresAnimatedMaterialPrecondition)
                    result.assertions.Add("preconditionMaterialAnimated=" + result.preconditionMaterialAnimated);
            }
            if (scenario == "rebind-true" || scenario == "rebind-false")
            {
                Attempt("Animator.Rebind(" + (scenario == "rebind-true") + ")", () => RebindWithFlag(animator, scenario == "rebind-true"));
                Take(result, "after-Rebind(" + (scenario == "rebind-true" ? "true" : "false") + ")", renderer, animator, rendererObject);
            }
            if (scenario == "renderer-material-null-restore")
            {
                Attempt("assign-null-material", () => renderer.sharedMaterials = new Material[] { null });
                Take(result, "after-direct-null", renderer, animator, rendererObject);
                Attempt("restore-replacement-material", () => renderer.sharedMaterials = new[] { replacement });
                Take(result, "after-direct-restore-replacement", renderer, animator, rendererObject);
                if (root.activeInHierarchy) Attempt("evaluate-after-renderer-material-restore", () => EvaluateAtAnimatedKey(animator));
                Take(result, "after-update-following-restore", renderer, animator, rendererObject);
            }
            if (scenario == "controller-null-restore" || scenario == "controller-null-restore-control")
            {
                result.controllerNullRestoredOriginal = false;
                result.controllerRestoreChangedMaterial = false;
                result.controllerNullPreconditionMet = animator != null && animator.isInitialized && root.activeInHierarchy &&
                    (scenario == "controller-null-restore-control" || result.preconditionMaterialAnimated);
                if (result.controllerNullPreconditionMet)
                {
                    var savedController = animator.runtimeAnimatorController;
                    var beforeNullId = MaterialId(renderer.sharedMaterial);
                    Attempt("assign-null-controller", () => animator.runtimeAnimatorController = null);
                    Take(result, "after-controller-null", renderer, animator, rendererObject);
                    result.controllerNullRestoredOriginal = renderer.sharedMaterial == original;
                    var afterNullId = MaterialId(renderer.sharedMaterial);
                    Attempt("restore-same-controller", () => animator.runtimeAnimatorController = savedController);
                    Take(result, "after-controller-restore-immediate", renderer, animator, rendererObject);
                    var afterRestoreId = MaterialId(renderer.sharedMaterial);
                    result.controllerRestoreChangedMaterial = afterRestoreId != afterNullId;
                    if (root.activeInHierarchy) Attempt("evaluate-after-controller-restore", () => EvaluateAtAnimatedKey(animator));
                    Take(result, "after-controller-restore-update", renderer, animator, rendererObject);
                    result.controllerRestoreUpdateChangedMaterial = MaterialId(renderer.sharedMaterial) != afterRestoreId;
                    result.assertions.Add("controllerNullRestoredOriginal=" + result.controllerNullRestoredOriginal);
                    result.assertions.Add("controllerRestoreChangedMaterial=" + result.controllerRestoreChangedMaterial);
                    result.assertions.Add("controllerRestoreUpdateChangedMaterial=" + result.controllerRestoreUpdateChangedMaterial);
                    result.assertions.Add("savedControllerInstanceId=" + (savedController == null ? 0 : savedController.GetInstanceID()));
                    result.assertions.Add("preNullMaterialInstanceId=" + beforeNullId);
                    result.assertions.Add("postNullMaterialInstanceId=" + afterNullId);
                    result.assertions.Add("postRestoreMaterialInstanceId=" + afterRestoreId);
                }
                else
                {
                    result.inconclusiveReason = "EditMode Animator evaluation did not establish the controller-null test precondition";
                }
            }

            if (result.requiresAnimatedMaterialPrecondition && !result.preconditionMaterialAnimated)
                result.inconclusiveReason = "EditMode Animator evaluation did not establish the animated-material precondition";
            if ((scenario == "controller-null-restore" || scenario == "controller-null-restore-control") && !result.controllerNullPreconditionMet)
                result.inconclusiveReason = "EditMode Animator evaluation did not establish the controller-null precondition";
            result.evaluationStatus = result.inconclusiveReason == null ? "observed-editmode" : "inconclusive";
            result.assertionsPassed = (!result.requiresAnimatedMaterialPrecondition || result.preconditionMaterialAnimated) &&
                ((scenario != "controller-null-restore" && scenario != "controller-null-restore-control") || result.controllerNullPreconditionMet);

            return result;
        }
        finally
        {
            if (root != null) UnityEngine.Object.DestroyImmediate(root);
            if (generatedMesh != null) UnityEngine.Object.DestroyImmediate(generatedMesh);
            AssetDatabase.DeleteAsset(folder);
        }
    }

    private static Renderer AddRenderer(GameObject go, string kind)
    {
        var mesh = new Mesh { name = "GeneratedMesh" };
        mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
        mesh.triangles = new[] { 0, 1, 2 };
        mesh.RecalculateBounds();
        if (kind == "MeshRenderer")
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            return go.AddComponent<MeshRenderer>();
        }
        if (kind == "ParticleSystemRenderer")
        {
            go.AddComponent<ParticleSystem>();
            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.mesh = mesh;
            return psr;
        }
        var smr = go.AddComponent<SkinnedMeshRenderer>();
        smr.sharedMesh = mesh;
        return smr;
    }

    private static Material MakeMaterial(string name, float gloss, string assetPath)
    {
        var shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
        if (shader == null) throw new InvalidOperationException("No built-in Standard or Sprites/Default shader was found");
        var material = new Material(shader) { name = name };
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", gloss);
        AssetDatabase.CreateAsset(material, assetPath);
        return material;
    }

    private static void CreateController(string folder, Transform target, Material original, Material animated, bool writeDefaultsOff, bool includeMaterialCurve)
    {
        var clipPath = folder + "/Animation.anim";
        var controllerPath = folder + "/Controller.controller";
        var clip = new AnimationClip { name = "GeneratedAnimation" };
        if (target != null)
        {
            var path = AnimationUtility.CalculateTransformPath(target, target.root);
            var binding = EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition.x");
            AnimationUtility.SetEditorCurve(clip, binding, AnimationCurve.Linear(0, 1, 1, 5));
            var floatBinding = EditorCurveBinding.FloatCurve(path, typeof(ReproFloatTarget), "value");
            AnimationUtility.SetEditorCurve(clip, floatBinding, AnimationCurve.Linear(0, 0.13f, 1, 0.91f));
            if (includeMaterialCurve)
            {
                var objectBinding = EditorCurveBinding.PPtrCurve(path, typeof(Renderer), "m_Materials.Array.data[0]");
                AnimationUtility.SetObjectReferenceCurve(clip, objectBinding, new[]
                {
                    new ObjectReferenceKeyframe { time = 0f, value = original },
                    new ObjectReferenceKeyframe { time = 1f, value = animated }
                });
            }
        }
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = false;
        settings.startTime = 0f;
        settings.stopTime = 1f;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AssetDatabase.CreateAsset(clip, clipPath);
        var controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        var state = controller.layers[0].stateMachine.AddState("GeneratedState");
        state.motion = clip;
        state.writeDefaultValues = !writeDefaultsOff;
        controller.layers[0].stateMachine.defaultState = state;
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    private static void EvaluateAtAnimatedKey(Animator animator)
    {
        animator.Play(Animator.StringToHash("Base Layer.GeneratedState"), 0, 0f);
        animator.Update(0f);
        animator.Update(1f);
    }

    private static void Take(Result result, string step, Renderer renderer, Animator animator, GameObject rendererObject)
    {
        var materials = renderer.sharedMaterials;
        var names = new string[materials.Length];
        var ids = new int[materials.Length];
        for (var i = 0; i < materials.Length; i++)
        {
            names[i] = materials[i] == null ? "<null>" : materials[i].name;
            ids[i] = materials[i] == null ? 0 : materials[i].GetInstanceID();
        }
        var shader = renderer.sharedMaterial == null ? null : renderer.sharedMaterial.shader;
        var snapshot = new Snapshot
        {
            step = step,
            rendererType = renderer.GetType().Name,
            materialNames = names,
            materialInstanceIds = ids,
            hasGlossiness = shader != null && renderer.sharedMaterial.HasProperty("_Glossiness"),
            glossiness = shader != null && renderer.sharedMaterial.HasProperty("_Glossiness") ? renderer.sharedMaterial.GetFloat("_Glossiness") : 0f,
            localPosition = rendererObject.transform.localPosition,
            localScale = rendererObject.transform.localScale,
            probeFloat = rendererObject.GetComponent<ReproFloatTarget>().value,
            animatorPresent = animator != null,
            animatorEnabled = animator != null && animator.enabled,
            animatorInitialized = animator != null && animator.isInitialized,
            controllerAssigned = animator != null && animator.runtimeAnimatorController != null,
            controllerName = animator == null || animator.runtimeAnimatorController == null ? "<null>" : animator.runtimeAnimatorController.name,
            controllerInstanceId = animator == null || animator.runtimeAnimatorController == null ? 0 : animator.runtimeAnimatorController.GetInstanceID(),
            gameObjectActive = rendererObject.activeInHierarchy,
            rendererEnabled = renderer.enabled,
            errors = Errors.ToArray()
        };
        result.snapshots.Add(snapshot);
    }

    private static void RebindWithFlag(Animator animator, bool writeDefaultValues)
    {
        var method = typeof(Animator).GetMethod("Rebind", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, new[] { typeof(bool) }, null);
        if (method == null)
        {
            Errors.Add("Reflection: Animator.Rebind(bool) was not found");
            return;
        }
        method.Invoke(animator, new object[] { writeDefaultValues });
    }

    private static int MaterialId(Material material)
    {
        return material == null ? 0 : material.GetInstanceID();
    }

    private static void Attempt(string operation, Action action)
    {
        try { action(); }
        catch (Exception e) { Errors.Add(operation + ": " + e); }
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            Errors.Add(type + ": " + condition);
    }
}
