using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace DeadDrop.EditorTools
{
    /// The Veil Scholar: Veil Academy student in the midnight + silver uniform (tools/art/veil_scholar.py).
    /// Body, face, hair: Quaternius Universal Base Characters (CC0). Animations: Quaternius Universal
    /// Animation Library (CC0), retargeted in Blender. Uniform, crest and wand: original.
    public static class ScholarAssets
    {
        const string Directory = "Assets/DeadDrop/Data/Scholar/";
        const string ModelPath = Directory + "Veil Scholar.fbx";
        const string ControllerPath = Directory + "Veil Scholar.controller";
        const string MaskPath = Directory + "Veil Scholar Upper Body.mask";
        static readonly string[] Looping = { "Idle_Neutral", "Walk", "Run", "Cast_Idle" };

        public static (GameObject model, RuntimeAnimatorController controller) Load()
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(ModelPath);
            if (importer == null) throw new InvalidOperationException("Veil Scholar model is missing: run tools/art/veil_scholar.py.");

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
            {
                importer.animationType = ModelImporterAnimationType.Generic;
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                var clips = importer.defaultClipAnimations;
                foreach (var clip in clips)
                {
                    clip.name = clip.takeName.Split('|').Last();
                    bool loop = Looping.Contains(clip.name);
                    clip.loopTime = loop;
                    clip.loopPose = loop;
                    clip.lockRootHeightY = true;
                    clip.lockRootPositionXZ = true;
                    clip.lockRootRotation = true;
                }
                importer.clipAnimations = clips;
                RemapMaterials(importer);
                importer.SaveAndReimport();

                var imported = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<AnimationClip>()
                    .Where(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                    .ToDictionary(clip => clip.name.Split('|').Last());
                controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
                controller.AddParameter("StrideRate", AnimatorControllerParameterType.Float);
                controller.AddParameter("CastSpeed", AnimatorControllerParameterType.Float);
                controller.AddParameter("Cast", AnimatorControllerParameterType.Trigger);
                var machine = controller.layers[0].stateMachine;
                var idle = AddState(machine, imported, "Idle_Neutral", new Vector3(280, 30), false);
                machine.defaultState = idle;
                AddState(machine, imported, "Walk", new Vector3(280, 95), true);
                AddState(machine, imported, "Run", new Vector3(280, 160), true);

                // Upper-body cast layer: cast while walking or sprinting.
                var castLayer = new AnimatorControllerLayer
                {
                    name = "Cast",
                    defaultWeight = 1,
                    avatarMask = UpperBodyMask(),
                    stateMachine = new AnimatorStateMachine { name = "Cast" },
                };
                AssetDatabase.AddObjectToAsset(castLayer.stateMachine, controller);
                controller.AddLayer(castLayer);
                var empty = castLayer.stateMachine.AddState("Empty", new Vector3(280, 30));
                castLayer.stateMachine.defaultState = empty;
                var cast = castLayer.stateMachine.AddState("Cast", new Vector3(280, 110));
                cast.motion = imported["Cast"];
                cast.speedParameter = "CastSpeed";
                cast.speedParameterActive = true;
                var enter = castLayer.stateMachine.AddAnyStateTransition(cast);
                enter.AddCondition(AnimatorConditionMode.If, 0, "Cast");
                enter.duration = .05f;
                enter.canTransitionToSelf = true;
                var exit = cast.AddTransition(empty);
                exit.hasExitTime = true;
                exit.exitTime = .85f;
                exit.duration = .15f;
                AssetDatabase.SaveAssets();
            }
            return (AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), controller);
        }

        static AnimatorState AddState(AnimatorStateMachine machine, Dictionary<string, AnimationClip> clips, string name,
            Vector3 position, bool stride)
        {
            var state = machine.AddState(name, position);
            state.motion = clips[name];
            state.speedParameter = "StrideRate";
            state.speedParameterActive = stride;
            return state;
        }

        /// Spine, arms, neck and head (by bone name) for a Generic rig.
        static AvatarMask UpperBodyMask()
        {
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
            if (mask != null) return mask;
            mask = new AvatarMask();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            mask.AddTransformPath(model.transform, true);
            string[] upper = { "spine_02", "spine_03", "clavicle", "upperarm", "lowerarm", "hand", "thumb", "index",
                               "middle", "ring", "pinky", "neck_01", "Head" };
            for (int i = 0; i < mask.transformCount; i++)
            {
                string leaf = mask.GetTransformPath(i).Split('/').Last();
                mask.SetTransformActive(i, upper.Any(u => leaf.StartsWith(u, StringComparison.Ordinal)));
            }
            AssetDatabase.CreateAsset(mask, MaskPath);
            return mask;
        }

        static void RemapMaterials(ModelImporter importer)
        {
            string tex = Directory + "Textures/";
            Fabric(importer, "Midnight Twill", new Color32(14, 16, 30, 255), .18f, 0, doubleSided: true);
            Fabric(importer, "Silver Lining", new Color32(150, 158, 176, 255), .62f, .75f, doubleSided: true);
            Fabric(importer, "Charcoal Knit", new Color32(38, 40, 46, 255), .1f, 0);
            Fabric(importer, "White Cotton", new Color32(226, 228, 230, 255), .28f, 0, doubleSided: true);
            Fabric(importer, "Grey Flannel", new Color32(32, 33, 40, 255), .14f, 0);
            Fabric(importer, "Black Leather", new Color32(12, 11, 14, 255), .62f, 0);
            Fabric(importer, "Tie Midnight", new Color32(18, 30, 78, 255), .4f, 0, doubleSided: true);
            Fabric(importer, "Tie Silver", new Color32(160, 166, 182, 255), .55f, .5f, doubleSided: true);
            Fabric(importer, "Wand Wood", new Color32(44, 27, 18, 255), .45f, 0);
            Fabric(importer, "Ward Light", new Color32(205, 225, 255, 255), .7f, 0, doubleSided: true, emissive: true);
            Textured(importer, "Scholar Skin", tex + "T_Superhero_Male_Ligh.png", tex + "T_Superhero_Male_Normal.png", Color.white, .35f, false);
            Textured(importer, "Scholar Eyes", tex + "T_Eye_Brown.png", tex + "T_Eye_Normal.png", Color.white, .8f, false);
            Textured(importer, "Scholar Hair", tex + "T_Hair_1_BaseColor.png", tex + "T_Hair_1_Normal.png", new Color32(70, 44, 28, 255), .3f, false);
            Textured(importer, "Scholar Brows", tex + "T_Hair_1_BaseColor.png", tex + "T_Hair_1_Normal.png", new Color32(60, 38, 25, 255), .2f, false);
        }

        static Material Create(string name)
        {
            string path = Directory + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static void Fabric(ModelImporter importer, string name, Color color, float smoothness, float metal,
            bool doubleSided = false, bool emissive = false)
        {
            var material = Create(name);
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            material.SetFloat("_Metallic", metal);
            if (doubleSided) material.SetFloat("_Cull", 0);
            if (emissive)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * 2.2f);
            }
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), material);
        }

        static void Textured(ModelImporter importer, string name, string albedo, string normal, Color tint, float smoothness,
            bool alphaClip)
        {
            var material = Create(name);
            foreach (var path in new[] { albedo, normal })
            {
                if (AssetImporter.GetAtPath(path) is TextureImporter t && t.maxTextureSize != 1024)
                {
                    t.maxTextureSize = 1024; // mobile budget
                    t.SaveAndReimport();
                }
            }
            var normalImporter = AssetImporter.GetAtPath(normal) as TextureImporter;
            if (normalImporter != null && normalImporter.textureType != TextureImporterType.NormalMap)
            {
                normalImporter.textureType = TextureImporterType.NormalMap;
                normalImporter.SaveAndReimport();
            }
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(albedo));
            material.SetColor("_BaseColor", tint);
            var bump = AssetDatabase.LoadAssetAtPath<Texture2D>(normal);
            if (bump != null)
            {
                material.SetTexture("_BumpMap", bump);
                material.EnableKeyword("_NORMALMAP");
            }
            material.SetFloat("_Smoothness", smoothness);
            if (alphaClip)
            {
                material.SetFloat("_AlphaClip", 1);
                material.SetFloat("_Cutoff", .35f);
                material.EnableKeyword("_ALPHATEST_ON");
                material.SetFloat("_Cull", 0);
            }
            material.enableInstancing = true;
            EditorUtility.SetDirty(material);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), material);
        }
    }
}
