// Dead Drop: reproducible project setup and command-line builds.
// Batch mode:  unity build client --execute-method DeadDrop.EditorTools.DeadDropBuild.BuildAndroidCli -o Builds/Android/DeadDrop.apk
//              unity build client --execute-method DeadDrop.EditorTools.DeadDropBuild.BuildWebGLCli  -o Builds/WebGL
// In a running Editor:  unity command script eval 'DeadDrop.EditorTools.DeadDropBuild.Setup();'
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DeadDrop.EditorTools
{
    public static class DeadDropBuild
    {
        public const string AppId = "gg.deaddrop.app";
        public const string SdkPackage = "com.solana.unity_sdk";
        const string GradleTemplate = "Assets/Plugins/Android/mainTemplate.gradle";

        /// Idempotent: import the SDK wallet sample, enable the custom Gradle template, set player settings.
        [MenuItem("Dead Drop/Setup Project")]
        public static void Setup()
        {
            ImportWalletSample();
            ImportTmpEssentials();
            ConfigurePlayer();
            SetInputSystemOnly();
            EnableCustomGradleTemplate();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[DeadDrop] setup done");
        }

        public static void ImportWalletSample()
        {
            var sample = UnityEditor.PackageManager.UI.Sample.FindByPackage(SdkPackage, null).FirstOrDefault(s => s.displayName.Contains("Wallet"));
            if (string.IsNullOrEmpty(sample.displayName)) { Debug.LogError("[DeadDrop] Solana Wallet sample not found"); return; }
            if (!sample.isImported) sample.Import(UnityEditor.PackageManager.UI.Sample.ImportOptions.OverridePreviousImports);
            Debug.Log($"[DeadDrop] sample imported at {sample.importPath}");
        }

        /// TextMeshPro needs its default font + settings in Assets, or every TMP text is blank.
        public static void ImportTmpEssentials()
        {
            if (AssetDatabase.FindAssets("t:TMP_Settings").Length > 0) return;
            var pkg = Path.GetFullPath("Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage");
            if (!File.Exists(pkg)) { Debug.LogError($"[DeadDrop] TMP essentials not found at {pkg}"); return; }
            AssetDatabase.ImportPackage(pkg, false);
            Debug.Log("[DeadDrop] TMP essential resources imported");
        }

        /// Input System only ("Both" is unsupported on Android and pops a blocking dialog at build time).
        /// The Solana SDK sample scenes use StandaloneInputModule (old Input Manager), so swap each for
        /// InputSystemUIInputModule. (No public API for the setting, so set it on ProjectSettings.)
        public static void SetInputSystemOnly()
        {
            var ps = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset").FirstOrDefault();
            if (ps != null)
            {
                var so = new SerializedObject(ps);
                var p = so.FindProperty("activeInputHandler");
                if (p != null && p.intValue != 1) { p.intValue = 1; so.ApplyModifiedPropertiesWithoutUndo(); Debug.Log("[DeadDrop] active input handling = Input System"); }
            }
            var current = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path;
            foreach (var path in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Samples" }).Select(AssetDatabase.GUIDToAssetPath))
            {
                var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Single);
                var changed = false;
                foreach (var old in UnityEngine.Object.FindObjectsByType<UnityEngine.EventSystems.StandaloneInputModule>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    var go = old.gameObject;
                    UnityEngine.Object.DestroyImmediate(old, true);
                    if (go.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>() == null)
                        go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
                    changed = true;
                }
                if (changed) { UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene); Debug.Log($"[DeadDrop] {path}: UI input -> Input System"); }
            }
            if (!string.IsNullOrEmpty(current)) UnityEditor.SceneManagement.EditorSceneManager.OpenScene(current);
        }

        public static void ConfigurePlayer()
        {
            PlayerSettings.companyName = "Web3Spell Labs";
            PlayerSettings.productName = "Dead Drop";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, AppId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft; // raids are landscape-only (PRD HUD rules)
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.runInBackground = true;
        }

        /// The Solana SDK needs the Custom Main Gradle Template so it can inject AndroidX/Guava fixes.
        public static void EnableCustomGradleTemplate()
        {
            if (File.Exists(GradleTemplate)) return;
            var src = Path.Combine(BuildPipeline.GetPlaybackEngineDirectory(BuildTarget.Android, BuildOptions.None), "Tools", "GradleTemplates", "mainTemplate.gradle");
            Directory.CreateDirectory(Path.GetDirectoryName(GradleTemplate)!);
            File.Copy(src, GradleTemplate);
            Debug.Log($"[DeadDrop] custom main gradle template enabled ({GradleTemplate})");
        }

        static string[] Scenes()
        {
            // Spike 4: the SDK wallet sample scene(s) first. The game scenes take over in Phase 2.
            var sampleScenes = AssetDatabase.FindAssets("t:Scene", new[] { "Assets/Samples" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToArray();
            var own = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            return sampleScenes.Length > 0 ? sampleScenes : own;
        }

        static void Build(BuildTarget target, string output)
        {
            Setup();
            var scenes = Scenes();
            Debug.Log($"[DeadDrop] building {target} -> {output} scenes: {string.Join(", ", scenes)}");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = scenes, locationPathName = output, target = target, options = BuildOptions.None });
            var s = report.summary;
            Debug.Log($"[DeadDrop] build {s.result}: {s.totalSize / (1024 * 1024)} MB, {s.totalErrors} errors, {s.totalTime.TotalSeconds:F0}s");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }

        static string ArgOutput(string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            var i = Array.IndexOf(args, "-buildOutput");
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }

        public const string Spike5Scene = "Assets/DeadDrop/Spikes/Spike5.unity";

        /// Generates the spike 5 scene from code: Web3 (devnet, Mobile Wallet Adapter) + the spike runner.
        public static void CreateSpike5Scene()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            var cam = new GameObject("Main Camera", typeof(Camera));
            cam.tag = "MainCamera";
            cam.GetComponent<Camera>().clearFlags = CameraClearFlags.SolidColor;
            cam.GetComponent<Camera>().backgroundColor = new Color(0.08f, 0.09f, 0.12f);
            var web3 = new GameObject("Web3").AddComponent<Solana.Unity.SDK.Web3>();
            web3.rpcCluster = Solana.Unity.SDK.RpcCluster.DevNet;
            web3.solanaWalletAdapterOptions ??= new Solana.Unity.SDK.SolanaWalletAdapterOptions();
            new GameObject("Spike5").AddComponent<DeadDrop.Spikes.Spike5>();
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, Spike5Scene);
            Debug.Log($"[DeadDrop] {Spike5Scene} created");
        }

        public static void BuildSpike5Cli()
        {
            Setup();
            CreateSpike5Scene();
            var output = ArgOutput("Builds/Android/DeadDrop-spike5.apk");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { Spike5Scene }, locationPathName = output, target = BuildTarget.Android, options = BuildOptions.None });
            Debug.Log($"[DeadDrop] build {report.summary.result}: spike5 -> {output}, {report.summary.totalErrors} errors, {report.summary.totalTime.TotalSeconds:F0}s");
            if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        public static void BuildAndroidCli() => Build(BuildTarget.Android, ArgOutput("Builds/Android/DeadDrop.apk"));
        public static void BuildWebGLCli() => Build(BuildTarget.WebGL, ArgOutput("Builds/WebGL"));
    }
}
