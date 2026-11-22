using DeadDrop.Gameplay;
using Solana.Unity.SDK;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DeadDrop.EditorTools
{
    public static class WarehouseScene
    {
        public const string Path = "Assets/DeadDrop/Data/Warehouse.unity";
        const string Data = "Assets/DeadDrop/Data/";

        [MenuItem("Dead Drop/Generate Moonroot Grove")]
        public static void Generate()
        {
            var previous = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            try
            {
                BuildScene();
                if (!EditorSceneManager.SaveScene(scene, Path))
                    throw new System.InvalidOperationException("Unity could not save the Warehouse scene.");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            }
            AssetDatabase.SaveAssets();
        }

        static void BuildScene()
        {
            var map = new GameObject("Raid terrain").AddComponent<WarehouseMap>();
            var signal = MaterialAsset("Warehouse Signal", true);
            map.Configure(AssetDatabase.LoadAssetAtPath<TextAsset>(Data + "warehouse.json"),
                MaterialAsset("Warehouse Surface", false), signal, ForestMaterial("Moonroot Atmosphere", "MoonrootMist"),
                ForestTexture("forest-floor.jpg"), ForestTexture("oak-bark.jpg"), ForestTexture("oak-normal.jpg", normal: true));

            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.backgroundColor = new Color32(46, 69, 80, 255);
            RenderSettings.skybox = ForestMaterial("Moonroot Sky", "MoonrootSky");
            camera.nearClipPlane = .06f;
            camera.farClipPlane = 125;
            camera.gameObject.AddComponent<AudioListener>();
            camera.gameObject.AddComponent<CinemachineBrain>();
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

            var pivot = new GameObject("Shoulder pivot").transform;
            var rig = new GameObject("Third-person camera").AddComponent<CinemachineCamera>();
            rig.Follow = pivot;
            rig.Lens.FieldOfView = 59;
            var shoulder = rig.gameObject.AddComponent<CinemachineThirdPersonFollow>();
            shoulder.ShoulderOffset = new Vector3(.56f, .24f, 0);
            shoulder.VerticalArmLength = .32f;
            shoulder.CameraSide = 1;
            shoulder.CameraDistance = 3.35f;
            shoulder.Damping = new Vector3(.09f, .12f, .1f);
            shoulder.AvoidObstacles = new CinemachineThirdPersonFollow.ObstacleSettings
            {
                Enabled = true,
                CollisionFilter = 1,
                CameraRadius = .15f,
                DampingIntoCollision = .05f,
                DampingFromCollision = .2f,
            };

            var sun = new GameObject("Canopy moonlight").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color32(185, 214, 255, 255);
            sun.intensity = 1.38f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = .73f;
            sun.transform.rotation = Quaternion.Euler(36, -58, 0);
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color32(149, 187, 192, 255);
            RenderSettings.ambientEquatorColor = new Color32(98, 119, 130, 255);
            RenderSettings.ambientGroundColor = new Color32(72, 87, 71, 255);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = camera.backgroundColor;
            RenderSettings.fogDensity = .035f;

            var volume = new GameObject("Moonroot color grade").AddComponent<Volume>();
            volume.isGlobal = true;
            const string profilePath = Data + "Forest/Moonroot Grade.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, profilePath);
                var tone = profile.Add<Tonemapping>();
                tone.mode.Override(TonemappingMode.Neutral);
                AssetDatabase.AddObjectToAsset(tone, profile);
                var colors = profile.Add<ColorAdjustments>();
                colors.contrast.Override(9);
                colors.saturation.Override(5);
                colors.postExposure.Override(.14f);
                AssetDatabase.AddObjectToAsset(colors, profile);
                var bloom = profile.Add<Bloom>();
                bloom.threshold.Override(1.03f);
                bloom.intensity.Override(.35f);
                bloom.scatter.Override(.68f);
                AssetDatabase.AddObjectToAsset(bloom, profile);
                var vignette = profile.Add<Vignette>();
                vignette.intensity.Override(.24f);
                vignette.smoothness.Override(.61f);
                AssetDatabase.AddObjectToAsset(vignette, profile);
                EditorUtility.SetDirty(profile);
            }
            volume.sharedProfile = profile;

            var web3 = new GameObject("Devnet wallet").AddComponent<Web3>();
            web3.rpcCluster = RpcCluster.DevNet;
            web3.autoConnectOnStartup = false;
            web3.solanaWalletAdapterOptions ??= new SolanaWalletAdapterOptions();

            var client = new GameObject("Raid client").AddComponent<RaidClient>();
            var operatorAssets = OperatorAssets.Load();
            // [0..3] synthesized cast sounds; [4..7] optional spoken incantations (ElevenLabs clips you drop in
            // Data/Spells/Voice as Torpora / MortisVerbum / LuxHasta / CustosLucis .mp3|.wav|.ogg).
            var effects = System.Array.ConvertAll(new[] { "Spark", "Scatter", "Beam", "Ward" },
                name => AssetDatabase.LoadAssetAtPath<AudioClip>(Data + "Spells/" + name + ".wav"));
            var voices = System.Array.ConvertAll(new[] { "Torpora", "MortisVerbum", "LuxHasta", "CustosLucis" }, Voice);
            var sounds = new AudioClip[effects.Length + voices.Length];
            effects.CopyTo(sounds, 0);
            voices.CopyTo(sounds, effects.Length);
            client.Configure(map, pivot, rig, operatorAssets.model, operatorAssets.controller, signal, sounds);
        }

        static AudioClip Voice(string name)
        {
            foreach (var ext in new[] { ".mp3", ".wav", ".ogg" })
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(Data + "Spells/Voice/" + name + ext);
                if (clip != null) return clip;
            }
            return null;
        }

        static Texture2D ForestTexture(string name, bool normal = false)
        {
            string path = Data + "Forest/" + name;
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new System.InvalidOperationException("Missing forest texture " + path);
            var type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (importer.textureType != type || importer.maxTextureSize != 1024 || importer.anisoLevel != 4)
            {
                importer.textureType = type;
                importer.maxTextureSize = 1024;
                importer.anisoLevel = 4;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Material ForestMaterial(string name, string shader)
        {
            string path = Data + "Forest/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(AssetDatabase.LoadAssetAtPath<Shader>(Data + "Forest/" + shader + ".shader"));
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static Material MaterialAsset(string name, bool emissive)
        {
            var path = Data + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            if (emissive) material.EnableKeyword("_EMISSION");
            material.enableInstancing = true;
            AssetDatabase.CreateAsset(material, path);
            return material;
        }
    }
}
