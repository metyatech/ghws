using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class ExternalWriteProbe
{
    private const string Root = "Assets/GeneratedExternalWrite";
    private static readonly List<string> Errors = new List<string>();
    private const float ExternalFloat = 4.37f;
    private static readonly Vector3 ExternalPosition = new Vector3(9, 8, 7);
    private static readonly Vector3 ExternalScale = new Vector3(2, 3, 4);

    [Serializable]
    private sealed class Snapshot
    {
        public string step;
        public string rendererType;
        public int materialInstanceId;
        public string materialName;
        public float probeFloat;
        public Vector3 localPosition;
        public Vector3 localScale;
        public bool animatorInitialized;
        public bool animatorEnabled;
        public bool rendererEnabled;
        public bool active;
        public int controllerInstanceId;
        public string controllerName;
        public string[] errors;
    }

    [Serializable]
    private sealed class CaseResult
    {
        public string scenario;
        public string rendererType;
        public string configuration;
        public bool materialCurvePresent;
        public bool explicitEvaluationAttempted;
        public bool animatedMaterialObservedBeforeExternalWrite;
        public bool externalWriteObservedImmediately;
        public bool requiresAnimatedPrecondition;
        public string evaluationSkipReason;
        public bool controllerClearedIdentityObserved;
        public bool savedControllerRestoredIdentityObserved;
        public bool firstClearChangedMaterial;
        public bool firstRestoreChangedMaterial;
        public bool secondControllerClearedIdentityObserved;
        public bool secondControllerRestoredIdentityObserved;
        public bool secondClearChangedMaterial;
        public bool secondRestoreChangedMaterial;
        public string status;
        public string inconclusiveReason;
        public int errorCount;
        public int savedControllerInstanceId;
        public int generatedControllerInstanceId;
        public List<Snapshot> snapshots = new List<Snapshot>();
        public List<string> errors = new List<string>();
    }

    [Serializable]
    private sealed class Summary
    {
        public int caseCount;
        public int inconclusiveCount;
        public int errorCaseCount;
        public int assertionFailureCount;
        public int externalWriteObservedCount;
        public int animatedPreconditionObservedCount;
        public int controllerClearedIdentityObservedCount;
        public int savedControllerRestoredIdentityObservedCount;
        public List<CaseResult> cases;
    }

    private sealed class Configuration
    {
        public string name;
        public bool animatorEnabled;
        public bool rendererEnabled;
        public bool active;
        public bool writeDefaultsOff;
    }

    public static void Run()
    {
        var resultsDirectory = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Results");
        var exitCode = 0;
        try
        {
            Directory.CreateDirectory(resultsDirectory);
            File.Delete(Path.Combine(resultsDirectory, "external-write-probe-failure.txt"));
            AssetDatabase.DeleteAsset(Root);
            AssetDatabase.CreateFolder("Assets", "GeneratedExternalWrite");
            Application.logMessageReceived += OnLog;

            var cases = new List<CaseResult>();
            foreach (var rendererType in new[] { "MeshRenderer", "ParticleSystemRenderer", "SkinnedMeshRenderer" })
            foreach (var configuration in Configurations())
            foreach (var scenario in new[]
            {
                "no-material-binding", "assigned-unupdated", "evaluated",
                "rebind-false-before-write", "rebind-true-before-write",
                "rebind-false-after-write", "rebind-true-after-write",
                "clear-before-conversion", "two-clear-cycle"
            })
                cases.Add(RunCase(rendererType, configuration, scenario));

            var summary = new Summary
            {
                cases = cases,
                caseCount = cases.Count,
                inconclusiveCount = cases.FindAll(c => c.status == "inconclusive").Count,
                errorCaseCount = cases.FindAll(c => c.status == "error").Count,
                assertionFailureCount = cases.FindAll(c => c.status == "assertion-failed").Count,
                externalWriteObservedCount = cases.FindAll(c => c.externalWriteObservedImmediately).Count,
                animatedPreconditionObservedCount = cases.FindAll(c => c.animatedMaterialObservedBeforeExternalWrite).Count,
                controllerClearedIdentityObservedCount = cases.FindAll(c => c.controllerClearedIdentityObserved).Count,
                savedControllerRestoredIdentityObservedCount = cases.FindAll(c => c.savedControllerRestoredIdentityObserved).Count
            };
            File.WriteAllText(Path.Combine(resultsDirectory, "external-write-probe-results.json"), JsonUtility.ToJson(summary, true));
            exitCode = summary.errorCaseCount + summary.assertionFailureCount > 0 ? 1 : 0;
            Debug.Log("External write probe finished: " + summary.caseCount + " cases; " + summary.inconclusiveCount +
                " inconclusive; " + summary.errorCaseCount + " error cases; " + summary.assertionFailureCount + " assertion failures");
        }
        catch (Exception e)
        {
            Directory.CreateDirectory(resultsDirectory);
            File.WriteAllText(Path.Combine(resultsDirectory, "external-write-probe-failure.txt"), e.ToString());
            Debug.LogException(e);
            exitCode = 1;
        }
        finally
        {
            Application.logMessageReceived -= OnLog;
            try
            {
                if (AssetDatabase.IsValidFolder(Root) && !AssetDatabase.DeleteAsset(Root))
                    throw new IOException("Could not remove generated folder " + Root);
            }
            catch (Exception e)
            {
                Directory.CreateDirectory(resultsDirectory);
                File.WriteAllText(Path.Combine(resultsDirectory, "external-write-probe-failure.txt"), e.ToString());
                Debug.LogException(e);
                exitCode = 1;
            }
        }

        if (exitCode != 0) EditorApplication.Exit(exitCode);
    }

    private static IEnumerable<Configuration> Configurations()
    {
        yield return new Configuration { name = "controller-on-renderer-on-active-wd-on", animatorEnabled = true, rendererEnabled = true, active = true };
        yield return new Configuration { name = "controller-off-renderer-on-active-wd-on", animatorEnabled = false, rendererEnabled = true, active = true };
        yield return new Configuration { name = "controller-on-renderer-off-active-wd-on", animatorEnabled = true, rendererEnabled = false, active = true };
        yield return new Configuration { name = "controller-off-renderer-off-active-wd-on", animatorEnabled = false, rendererEnabled = false, active = true };
        yield return new Configuration { name = "controller-on-renderer-on-inactive-wd-on", animatorEnabled = true, rendererEnabled = true, active = false };
        yield return new Configuration { name = "controller-on-renderer-on-active-wd-off", animatorEnabled = true, rendererEnabled = true, active = true, writeDefaultsOff = true };
    }

    private static CaseResult RunCase(string rendererType, Configuration configuration, string scenario)
    {
        Errors.Clear();
        var result = new CaseResult
        {
            rendererType = rendererType,
            configuration = configuration.name,
            scenario = rendererType + "/" + scenario + "/" + configuration.name,
            materialCurvePresent = scenario != "no-material-binding",
            explicitEvaluationAttempted = false,
            requiresAnimatedPrecondition = scenario != "assigned-unupdated" && scenario != "no-material-binding"
        };
        var folder = Root + "/" + result.scenario.Replace('/', '_');
        AssetDatabase.CreateFolder(Root, result.scenario.Replace('/', '_'));
        GameObject root = null;
        Renderer renderer = null;
        Mesh mesh = null;
        try
        {
            root = new GameObject("ExternalWriteCase_" + result.scenario.Replace('/', '_'));
            var rendererObject = new GameObject("Renderer");
            rendererObject.transform.SetParent(root.transform, false);
            renderer = AddRenderer(rendererObject, rendererType, out mesh);
            var target = rendererObject.AddComponent<ReproFloatTarget>();
            var original = MakeMaterial("Original", folder + "/Original.mat", 0.17f);
            var animated = MakeMaterial("Animated", folder + "/Animated.mat", 0.43f);
            var replacement = MakeMaterial("Replacement", folder + "/Replacement.mat", 0.79f);
            renderer.sharedMaterial = original;
            rendererObject.transform.localPosition = new Vector3(1, 2, 3);
            rendererObject.transform.localScale = Vector3.one;

            var animator = root.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.enabled = configuration.animatorEnabled;
            CreateController(folder, rendererObject.transform, original, animated, configuration.writeDefaultsOff, result.materialCurvePresent);
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(folder + "/Controller.controller");
            animator.runtimeAnimatorController = controller;
            renderer.enabled = configuration.rendererEnabled;
            if (!configuration.active) root.SetActive(false);
            result.generatedControllerInstanceId = controller.GetInstanceID();
            Take(result, "initial-after-controller-assignment", renderer, animator, rendererObject, target);

            if (scenario != "assigned-unupdated" && scenario != "no-material-binding" && root.activeInHierarchy)
            {
                result.explicitEvaluationAttempted = true;
                Attempt("evaluate-at-animated-key", () => EvaluateAtAnimatedKey(animator));
            }
            else if (scenario != "assigned-unupdated" && scenario != "no-material-binding")
                result.evaluationSkipReason = "GameObject inactive; explicit Animator.Update was skipped";
            if (scenario != "assigned-unupdated" && scenario != "no-material-binding")
                Take(result, "after-explicit-evaluation", renderer, animator, rendererObject, target);
            result.animatedMaterialObservedBeforeExternalWrite = renderer.sharedMaterial == animated;

            if (scenario == "rebind-false-before-write" || scenario == "rebind-true-before-write")
            {
                var writeDefaults = scenario == "rebind-true-before-write";
                Attempt("Rebind(" + writeDefaults + ")-before-write", () => RebindWithFlag(animator, writeDefaults));
                Take(result, "after-rebind-before-write", renderer, animator, rendererObject, target);
            }

            if (scenario == "clear-before-conversion")
            {
                var savedController = animator.runtimeAnimatorController;
                result.savedControllerInstanceId = Id(savedController);
                var materialBeforeClear = renderer.sharedMaterial;
                Attempt("clear-controller-before-external-write", () => animator.runtimeAnimatorController = null);
                Take(result, "after-controller-clear-before-write", renderer, animator, rendererObject, target);
                result.controllerClearedIdentityObserved = animator.runtimeAnimatorController == null;
                result.firstClearChangedMaterial = renderer.sharedMaterial != materialBeforeClear;
                WriteExternalState(renderer, target, rendererObject, replacement);
                Take(result, "after-external-write-while-controller-null", renderer, animator, rendererObject, target);
                result.externalWriteObservedImmediately = ExternalStateMatches(renderer, target, rendererObject, replacement);
                var materialBeforeRestore = renderer.sharedMaterial;
                Attempt("restore-controller-after-external-write", () => animator.runtimeAnimatorController = savedController);
                Take(result, "after-controller-restore-after-write", renderer, animator, rendererObject, target);
                result.savedControllerRestoredIdentityObserved = animator.runtimeAnimatorController == savedController;
                result.firstRestoreChangedMaterial = renderer.sharedMaterial != materialBeforeRestore;
            }
            else
            {
                WriteExternalState(renderer, target, rendererObject, replacement);
                Take(result, "after-external-write", renderer, animator, rendererObject, target);
                result.externalWriteObservedImmediately = ExternalStateMatches(renderer, target, rendererObject, replacement);

                if (scenario == "rebind-false-after-write" || scenario == "rebind-true-after-write")
                {
                    var writeDefaults = scenario == "rebind-true-after-write";
                    Attempt("Rebind(" + writeDefaults + ")-after-write", () => RebindWithFlag(animator, writeDefaults));
                    Take(result, "after-rebind-after-write", renderer, animator, rendererObject, target);
                }

                var savedController = animator.runtimeAnimatorController;
                result.savedControllerInstanceId = Id(savedController);
                var materialBeforeClear = renderer.sharedMaterial;
                Attempt("clear-controller-after-write", () => animator.runtimeAnimatorController = null);
                Take(result, "after-controller-clear", renderer, animator, rendererObject, target);
                result.controllerClearedIdentityObserved = animator.runtimeAnimatorController == null;
                result.firstClearChangedMaterial = renderer.sharedMaterial != materialBeforeClear;
                var materialAfterClear = renderer.sharedMaterial;
                Attempt("restore-controller-after-write", () => animator.runtimeAnimatorController = savedController);
                Take(result, "after-controller-restore", renderer, animator, rendererObject, target);
                result.savedControllerRestoredIdentityObserved = animator.runtimeAnimatorController == savedController;
                result.firstRestoreChangedMaterial = renderer.sharedMaterial != materialAfterClear;

                if (scenario == "two-clear-cycle")
                {
                    var materialBeforeSecondClear = renderer.sharedMaterial;
                    Attempt("second-clear-controller", () => animator.runtimeAnimatorController = null);
                    Take(result, "after-second-controller-clear", renderer, animator, rendererObject, target);
                    result.secondControllerClearedIdentityObserved = animator.runtimeAnimatorController == null;
                    result.secondClearChangedMaterial = renderer.sharedMaterial != materialBeforeSecondClear;
                    Attempt("second-restore-controller", () => animator.runtimeAnimatorController = savedController);
                    Take(result, "after-second-controller-restore", renderer, animator, rendererObject, target);
                    result.secondControllerRestoredIdentityObserved = animator.runtimeAnimatorController == savedController;
                    result.secondRestoreChangedMaterial = renderer.sharedMaterial != materialBeforeSecondClear;
                }
            }

            result.errorCount = Errors.Count;
            result.errors.AddRange(Errors);
            if (result.errorCount > 0)
                result.status = "error";
            else if (!result.externalWriteObservedImmediately || !result.controllerClearedIdentityObserved || !result.savedControllerRestoredIdentityObserved ||
                (scenario == "two-clear-cycle" && (!result.secondControllerClearedIdentityObserved || !result.secondControllerRestoredIdentityObserved)))
                result.status = "assertion-failed";
            else if (result.requiresAnimatedPrecondition && !result.animatedMaterialObservedBeforeExternalWrite)
            {
                result.status = "inconclusive";
                result.inconclusiveReason = "Animated material was not observed before the external-write operation";
            }
            else
                result.status = "observed";

            return result;
        }
        finally
        {
            try
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
            catch (Exception e)
            {
                RecordCleanupError(result, "Could not destroy generated GameObject", e);
            }
            try
            {
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
            }
            catch (Exception e)
            {
                RecordCleanupError(result, "Could not destroy generated mesh", e);
            }
            try
            {
                if (AssetDatabase.IsValidFolder(folder) && !AssetDatabase.DeleteAsset(folder))
                    RecordCleanupError(result, "Could not remove generated asset folder " + folder, null);
            }
            catch (Exception e)
            {
                RecordCleanupError(result, "Could not remove generated asset folder " + folder, e);
            }
        }
    }

    private static void RecordCleanupError(CaseResult result, string message, Exception exception)
    {
        var error = exception == null ? message : message + ": " + exception;
        result.errors.Add(error);
        result.errorCount++;
        result.status = "error";
    }

    private static Renderer AddRenderer(GameObject go, string kind, out Mesh mesh)
    {
        mesh = new Mesh { name = "GeneratedExternalWriteMesh" };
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
            var particleRenderer = go.GetComponent<ParticleSystemRenderer>();
            particleRenderer.mesh = mesh;
            return particleRenderer;
        }
        var skinnedRenderer = go.AddComponent<SkinnedMeshRenderer>();
        skinnedRenderer.sharedMesh = mesh;
        return skinnedRenderer;
    }

    private static Material MakeMaterial(string name, string path, float gloss)
    {
        var shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
        if (shader == null) throw new InvalidOperationException("No built-in Standard or Sprites/Default shader was found");
        var material = new Material(shader) { name = name };
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", gloss);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static void CreateController(string folder, Transform target, Material original, Material animated, bool writeDefaultsOff, bool includeMaterialCurve)
    {
        var clip = new AnimationClip { name = "ExternalWriteAnimation" };
        var path = AnimationUtility.CalculateTransformPath(target, target.root);
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition.x"),
            AnimationCurve.Linear(0, 1, 1, 5));
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(ReproFloatTarget), "value"),
            AnimationCurve.Linear(0, 0.13f, 1, 0.91f));
        if (includeMaterialCurve)
        {
            var materialBinding = EditorCurveBinding.PPtrCurve(path, typeof(Renderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, materialBinding, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = original },
                new ObjectReferenceKeyframe { time = 1f, value = animated }
            });
        }
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = false;
        settings.startTime = 0f;
        settings.stopTime = 1f;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AssetDatabase.CreateAsset(clip, folder + "/Animation.anim");
        var controller = AnimatorController.CreateAnimatorControllerAtPath(folder + "/Controller.controller");
        var state = controller.layers[0].stateMachine.AddState("ExternalWriteState");
        state.motion = clip;
        state.writeDefaultValues = !writeDefaultsOff;
        controller.layers[0].stateMachine.defaultState = state;
        AssetDatabase.SaveAssets();
    }

    private static void EvaluateAtAnimatedKey(Animator animator)
    {
        animator.Play(Animator.StringToHash("Base Layer.ExternalWriteState"), 0, 0f);
        animator.Update(0f);
        animator.Update(1f);
    }

    private static void WriteExternalState(Renderer renderer, ReproFloatTarget target, GameObject rendererObject, Material replacement)
    {
        renderer.sharedMaterials = new[] { replacement };
        target.value = ExternalFloat;
        rendererObject.transform.localPosition = ExternalPosition;
        rendererObject.transform.localScale = ExternalScale;
    }

    private static bool ExternalStateMatches(Renderer renderer, ReproFloatTarget target, GameObject rendererObject, Material replacement)
    {
        return renderer.sharedMaterial == replacement && Mathf.Approximately(target.value, ExternalFloat) &&
            rendererObject.transform.localPosition == ExternalPosition && rendererObject.transform.localScale == ExternalScale;
    }

    private static void Take(CaseResult result, string step, Renderer renderer, Animator animator, GameObject rendererObject, ReproFloatTarget target)
    {
        var material = renderer.sharedMaterial;
        var controller = animator.runtimeAnimatorController;
        result.snapshots.Add(new Snapshot
        {
            step = step,
            rendererType = renderer.GetType().Name,
            materialInstanceId = Id(material),
            materialName = material == null ? "<null>" : material.name,
            probeFloat = target.value,
            localPosition = rendererObject.transform.localPosition,
            localScale = rendererObject.transform.localScale,
            animatorInitialized = animator.isInitialized,
            animatorEnabled = animator.enabled,
            rendererEnabled = renderer.enabled,
            active = rendererObject.activeInHierarchy,
            controllerInstanceId = Id(controller),
            controllerName = controller == null ? "<null>" : controller.name,
            errors = Errors.ToArray()
        });
    }

    private static void RebindWithFlag(Animator animator, bool writeDefaultValues)
    {
        var method = typeof(Animator).GetMethod("Rebind", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, new[] { typeof(bool) }, null);
        if (method == null) throw new MissingMethodException("Animator.Rebind(bool) was not found");
        method.Invoke(animator, new object[] { writeDefaultValues });
    }

    private static int Id(UnityEngine.Object value)
    {
        return value == null ? 0 : value.GetInstanceID();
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
