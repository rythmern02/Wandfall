using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace DeadDrop.EditorTools
{
    public static class OperatorAssets
    {
        const string Directory = "Assets/DeadDrop/Data/Operator/";
        const string ModelPath = Directory + "Veil Warden.fbx";
        const string ControllerPath = Directory + "Veil Warden.controller";

        public static (GameObject model, RuntimeAnimatorController controller) Load()
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
            if (importer == null) throw new InvalidOperationException("Warehouse operator model is missing.");

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
            {
                importer.animationType = ModelImporterAnimationType.Generic;
                var clips = importer.defaultClipAnimations;
                foreach (var clip in clips)
                {
                    clip.name = clip.takeName.Split('|').Last();
                    clip.loopTime = true;
                    clip.loopPose = true;
                    clip.lockRootHeightY = true;
                    clip.lockRootPositionXZ = true;
                    clip.lockRootRotation = true;
                }
                importer.clipAnimations = clips;
                AddMaterial(importer, "Midnight Twill", new Color32(40, 52, 91, 255), .22f, 0, doubleSided: true);
                AddMaterial(importer, "Indigo Silk", new Color32(57, 91, 146, 255), .5f, .08f, doubleSided: true);
                AddMaterial(importer, "Aster Gold", new Color32(220, 170, 80, 255), .57f, .45f, doubleSided: true);
                AddMaterial(importer, "Black Leather", new Color32(34, 28, 49, 255), .3f, 0);
                AddMaterial(importer, "Ward Light", new Color32(113, 239, 249, 255), .6f, .13f, doubleSided: true, emissive: true);
                importer.SaveAndReimport();

                var imported = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<AnimationClip>()
                    .Where(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                    .ToDictionary(clip => clip.name);
                controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
                controller.AddParameter("StrideRate", AnimatorControllerParameterType.Float);
                var idle = AddState(controller, imported, "Idle_Neutral", new Vector3(280, 30));
                controller.layers[0].stateMachine.defaultState = idle;
                AddState(controller, imported, "Walk", new Vector3(280, 95));
                AddState(controller, imported, "Run", new Vector3(280, 160));
                AddState(controller, imported, "Run_Back", new Vector3(280, 225));
                AddState(controller, imported, "Run_Left", new Vector3(280, 290));
                AddState(controller, imported, "Run_Right", new Vector3(280, 355));
                AssetDatabase.SaveAssets();
            }

            return (AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), controller);
        }

        static AnimatorState AddState(AnimatorController controller, Dictionary<string, AnimationClip> clips,
            string name, Vector3 graphPosition)
        {
            var state = controller.layers[0].stateMachine.AddState(name, graphPosition);
            state.motion = clips[name];
            state.speedParameter = "StrideRate";
            state.speedParameterActive = name != "Idle_Neutral";
            return state;
        }

        static void AddMaterial(ModelImporter importer, string name, Color color, float smoothness, float metal,
            bool doubleSided = false, bool emissive = false)
        {
            string path = Directory + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                material.SetColor("_BaseColor", color);
                material.SetFloat("_Smoothness", smoothness);
                material.SetFloat("_Metallic", metal);
                if (doubleSided) material.SetFloat("_Cull", 0);
                if (emissive)
                {
                    material.EnableKeyword("_EMISSION");
                    material.SetColor("_EmissionColor", color * 1.7f);
                }
                AssetDatabase.CreateAsset(material, path);
            }
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), material);
        }
    }
}
