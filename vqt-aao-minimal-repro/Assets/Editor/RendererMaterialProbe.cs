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
        public List<Snapshot> snapshots = new List<Snapshot>();
    }

    public static void Run()
    {
        try
        {
            Directory.CreateDirectory("Results");
            AssetDatabase.DeleteAsset(Root);
            AssetDatabase.CreateFolder("Assets", "Generated");
            Application.logMessageReceived += OnLog;
            var results = new List<Result>();
            foreach (var rendererType in new[] { "MeshRenderer", "ParticleSystemRenderer", "SkinnedMeshRenderer" })
            foreach (var binding in new[] { "none", "no-binding", "assigned", "evaluated", "rebind-true", "rebind-false", "direct-null-restore" })
            foreach (var flags in new[] { "enabled-active-wd-on", "disabled-active-wd-on", "enabled-inactive-wd-on", "enabled-active-wd-off" })
            {
                if (binding == "none" && flags != "enabled-active-wd-on") continue;
                results.Add(RunCase(rendererType, binding, flags));
            }

            var json = JsonUtility.ToJson(new Wrapper { cases = results }, true);
            File.WriteAllText("Results/probe-results.json", json);
            Debug.Log("Renderer material probe finished: " + results.Count + " cases; Results/probe-results.json");
        }
        catch (Exception e)
        {
            File.WriteAllText("Results/probe-failure.txt", e.ToString());
            Debug.LogException(e);
            EditorApplication.Exit(1);
        }
        finally { Application.logMessageReceived -= OnLog; }
    }

    [Serializable]
    private sealed class Wrapper { public List<Result> cases; }

    private static Result RunCase(string rendererType, string binding, string flags)
    {
        Errors.Clear();
        var result = new Result { scenario = rendererType + "/" + binding + "/" + flags };
        var folder = Root + "/" + result.scenario.Replace('/', '_');
        Directory.CreateDirectory(folder);
        AssetDatabase.Refresh();
        var root = new GameObject("Case_" + result.scenario.Replace('/', '_'));
        var rendererObject = new GameObject("Renderer");
        rendererObject.transform.SetParent(root.transform, false);
        var renderer = AddRenderer(rendererObject, rendererType);
        rendererObject.AddComponent<ReproFloatTarget>();
        var original = MakeMaterial("Original", 0.17f, folder + "/Original.mat");
        var animated = MakeMaterial("Animated", 0.43f, folder + "/Animated.mat");
        var replacement = MakeMaterial("Replacement", 0.79f, folder + "/Replacement.mat");
        renderer.sharedMaterial = original;
        rendererObject.transform.localPosition = new Vector3(1, 2, 3);
        rendererObject.transform.localScale = Vector3.one;

        var hasAnimator = binding != "none";
        Animator animator = null;
        if (hasAnimator)
        {
            animator = root.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.enabled = !flags.StartsWith("disabled", StringComparison.Ordinal);
            CreateController(folder, binding == "no-binding" ? null : rendererObject.transform, animated,
                flags.EndsWith("wd-off", StringComparison.Ordinal));
            animator.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(folder + "/Controller.controller");
        }
        if (flags.Contains("inactive")) root.SetActive(false);
        if (flags.StartsWith("disabled", StringComparison.Ordinal)) renderer.enabled = false;

        Take(result, "initial", renderer, animator, rendererObject);
        if (binding == "evaluated" || binding.StartsWith("rebind-", StringComparison.Ordinal) || binding == "direct-null-restore")
        {
            if (root.activeInHierarchy && animator != null) Attempt("Animator.Update(0.5)", () => animator.Update(0.5f));
            Take(result, "after-Animator.Update", renderer, animator, rendererObject);
        }
        if (binding == "rebind-true" || binding == "rebind-false")
        {
            Attempt("Animator.Rebind(" + (binding == "rebind-true") + ")", () => RebindWithFlag(animator, binding == "rebind-true"));
            Take(result, "after-Rebind(" + (binding == "rebind-true" ? "true" : "false") + ")", renderer, animator, rendererObject);
        }
        if (binding == "direct-null-restore")
        {
            Attempt("assign-null-material", () => renderer.sharedMaterials = new Material[] { null });
            Take(result, "after-direct-null", renderer, animator, rendererObject);
            Attempt("restore-replacement-material", () => renderer.sharedMaterials = new[] { replacement });
            Take(result, "after-direct-restore-replacement", renderer, animator, rendererObject);
            if (root.activeInHierarchy) Attempt("Animator.Update(0.25)", () => animator.Update(0.25f));
            Take(result, "after-update-following-restore", renderer, animator, rendererObject);
        }

        UnityEngine.Object.DestroyImmediate(root);
        return result;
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

    private static void CreateController(string folder, Transform target, Material material, bool writeDefaultsOff)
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
            var objectBinding = EditorCurveBinding.PPtrCurve(path, typeof(Renderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, objectBinding, new[]
            {
                new ObjectReferenceKeyframe { time = 0f, value = material },
                new ObjectReferenceKeyframe { time = 1f, value = material }
            });
        }
        AssetDatabase.CreateAsset(clip, clipPath);
        var controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        var state = controller.layers[0].stateMachine.AddState("GeneratedState");
        state.motion = clip;
        state.writeDefaultValues = !writeDefaultsOff;
        controller.layers[0].stateMachine.defaultState = state;
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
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
