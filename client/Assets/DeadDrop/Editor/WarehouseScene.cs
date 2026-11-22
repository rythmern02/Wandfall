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

        [MenuItem("Dead Drop/Generate Warehouse")]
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
            var map = new GameObject("Warehouse").AddComponent<WarehouseMap>();
            var signal = MaterialAsset("Warehouse Signal", true);
            map.Configure(AssetDatabase.LoadAssetAtPath<TextAsset>(Data + "warehouse.json"),
                MaterialAsset("Warehouse Surface", false), signal,
                AssetDatabase.LoadAssetAtPath<Texture2D>(Data + "Textures/concrete_floor_worn_001_diff_1k.jpg"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(Data + "Textures/concrete_diff_1k.jpg"));

            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(97, 104, 142, 255);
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

            var sun = new GameObject("Afternoon sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color32(255, 206, 150, 255);
            sun.intensity = 2.18f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = .8f;
            sun.transform.rotation = Quaternion.Euler(34, -128, 0);
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color32(161, 177, 221, 255);
            RenderSettings.ambientEquatorColor = new Color32(122, 127, 165, 255);
            RenderSettings.ambientGroundColor = new Color32(92, 79, 65, 255);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = camera.backgroundColor;
            RenderSettings.fogDensity = .017f;

            var volume = new GameObject("Warehouse grade").AddComponent<Volume>();
            volume.isGlobal = true;
            const string profilePath = Data + "Warehouse Grade.asset";
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, profilePath);
                var tone = profile.Add<Tonemapping>();
                tone.mode.Override(TonemappingMode.Neutral);
                AssetDatabase.AddObjectToAsset(tone, profile);
                var colors = profile.Add<ColorAdjustments>();
                colors.contrast.Override(7);
                colors.saturation.Override(-6);
                AssetDatabase.AddObjectToAsset(colors, profile);
                EditorUtility.SetDirty(profile);
            }
            volume.sharedProfile = profile;

            var web3 = new GameObject("Devnet wallet").AddComponent<Web3>();
            web3.rpcCluster = RpcCluster.DevNet;
            web3.autoConnectOnStartup = false;
            web3.solanaWalletAdapterOptions ??= new SolanaWalletAdapterOptions();

            var client = new GameObject("Raid client").AddComponent<RaidClient>();
            var operatorAssets = OperatorAssets.Load();
            client.Configure(map, pivot, rig, operatorAssets.model, operatorAssets.controller, signal);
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
