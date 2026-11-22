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
            ConfigurePlayer();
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

        public static void BuildAndroidCli() => Build(BuildTarget.Android, ArgOutput("Builds/Android/DeadDrop.apk"));
        public static void BuildWebGLCli() => Build(BuildTarget.WebGL, ArgOutput("Builds/WebGL"));
    }
}
