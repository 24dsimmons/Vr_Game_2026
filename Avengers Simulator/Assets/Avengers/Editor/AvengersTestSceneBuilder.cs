using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using Object = UnityEngine.Object;

namespace Avengers.Editor
{
    /// <summary>
    /// Menu: Avengers > Build Test Scene.
    /// Copies the MR template's SampleScene (keeping the XR rig, passthrough, hands, AR planes)
    /// to AvengersTestScene and adds a weapon rack, targets, knock-over crates and a scoreboard.
    /// Safe to re-run: it rebuilds the scene and reuses the generated materials/prefab.
    /// </summary>
    public static class AvengersTestSceneBuilder
    {
        const string k_SourceScene = "Assets/Scenes/SampleScene.unity";
        const string k_TestScene = "Assets/Scenes/AvengersTestScene.unity";
        const string k_Root = "Assets/Avengers";
        const string k_MaterialDir = k_Root + "/Materials";
        const string k_PrefabDir = k_Root + "/Prefabs";

        // Layout (metres). XR Origin sits at world origin, player faces +Z.
        static readonly Vector3 k_RackPosition = new Vector3(0f, 0.9f, 0.4f);

        const string k_ShieldRangeScene = "Assets/Scenes/ShieldRange.unity";
        static string SceneName(string path) => Path.GetFileNameWithoutExtension(path);

        [MenuItem("Avengers/Build Test Scene")]
        public static void Build()
        {
            if (!BeginScene(k_TestScene, "the test range", out var scene))
                return;

            var mats = CreateMaterials();
            var bounce = CreateBounceMaterial();
            var projectile = CreateProjectilePrefab(mats);

            var root = new GameObject("Avengers Test Range").transform;
            var placer = root.gameObject.AddComponent<PlaceInFrontOfPlayer>();

            var floorVisual = BuildTrainingFloor(root);
            BuildRack(root, mats);
            BuildShield(root, mats, bounce, k_RackPosition + new Vector3(-0.45f, 0.36f, 0f));
            BuildHammer(root, mats);
            BuildGauntlet(root, mats, projectile);
            BuildTimeEye(root, mats, k_RackPosition + new Vector3(0.9f, 0.13f, 0f));
            BuildWebShooter(root, mats, k_RackPosition + new Vector3(1.4f, 0.08f, 0f));
            BuildGemGauntlet(root, mats, k_RackPosition + new Vector3(1.9f, 0.1f, 0f));
            BuildTargets(root, mats);
            BuildCrates(root, mats, new Vector3(2.7f, 0f, 1.3f));   // right side, clear of the sorcerer
            BuildCrates(root, mats, new Vector3(-2.8f, 0f, 2.6f));  // left side, behind the mentor: more web ammo
            BuildMentor(root, mats);
            BuildSorcerer(root, mats);
            var sanctum = BuildSanctum(root, mats);
            var scoreboard = BuildSigns(root);
            var portal = BuildPortal(root, mats, SceneName(k_ShieldRangeScene), "SHIELD RANGE", new Vector3(-2.6f, 0f, 0.3f));

            var gestures = new GameObject("Repulsor Hand Gestures").AddComponent<RepulsorHandGestures>();
            gestures.transform.SetParent(root, false);
            SetRef(gestures, "m_ProjectilePrefab", projectile);
            SetRef(gestures, "m_GlowMaterial", mats["Glow"]);

            var manager = new GameObject("Avengers Experience Manager").AddComponent<AvengersExperienceManager>();
            manager.transform.SetParent(root, false);
            SetRef(manager, "m_FloorVisual", floorVisual);
            SetRef(manager, "m_HandRepulsors", gestures);
            SetRef(manager, "m_Scoreboard", scoreboard);
            SetRef(manager, "m_RangePlacer", placer);
            SetRef(manager, "m_Sanctum", sanctum);

            RetireTemplateOnboarding(manager);
            ConfigureHandMenu(manager, fullRange: true, portal, "Shield Range");

            FinishScene(scene, k_TestScene, first: true, root);
            Debug.Log($"Avengers test scene built at {k_TestScene} and set as the first scene in Build Settings.");
        }

        /// <summary>
        /// Menu: Avengers > Build Shield Range Scene. A separate scene with just the shield, bouncy
        /// arena walls and targets hidden behind a barrier so you have to bank shots off the walls.
        /// </summary>
        [MenuItem("Avengers/Build Shield Range Scene")]
        public static void BuildShieldRange()
        {
            if (!BeginScene(k_ShieldRangeScene, "the shield range", out var scene))
                return;

            var mats = CreateMaterials();
            var bounce = CreateBounceMaterial();

            var root = new GameObject("Shield Range").transform;
            var placer = root.gameObject.AddComponent<PlaceInFrontOfPlayer>();

            var floorVisual = BuildTrainingFloor(root);
            // Arena and targets ride on the training floor so they sit on the real floor once it's found.
            var arena = BuildShieldArena(floorVisual.transform.parent, mats, bounce);
            BuildShieldPedestal(root, mats);
            BuildShield(root, mats, bounce, new Vector3(0.45f, 1.25f, 0.45f), returnDelay: 3f, maxBounces: 4);
            var scoreboard = BuildShieldRangeSigns(root, arena);
            var portal = BuildPortal(root, mats, SceneName(k_TestScene), "TEST RANGE", new Vector3(-1.9f, 0f, 0.2f));

            var manager = new GameObject("Avengers Experience Manager").AddComponent<AvengersExperienceManager>();
            manager.transform.SetParent(root, false);
            SetRef(manager, "m_FloorVisual", floorVisual);
            SetRef(manager, "m_Scoreboard", scoreboard);
            SetRef(manager, "m_RangePlacer", placer);
            SetBool(manager, "m_StartWithSanctum", false);

            RetireTemplateOnboarding(manager);
            ConfigureHandMenu(manager, fullRange: false, portal, "Test Range");

            FinishScene(scene, k_ShieldRangeScene, first: false, root);
            Debug.Log($"Shield range built at {k_ShieldRangeScene} and added to Build Settings.");
        }

        /// <summary>Confirms, then replaces <paramref name="path"/> with a fresh copy of the template scene and opens it.</summary>
        static bool BeginScene(string path, string description, out UnityEngine.SceneManagement.Scene scene)
        {
            scene = default;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return false;

            if (File.Exists(path) &&
                !EditorUtility.DisplayDialog($"Rebuild {SceneName(path)}?",
                    $"{path} already exists and will be replaced with a fresh copy of SampleScene plus {description}.",
                    "Rebuild", "Cancel"))
                return false;

            EnsureFolder(k_Root);
            EnsureFolder(k_MaterialDir);
            EnsureFolder(k_PrefabDir);

            if (File.Exists(path))
                AssetDatabase.DeleteAsset(path);
            if (!AssetDatabase.CopyAsset(k_SourceScene, path))
            {
                Debug.LogError($"Could not copy {k_SourceScene}. Does it still exist?");
                return false;
            }

            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            EnsureEditorSimulator();
            return true;
        }

        static void FinishScene(UnityEngine.SceneManagement.Scene scene, string path, bool first, Transform root)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AddToBuildSettings(path, first);
            AssetDatabase.SaveAssets();
            Selection.activeTransform = root;
        }

        // ---------- Editor testing ----------

        const string k_SimulatorSettings = "Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset";
        const string k_SimulatorPrefab = "Assets/Samples/XR Interaction Toolkit/3.1.2/XR Device Simulator/XRInteractionSimulator/XR Interaction Simulator.prefab";

        /// <summary>
        /// XRI only auto-spawns its keyboard/mouse simulator in Play mode when the settings point
        /// at a simulator prefab. Fill that in if it's empty so the scene is testable without a headset.
        /// </summary>
        [MenuItem("Avengers/Fix Editor XR Simulator")]
        public static void EnsureEditorSimulator()
        {
            var settings = AssetDatabase.LoadAssetAtPath<ScriptableObject>(k_SimulatorSettings);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(k_SimulatorPrefab);
            if (settings == null || prefab == null)
            {
                Debug.LogWarning("XR Interaction Simulator settings or prefab not found. Reimport the 'XR Device Simulator' sample from the XR Interaction Toolkit package.");
                return;
            }

            var so = new SerializedObject(settings);
            var prop = so.FindProperty("m_SimulatorPrefab");
            if (prop != null && prop.objectReferenceValue == null)
            {
                prop.objectReferenceValue = prefab;
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssets();
                Debug.Log("XR Interaction Simulator prefab assigned; it will appear automatically in Play mode.");
            }
        }

        // ---------- Assets ----------

        static Dictionary<string, Material> CreateMaterials()
        {
            return new Dictionary<string, Material>
            {
                ["Red"] = Mat("Red", new Color(0.70f, 0.08f, 0.10f), 0.3f, 0.6f),
                ["White"] = Mat("White", new Color(0.92f, 0.92f, 0.92f), 0.3f, 0.6f),
                ["Blue"] = Mat("Blue", new Color(0.08f, 0.18f, 0.55f), 0.3f, 0.6f),
                ["Steel"] = Mat("Steel", new Color(0.65f, 0.67f, 0.70f), 0.9f, 0.75f),
                ["DarkMetal"] = Mat("DarkMetal", new Color(0.12f, 0.13f, 0.15f), 0.8f, 0.6f),
                ["Gold"] = Mat("Gold", new Color(0.85f, 0.65f, 0.20f), 1f, 0.7f),
                ["Leather"] = Mat("Leather", new Color(0.32f, 0.20f, 0.12f), 0f, 0.3f),
                ["Wood"] = Mat("Wood", new Color(0.55f, 0.40f, 0.22f), 0f, 0.2f),
                ["Drone"] = Mat("Drone", new Color(0.9f, 0.35f, 0.1f), 0.4f, 0.6f, new Color(0.9f, 0.3f, 0.05f) * 1.5f),
                ["Glow"] = Mat("Glow", new Color(0.55f, 0.9f, 1f), unlit: true),
                // Mentor character
                ["Skin"] = Mat("Skin", new Color(0.85f, 0.66f, 0.52f), 0f, 0.35f),
                ["Suit"] = Mat("Suit", new Color(0.10f, 0.11f, 0.15f), 0.1f, 0.45f),
                ["Shirt"] = Mat("Shirt", new Color(0.24f, 0.25f, 0.29f), 0f, 0.3f),
                ["Hair"] = Mat("Hair", new Color(0.16f, 0.11f, 0.08f), 0f, 0.25f),
                ["Lens"] = Mat("Lens", new Color(0.45f, 0.12f, 0.08f), 0.5f, 0.92f),
                ["Shoe"] = Mat("Shoe", new Color(0.05f, 0.05f, 0.05f), 0.2f, 0.7f),
                // Sanctum
                ["WoodDark"] = Mat("WoodDark", new Color(0.17f, 0.09f, 0.05f), 0f, 0.45f),
                ["WoodMid"] = Mat("WoodMid", new Color(0.36f, 0.20f, 0.10f), 0f, 0.35f),
                ["WoodSeam"] = Mat("WoodSeam", new Color(0.08f, 0.04f, 0.02f), 0f, 0.2f),
                ["Burgundy"] = Mat("Burgundy", new Color(0.33f, 0.06f, 0.07f), 0f, 0.25f),
                ["Rug"] = Mat("Rug", new Color(0.42f, 0.05f, 0.06f), 0f, 0.1f),
                ["BookGreen"] = Mat("BookGreen", new Color(0.10f, 0.28f, 0.14f), 0f, 0.3f),
                ["WindowGlow"] = Mat("WindowGlow", new Color(0.78f, 0.88f, 1f), unlit: true),
                ["MysticGlow"] = Mat("MysticGlow", new Color(1f, 0.55f, 0.12f), unlit: true),
                ["CandleGlow"] = Mat("CandleGlow", new Color(1f, 0.82f, 0.5f), unlit: true),
                ["RelicGlow"] = Mat("RelicGlow", new Color(0.3f, 1f, 0.5f), unlit: true),
                // Sorcerer character
                ["Tunic"] = Mat("Tunic", new Color(0.07f, 0.11f, 0.28f), 0f, 0.35f),
                ["Cloak"] = Mat("Cloak", new Color(0.62f, 0.05f, 0.06f), 0f, 0.3f),
                ["GreyHair"] = Mat("GreyHair", new Color(0.62f, 0.62f, 0.62f), 0f, 0.25f),
                ["Lightning"] = Mat("Lightning", new Color(0.8f, 0.9f, 1f), unlit: true),
                ["Web"] = Mat("Web", new Color(0.93f, 0.95f, 0.97f), unlit: true),
                // Gem gauntlet
                ["GemPurple"] = Mat("GemPurple", new Color(0.62f, 0.2f, 1f), unlit: true),
                ["GemBlue"] = Mat("GemBlue", new Color(0.2f, 0.5f, 1f), unlit: true),
                ["GemRed"] = Mat("GemRed", new Color(1f, 0.12f, 0.15f), unlit: true),
                ["GemOrange"] = Mat("GemOrange", new Color(1f, 0.55f, 0.1f), unlit: true),
                ["GemGreen"] = Mat("GemGreen", new Color(0.2f, 1f, 0.35f), unlit: true),
                ["GemYellow"] = Mat("GemYellow", new Color(1f, 0.9f, 0.2f), unlit: true),
                ["BeamPurple"] = Mat("BeamPurple", new Color(0.65f, 0.25f, 1f), unlit: true),
                ["BeamCore"] = Mat("BeamCore", new Color(0.95f, 0.85f, 1f), unlit: true),
                // Portals
                ["PortalVeil"] = Mat("PortalVeil", new Color(0.16f, 0.06f, 0.02f), unlit: true),
            };
        }

        static Material Mat(string name, Color color, float metallic = 0f, float smoothness = 0.5f, Color? emission = null, bool unlit = false)
        {
            var path = $"{k_MaterialDir}/{name}.mat";
            var shader = Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null)
            {
                mat.shader = shader;
            }

            mat.SetColor("_BaseColor", color);
            if (!unlit)
            {
                mat.SetFloat("_Metallic", metallic);
                mat.SetFloat("_Smoothness", smoothness);
            }
            if (emission.HasValue)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission.Value);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static PhysicMaterial CreateBounceMaterial()
        {
            var path = $"{k_MaterialDir}/ShieldBounce.physicMaterial";
            var pm = AssetDatabase.LoadAssetAtPath<PhysicMaterial>(path);
            if (pm == null)
            {
                pm = new PhysicMaterial("ShieldBounce");
                AssetDatabase.CreateAsset(pm, path);
            }
            pm.bounciness = 0.9f;
            pm.bounceCombine = PhysicMaterialCombine.Maximum;
            pm.dynamicFriction = 0.05f;
            pm.staticFriction = 0.05f;
            pm.frictionCombine = PhysicMaterialCombine.Minimum;
            EditorUtility.SetDirty(pm);
            return pm;
        }

        static Projectile CreateProjectilePrefab(Dictionary<string, Material> mats)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "RepulsorBolt";
            go.transform.localScale = Vector3.one * 0.05f;
            go.GetComponent<Renderer>().sharedMaterial = mats["Glow"];
            go.AddComponent<Rigidbody>().useGravity = false;
            go.AddComponent<Projectile>();

            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.15f;
            trail.widthMultiplier = 0.04f;
            trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            trail.sharedMaterial = mats["Glow"];
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{k_PrefabDir}/RepulsorBolt.prefab");
            Object.DestroyImmediate(go);
            return prefab.GetComponent<Projectile>();
        }

        // ---------- Scene content ----------

        /// <summary>
        /// Physical floor + holographic grid. Starts at the tracking-space floor (y = 0) and
        /// FloorAligner snaps it to the real floor once plane detection finds it.
        /// Returns the visual so the hand menu can toggle it.
        /// </summary>
        static GameObject BuildTrainingFloor(Transform root)
        {
            var floor = new GameObject("Training Floor");
            floor.transform.SetParent(root, false);
            floor.AddComponent<FloorAligner>();

            var collider = new GameObject("Floor Collider");
            collider.transform.SetParent(floor.transform, false);
            var box = collider.AddComponent<BoxCollider>();
            box.size = new Vector3(30f, 0.2f, 30f);
            box.center = new Vector3(0f, -0.1f, 0f);

            var grid = GameObject.CreatePrimitive(PrimitiveType.Plane); // 10 x 10 m
            grid.name = "Floor Grid";
            Object.DestroyImmediate(grid.GetComponent<Collider>());
            grid.transform.SetParent(floor.transform, false);
            grid.transform.localPosition = new Vector3(0f, 0.003f, 0f); // just above AR plane visuals
            grid.transform.localScale = Vector3.one * (k_GridMetres / 10f);
            var r = grid.GetComponent<MeshRenderer>();
            r.sharedMaterial = CreateFloorMaterial();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return grid;
        }

        const float k_GridMetres = 8f;

        static Material CreateFloorMaterial()
        {
            var texture = CreateGridTexture();
            var mat = Mat("FloorGrid", Color.white, unlit: true);
            mat.SetTexture("_BaseMap", texture);
            mat.SetFloat("_Surface", 1f); // transparent
            mat.SetFloat("_Blend", 0f);   // alpha
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Bakes an 8 m grid with a glowing "station" ring around the player and a radial fade.</summary>
        static Texture2D CreateGridTexture()
        {
            var dir = k_Root + "/Textures";
            EnsureFolder(dir);
            var path = dir + "/TrainingFloorGrid.png";

            const int size = 1024;
            var pixelsPerMetre = size / k_GridMetres;
            var pixels = new Color32[size * size];
            var tint = new Color(0.45f, 0.85f, 1f);

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var wx = (x + 0.5f) / pixelsPerMetre - k_GridMetres * 0.5f;
                    var wz = (y + 0.5f) / pixelsPerMetre - k_GridMetres * 0.5f;
                    var radius = Mathf.Sqrt(wx * wx + wz * wz);

                    var minor = Line(Mathf.Min(DistToLine(wx, 0.5f), DistToLine(wz, 0.5f)), 0.006f);
                    var major = Line(Mathf.Min(DistToLine(wx, 1f), DistToLine(wz, 1f)), 0.01f);
                    var ring = Line(Mathf.Abs(radius - 1f), 0.015f) + Line(Mathf.Abs(radius - 1.08f), 0.005f) * 0.6f;
                    var fill = radius < 1f ? 0.05f : 0f;
                    var fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2.2f, 3.9f, radius));

                    var alpha = Mathf.Clamp01((minor * 0.25f + major * 0.3f + ring * 0.9f + fill) * fade);
                    pixels[y * size + x] = new Color(tint.r, tint.g, tint.b, alpha);
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);

            if (AssetImporter.GetAtPath(path) is TextureImporter importer)
            {
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.mipmapEnabled = true;
                importer.anisoLevel = 8;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static float DistToLine(float v, float spacing) => Mathf.Abs(v - Mathf.Round(v / spacing) * spacing);
        static float Line(float distance, float halfWidth) => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(halfWidth, halfWidth * 2.5f, distance));

        // ---------- MR template station ----------

        /// <summary>
        /// Switches off the template's tutorial (coaching UI, tap-to-spawn, demo video) and hands its
        /// passthrough/plane references to the experience manager, so the app starts straight in MR.
        /// </summary>
        static void RetireTemplateOnboarding(AvengersExperienceManager manager)
        {
            var hide = new List<Object>();
            var goal = Object.FindFirstObjectByType<GoalManager>(FindObjectsInactive.Include);
            if (goal != null)
            {
                var so = new SerializedObject(goal);
                Object Ref(string name) => so.FindProperty(name)?.objectReferenceValue;

                SetRef(manager, "m_FadeMaterial", Ref("m_FadeMaterial"));
                SetRef(manager, "m_PassthroughToggle", Ref("m_PassthroughToggle"));
                SetRef(manager, "m_PlaneManager", Ref("m_ARPlaneManager"));
                foreach (var name in new[] { "m_CoachingUIParent", "m_VideoPlayer", "m_TapTooltip", "m_LearnButton", "m_LearnModal" })
                    if (Ref(name) is GameObject go)
                        hide.Add(go);

                goal.enabled = false;
                MarkModified(goal);
            }
            else
            {
                Debug.LogWarning("GoalManager not found; wire the Avengers Experience Manager's template references by hand.");
                SetRef(manager, "m_FadeMaterial", Object.FindFirstObjectByType<FadeMaterial>(FindObjectsInactive.Include));
                SetRef(manager, "m_PlaneManager", Object.FindFirstObjectByType<UnityEngine.XR.ARFoundation.ARPlaneManager>(FindObjectsInactive.Include));
            }

            SetRefArray(manager, "m_HideOnStart", hide);

            // Template "tap / touch a surface to spawn a demo object" behaviour.
            var spawnerTypes = new HashSet<string> { "ObjectSpawner", "ARInteractorSpawnTrigger", "ARContactSpawnTrigger" };
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (mb != null && spawnerTypes.Contains(mb.GetType().Name))
                {
                    mb.enabled = false;
                    MarkModified(mb);
                }
            }
        }

        /// <summary>
        /// Rebrands the template's hand menu ("Template Settings") into experience controls.
        /// <paramref name="fullRange"/> adds the Sanctum and Hand Repulsors controls (test range only).
        /// <paramref name="travel"/> adds a "<paramref name="travelLabel"/> / Go" row that uses that portal.
        /// </summary>
        static void ConfigureHandMenu(AvengersExperienceManager manager, bool fullRange, ScenePortal travel, string travelLabel)
        {
            var title = FindText("Template Settings");
            if (title == null)
            {
                Debug.LogWarning("Hand menu panel ('Template Settings') not found; skipping hand menu setup.");
                return;
            }
            SetText(title, "AVENGERS TRAINING");

            // Passthrough -> Sanctum (on = Sanctum background, off = your real room)
            var passthrough = FindListItem("Passthrough");
            if (passthrough != null)
            {
                if (fullRange)
                {
                    RelabelItem(passthrough, "Passthrough", "Sanctum");
                    RewireToggle(passthrough, manager.SetSanctum, true);
                }
                else
                {
                    ClearPersistent(passthrough.GetComponentInChildren<UnityEngine.UI.Toggle>(true)?.onValueChanged);
                    passthrough.gameObject.SetActive(false);
                    MarkModified(passthrough.gameObject);
                }
            }

            // Player Visibility (template demo video) -> Floor Grid
            var floorItem = FindListItem("Player Visibility");
            if (floorItem != null)
            {
                RelabelItem(floorItem, "Player Visibility", "Floor Grid");
                RewireToggle(floorItem, manager.SetFloorVisible, true);

                // Clone it for a Hand Repulsors on/off toggle.
                if (fullRange)
                {
                    var clone = Object.Instantiate(floorItem.gameObject, floorItem.parent);
                    clone.name = "List Item Hand Repulsors";
                    clone.transform.SetSiblingIndex(floorItem.GetSiblingIndex() + 1);
                    RelabelItem(clone.transform, "Floor Grid", "Hand Repulsors");
                    RewireToggle(clone.transform, manager.SetHandRepulsors, true);
                }
            }

            // Assets / Delete All -> Weapons / Recall
            var assets = FindListItem("Assets");
            if (assets != null)
            {
                RelabelItem(assets, "Assets", "Weapons");
                RelabelItem(assets, "Delete All", "Recall");
                RewireButton(assets, manager.RecallAllWeapons);
            }

            // Coaching UI / Relaunch -> Training Range / Reset
            var coaching = FindListItem("Coaching UI");
            if (coaching != null)
            {
                RelabelItem(coaching, "Coaching UI", "Training Range");
                RelabelItem(coaching, "Relaunch", "Re-center");
                RewireButton(coaching, manager.ResetRange);

                // Clone it for a "<other scene> / Go" travel button.
                if (travel != null)
                {
                    var clone = Object.Instantiate(coaching.gameObject, coaching.parent);
                    clone.name = $"List Item {travelLabel}";
                    clone.transform.SetSiblingIndex(coaching.GetSiblingIndex() + 1);
                    RelabelItem(clone.transform, "Training Range", travelLabel);
                    RelabelItem(clone.transform, "Re-center", "Go");
                    RewireButton(clone.transform, travel.Travel);
                }
            }

            // Asset Spawner dropdown spawns template demo objects; not used here.
            var spawner = FindListItem("Asset Spawner");
            if (spawner != null)
            {
                spawner.gameObject.SetActive(false);
                MarkModified(spawner.gameObject);
            }
        }

        static TMP_Text FindText(string text)
        {
            return Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .FirstOrDefault(t => t.text != null && t.text.Trim() == text);
        }

        /// <summary>Finds the "List Item ..." row whose label reads <paramref name="label"/>.</summary>
        static Transform FindListItem(string label)
        {
            var matches = Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(t => t.text != null && t.text.Trim() == label);
            foreach (var text in matches)
                for (var t = text.transform; t != null; t = t.parent)
                    if (t.name.StartsWith("List Item"))
                        return t;
            Debug.LogWarning($"Hand menu item '{label}' not found; skipping it.");
            return null;
        }

        static void RelabelItem(Transform item, string from, string to)
        {
            foreach (var t in item.GetComponentsInChildren<TMP_Text>(true))
                if (t.text != null && t.text.Trim() == from)
                    SetText(t, to);
        }

        static void SetText(TMP_Text t, string value)
        {
            t.text = value;
            MarkModified(t);
        }

        static void RewireToggle(Transform item, UnityEngine.Events.UnityAction<bool> action, bool isOn)
        {
            var toggle = item.GetComponentInChildren<UnityEngine.UI.Toggle>(true);
            if (toggle == null)
            {
                Debug.LogWarning($"No Toggle under '{item.name}'.", item);
                return;
            }
            ClearPersistent(toggle.onValueChanged);
            UnityEditor.Events.UnityEventTools.AddPersistentListener(toggle.onValueChanged, action);
            toggle.SetIsOnWithoutNotify(isOn);
            MarkModified(toggle);
        }

        static void RewireButton(Transform item, UnityEngine.Events.UnityAction action)
        {
            var button = item.GetComponentInChildren<UnityEngine.UI.Button>(true);
            if (button == null)
            {
                Debug.LogWarning($"No Button under '{item.name}'.", item);
                return;
            }
            ClearPersistent(button.onClick);
            UnityEditor.Events.UnityEventTools.AddPersistentListener(button.onClick, action);
            MarkModified(button);
        }

        static void ClearPersistent(UnityEngine.Events.UnityEventBase evt)
        {
            if (evt == null)
                return;
            for (var i = evt.GetPersistentEventCount() - 1; i >= 0; i--)
                UnityEditor.Events.UnityEventTools.RemovePersistentListener(evt, i);
        }

        /// <summary>Marks an edited object dirty and records prefab-instance overrides so the change is saved.</summary>
        static void MarkModified(Object o)
        {
            EditorUtility.SetDirty(o);
            if (PrefabUtility.IsPartOfPrefabInstance(o))
                PrefabUtility.RecordPrefabInstancePropertyModifications(o);
        }

        static void BuildRack(Transform root, Dictionary<string, Material> mats)
        {
            var rack = new GameObject("Weapon Rack").transform;
            rack.SetParent(root, false);
            rack.position = k_RackPosition;

            // Shelf runs from x = -0.7 (shield) to +2.2 (gem gauntlet).
            Prim(PrimitiveType.Cube, "Shelf", rack, new Vector3(0.75f, 0f, 0f), new Vector3(2.9f, 0.04f, 0.35f), mats["DarkMetal"]);
            Prim(PrimitiveType.Cube, "Glow Strip", rack, new Vector3(0.75f, 0f, -0.176f), new Vector3(2.9f, 0.012f, 0.004f), mats["Glow"], keepCollider: false);

            Label(rack, "SHIELD\n<size=65%>Throw it: bounces & returns</size>", new Vector3(-0.45f, -0.06f, -0.18f), 0.22f, 0.4f);
            Label(rack, "HAMMER\n<size=65%>Throw it: flies back to you\nTrigger: lightning strike</size>", new Vector3(0f, -0.06f, -0.18f), 0.22f, 0.4f);
            Label(rack, "REPULSOR\n<size=65%>Hold it, trigger to fire</size>", new Vector3(0.45f, -0.06f, -0.18f), 0.22f, 0.4f);
            Label(rack, "TIME EYE\n<size=65%>Hold with any weapon. Trigger\n(or hold to your eyes): slow time</size>", new Vector3(0.9f, -0.06f, -0.18f), 0.22f, 0.45f);
            Label(rack, "WEB SHOOTER\n<size=65%>Hold trigger: web a crate,\nswing and let go to throw it</size>", new Vector3(1.4f, -0.06f, -0.18f), 0.22f, 0.45f);
            Label(rack, "GEM GAUNTLET\n<size=65%>Hold trigger: purple beam\n(overheats after 4 s)</size>", new Vector3(1.9f, -0.06f, -0.18f), 0.22f, 0.45f);
        }

        static void BuildShield(Transform root, Dictionary<string, Material> mats, PhysicMaterial bounce, Vector3 position,
            float returnDelay = 2f, int maxBounces = 3)
        {
            var shield = new GameObject("Shield");
            shield.transform.SetParent(root, false);
            shield.transform.position = position;

            // Disc faces the player (cylinder axis rotated onto Z). Inner rings are slightly
            // thicker so they show on both faces without z-fighting.
            var faceOn = new Vector3(90f, 0f, 0f);
            var outer = Prim(PrimitiveType.Cylinder, "Outer Ring", shield.transform, Vector3.zero, new Vector3(0.6f, 0.012f, 0.6f), mats["Red"], faceOn, keepCollider: false);
            Prim(PrimitiveType.Cylinder, "Ring 2", shield.transform, Vector3.zero, new Vector3(0.47f, 0.014f, 0.47f), mats["White"], faceOn, keepCollider: false);
            Prim(PrimitiveType.Cylinder, "Ring 3", shield.transform, Vector3.zero, new Vector3(0.35f, 0.016f, 0.35f), mats["Red"], faceOn, keepCollider: false);
            Prim(PrimitiveType.Cylinder, "Center", shield.transform, Vector3.zero, new Vector3(0.23f, 0.018f, 0.23f), mats["Blue"], faceOn, keepCollider: false);
            Prim(PrimitiveType.Cylinder, "Emblem", shield.transform, Vector3.zero, new Vector3(0.08f, 0.02f, 0.08f), mats["White"], faceOn, keepCollider: false);

            var mc = outer.AddComponent<MeshCollider>();
            mc.sharedMesh = outer.GetComponent<MeshFilter>().sharedMesh;
            mc.convex = true;
            mc.sharedMaterial = bounce;

            var weapon = AddWeapon(shield, mass: 2f);
            weapon.useDynamicAttach = true;
            SetBool(weapon, "m_FlyWithoutGravity", true);
            SetFloat(weapon, "m_ThrowSpeedMultiplier", 1.8f);
            SetFloat(weapon, "m_SpinSpeed", 720f);
            SetVector3(weapon, "m_SpinAxis", Vector3.forward);
            SetFloat(weapon, "m_ReturnDelay", returnDelay);
            SetInt(weapon, "m_MaxBounces", maxBounces);
            SetFloat(weapon, "m_ReturnSpeed", 8f);
            SetBool(weapon, "m_SolidReturn", true); // ricochets its way back instead of phasing through walls
        }

        /// <summary>
        /// Original time amulet: round gold plate with radiating rays, an almond green gem behind two
        /// sliding gold lids, and three hidden gyroscope rings that spin up while time is slowed.
        /// Faces the player (-Z) on the rack. Hold it and trigger (or raise it to your eyes) to slow time.
        /// </summary>
        static void BuildTimeEye(Transform root, Dictionary<string, Material> mats, Vector3 position)
        {
            var eye = new GameObject("Time Eye");
            eye.transform.SetParent(root, false);
            eye.transform.position = position;
            var t = eye.transform;
            var gold = mats["Gold"];

            Prim(PrimitiveType.Cylinder, "Back Plate", t, Vector3.zero, new Vector3(0.11f, 0.004f, 0.11f), gold, new Vector3(90f, 0f, 0f), keepCollider: false);
            Ring(t, "Frame", 0.058f, 20, 0.012f, 0.014f, gold, -0.004f);
            for (var i = 0; i < 8; i++)
            {
                var deg = i * 45f + 22.5f;
                var a = deg * Mathf.Deg2Rad;
                Prim(PrimitiveType.Cube, "Ray", t, new Vector3(Mathf.Cos(a) * 0.072f, Mathf.Sin(a) * 0.072f, 0f),
                    new Vector3(0.01f, 0.028f, 0.006f), gold, new Vector3(0f, 0f, deg - 90f), keepCollider: false);
            }

            // Gem on the front (-Z) face, covered by two lids that slide apart.
            Prim(PrimitiveType.Sphere, "Gem", t, new Vector3(0f, 0f, -0.008f), new Vector3(0.07f, 0.034f, 0.02f), mats["RelicGlow"], keepCollider: false);
            var upper = Prim(PrimitiveType.Cube, "Upper Lid", t, new Vector3(0f, 0.012f, -0.017f), new Vector3(0.076f, 0.024f, 0.005f), gold, keepCollider: false);
            var lower = Prim(PrimitiveType.Cube, "Lower Lid", t, new Vector3(0f, -0.012f, -0.017f), new Vector3(0.076f, 0.024f, 0.005f), gold, keepCollider: false);

            var loop = Ring(t, "Chain Loop", 0.012f, 8, 0.004f, 0.004f, gold);
            loop.localPosition = new Vector3(0f, 0.086f, 0f);
            loop.localRotation = Quaternion.Euler(0f, 90f, 0f);

            // Gyroscope rings, hidden until time is slowed.
            var rings = new List<Object>();
            var radii = new[] { 0.12f, 0.16f, 0.21f };
            var tilts = new[] { Vector3.zero, new Vector3(60f, 0f, 0f), new Vector3(0f, 60f, 0f) };
            for (var i = 0; i < radii.Length; i++)
            {
                var ring = Ring(t, $"Time Ring {i + 1}", radii[i], 24 + 8 * i, 0.006f, 0.004f, mats["RelicGlow"]);
                ring.localRotation = Quaternion.Euler(tilts[i]);
                rings.Add(ring);
            }

            var box = eye.AddComponent<BoxCollider>();
            box.size = new Vector3(0.16f, 0.19f, 0.04f);

            var weapon = AddWeapon(eye, mass: 0.4f);
            weapon.useDynamicAttach = true;
            SetBool(weapon, "m_ReturnToHand", false); // dropped / thrown: floats back to the rack
            SetFloat(weapon, "m_ThrowSpeedMultiplier", 1f);
            SetFloat(weapon, "m_ReturnDelay", 1.5f);
            SetBool(weapon, "m_HoldAlongsideOthers", true); // hold it in one hand, a weapon in the other

            var timeEye = eye.AddComponent<TimeEye>();
            SetRef(timeEye, "m_UpperLid", upper.transform);
            SetRef(timeEye, "m_LowerLid", lower.transform);
            SetRefArray(timeEye, "m_TimeRings", rings);
        }

        /// <summary>
        /// Wrist-worn web shooter: blue band, red housing on top, steel nozzle pointing forward (+Z).
        /// Grab once to wear it (the band sits on your wrist, just behind your hand).
        /// </summary>
        static void BuildWebShooter(Transform root, Dictionary<string, Material> mats, Vector3 position)
        {
            var shooter = new GameObject("Web Shooter");
            shooter.transform.SetParent(root, false);
            shooter.transform.position = position;
            var t = shooter.transform;

            Prim(PrimitiveType.Cube, "Band", t, Vector3.zero, new Vector3(0.075f, 0.05f, 0.06f), mats["Blue"]); // keeps the grab collider
            Prim(PrimitiveType.Cube, "Housing", t, new Vector3(0f, 0.032f, 0.005f), new Vector3(0.045f, 0.018f, 0.07f), mats["Red"], keepCollider: false);
            Prim(PrimitiveType.Cylinder, "Nozzle", t, new Vector3(0f, 0.032f, 0.048f), new Vector3(0.016f, 0.01f, 0.016f), mats["Steel"], new Vector3(90f, 0f, 0f), keepCollider: false);
            Prim(PrimitiveType.Cube, "Trigger Pad", t, new Vector3(0f, -0.028f, 0.02f), new Vector3(0.02f, 0.008f, 0.02f), mats["DarkMetal"], keepCollider: false);

            var nozzle = new GameObject("Nozzle Tip").transform;
            nozzle.SetParent(t, false);
            nozzle.localPosition = new Vector3(0f, 0.032f, 0.06f);

            // The hand's attach point lands here, so the band ends up ~10 cm behind it, on the wrist.
            var attach = new GameObject("Wrist Attach").transform;
            attach.SetParent(t, false);
            attach.localPosition = new Vector3(0f, 0f, 0.1f);

            var weapon = AddWeapon(shooter, mass: 0.3f);
            weapon.attachTransform = attach;
            weapon.useDynamicAttach = false;
            SetBool(weapon, "m_ReturnToHand", false);
            SetBool(weapon, "m_EquipOnGrab", false); // hold to use; let go and it floats back to the rack
            SetFloat(weapon, "m_ThrowSpeedMultiplier", 1f);
            SetFloat(weapon, "m_ReturnDelay", 3f);

            var web = shooter.AddComponent<WebShooter>();
            SetRef(web, "m_Nozzle", nozzle);
            SetRef(web, "m_WebMaterial", mats["Web"]);
        }

        /// <summary>
        /// Gold gem gauntlet: cuff, back of hand, four slightly curled fingers and a thumb, with a gem on
        /// each knuckle, the thumb and the back of the hand. Fingers point +Z, back of the hand is +Y.
        /// Held with the hand "inside" it; the purple beam fires forward from the knuckles.
        /// </summary>
        static void BuildGemGauntlet(Transform root, Dictionary<string, Material> mats, Vector3 position)
        {
            var glove = new GameObject("Gem Gauntlet");
            glove.transform.SetParent(root, false);
            glove.transform.position = position;
            var t = glove.transform;
            var gold = mats["Gold"];

            GameObject P(PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material mat, Vector3? euler = null) =>
                Prim(type, name, t, pos, scale, mat, euler, keepCollider: false);

            P(PrimitiveType.Cylinder, "Cuff", new Vector3(0f, 0f, -0.09f), new Vector3(0.085f, 0.04f, 0.075f), gold, new Vector3(90f, 0f, 0f));
            P(PrimitiveType.Cylinder, "Cuff Rim", new Vector3(0f, 0f, -0.05f), new Vector3(0.09f, 0.006f, 0.08f), mats["DarkMetal"], new Vector3(90f, 0f, 0f));
            P(PrimitiveType.Cube, "Hand", new Vector3(0f, 0f, 0.005f), new Vector3(0.09f, 0.035f, 0.1f), gold);

            var fingerX = new[] { -0.034f, -0.0115f, 0.0115f, 0.034f };
            var fingerLength = new[] { 0.032f, 0.038f, 0.036f, 0.03f };
            for (var i = 0; i < 4; i++)
                P(PrimitiveType.Capsule, "Finger", new Vector3(fingerX[i], -0.004f, 0.075f + fingerLength[i] * 0.5f),
                    new Vector3(0.021f, fingerLength[i], 0.021f), gold, new Vector3(100f, 0f, 0f));
            P(PrimitiveType.Capsule, "Thumb", new Vector3(-0.058f, -0.008f, 0.03f), new Vector3(0.024f, 0.032f, 0.024f), gold, new Vector3(80f, -40f, 0f));

            // Gems: four knuckles, thumb, and a big one on the back of the hand.
            var gems = new List<Renderer>();
            var knuckleMats = new[] { mats["GemBlue"], mats["GemRed"], mats["GemOrange"], mats["GemGreen"] };
            for (var i = 0; i < 4; i++)
                gems.Add(P(PrimitiveType.Sphere, "Knuckle Gem", new Vector3(fingerX[i], 0.019f, 0.048f), new Vector3(0.016f, 0.01f, 0.016f), knuckleMats[i]).GetComponent<Renderer>());
            gems.Add(P(PrimitiveType.Sphere, "Thumb Gem", new Vector3(-0.066f, 0.004f, 0.034f), new Vector3(0.014f, 0.014f, 0.01f), mats["GemYellow"]).GetComponent<Renderer>());
            gems.Add(P(PrimitiveType.Sphere, "Back Gem", new Vector3(0f, 0.02f, 0.0f), new Vector3(0.03f, 0.012f, 0.026f), mats["GemPurple"]).GetComponent<Renderer>());
            P(PrimitiveType.Cylinder, "Back Gem Setting", new Vector3(0f, 0.0185f, 0f), new Vector3(0.04f, 0.002f, 0.036f), mats["DarkMetal"]);

            var muzzle = new GameObject("Beam Muzzle").transform;
            muzzle.SetParent(t, false);
            muzzle.localPosition = new Vector3(0f, 0.01f, 0.11f); // just past the knuckles

            // Hand sits inside the glove: its attach point is the centre of the hand.
            var attach = new GameObject("Hand Attach").transform;
            attach.SetParent(t, false);

            var box = glove.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0f, 0f);
            box.size = new Vector3(0.11f, 0.06f, 0.25f);

            var weapon = AddWeapon(glove, mass: 0.8f);
            weapon.attachTransform = attach;
            weapon.useDynamicAttach = false;
            SetBool(weapon, "m_ReturnToHand", false); // let go and it floats back to the rack
            SetFloat(weapon, "m_ThrowSpeedMultiplier", 1f);
            SetFloat(weapon, "m_ReturnDelay", 2f);

            var gauntlet = glove.AddComponent<GemGauntlet>();
            SetRef(gauntlet, "m_Muzzle", muzzle);
            SetRef(gauntlet, "m_BeamMaterial", mats["BeamPurple"]);
            SetRef(gauntlet, "m_CoreMaterial", mats["BeamCore"]);
            SetRefArray(gauntlet, "m_Gems", gems.Cast<Object>().ToList());
        }

        // ---------- Shield range ----------

        /// <summary>
        /// Walled lane in front of the player (+Z). Side and back walls are bouncy; a barrier in the
        /// middle hides some targets so they can only be reached by banking the shield off the walls,
        /// and angled deflectors in the back corners send it back toward the middle.
        /// Built under <paramref name="floor"/> so it follows the real floor height. Returns the arena.
        /// </summary>
        static Transform BuildShieldArena(Transform floor, Dictionary<string, Material> mats, PhysicMaterial bounce)
        {
            var arena = new GameObject("Shield Arena").transform;
            arena.SetParent(floor, false);

            const float halfWidth = 2.4f, startZ = 1.2f, endZ = 8f, height = 2.6f;
            var length = endZ - startZ;
            var midZ = (startZ + endZ) / 2f;

            void Wall(string name, Vector3 center, Vector3 size, float yaw = 0f)
            {
                var wall = Prim(PrimitiveType.Cube, name, arena, center, size, mats["DarkMetal"], new Vector3(0f, yaw, 0f));
                wall.GetComponent<Collider>().sharedMaterial = bounce;
                // Glow strips along the top and bottom edges so the walls read clearly in passthrough.
                foreach (var y in new[] { -0.5f + 0.01f, 0.5f - 0.01f })
                    Prim(PrimitiveType.Cube, "Edge Glow", wall.transform, new Vector3(0f, y, 0f), new Vector3(1.02f, 0.012f / size.y, 1.02f), mats["Glow"], keepCollider: false);
            }

            Wall("Left Wall", new Vector3(-halfWidth - 0.1f, height / 2f, midZ), new Vector3(0.2f, height, length));
            Wall("Right Wall", new Vector3(halfWidth + 0.1f, height / 2f, midZ), new Vector3(0.2f, height, length));
            Wall("Back Wall", new Vector3(0f, height / 2f, endZ + 0.1f), new Vector3(halfWidth * 2f + 0.4f, height, 0.2f));
            Wall("Barrier", new Vector3(0f, 1.25f, 4.2f), new Vector3(1.6f, 2.5f, 0.4f));
            Wall("Left Deflector", new Vector3(-1.85f, height / 2f, 7.35f), new Vector3(1.3f, height, 0.15f), 45f);
            Wall("Right Deflector", new Vector3(1.85f, height / 2f, 7.35f), new Vector3(1.3f, height, 0.15f), -45f);

            // Throwing line on the floor.
            Prim(PrimitiveType.Cube, "Throw Line", arena, new Vector3(0f, 0.004f, 1.0f), new Vector3(halfWidth * 2f, 0.004f, 0.04f), mats["Glow"], keepCollider: false);

            // Targets: three in the open, two behind the barrier (bank shots only), two in the back corners.
            var targets = new GameObject("Targets").transform;
            targets.SetParent(arena, false);
            var positions = new[]
            {
                new Vector3(-1.5f, 1.3f, 2.9f), new Vector3(1.5f, 1.6f, 3.2f), new Vector3(0f, 2.0f, 2.6f),
                new Vector3(-0.45f, 1.2f, 5.6f), new Vector3(0.45f, 1.7f, 6.0f),
                new Vector3(-1.6f, 1.4f, 6.4f), new Vector3(1.6f, 1.1f, 6.4f),
            };
            for (var i = 0; i < positions.Length; i++)
                BuildDrone(targets, mats, $"Target Drone {i + 1}", positions[i]);

            foreach (var r in arena.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return arena;
        }

        static void BuildShieldPedestal(Transform root, Dictionary<string, Material> mats)
        {
            var pedestal = new GameObject("Shield Pedestal").transform;
            pedestal.SetParent(root, false);
            pedestal.localPosition = new Vector3(0.45f, 0f, 0.45f);

            Prim(PrimitiveType.Cylinder, "Column", pedestal, new Vector3(0f, 0.45f, 0f), new Vector3(0.18f, 0.45f, 0.18f), mats["DarkMetal"]);
            Prim(PrimitiveType.Cylinder, "Top", pedestal, new Vector3(0f, 0.91f, 0f), new Vector3(0.34f, 0.02f, 0.34f), mats["Steel"]);
            Prim(PrimitiveType.Cylinder, "Glow Ring", pedestal, new Vector3(0f, 0.93f, 0f), new Vector3(0.3f, 0.004f, 0.3f), mats["Glow"], keepCollider: false);
        }

        static TestRangeScoreboard BuildShieldRangeSigns(Transform root, Transform arena)
        {
            // Scoreboard above the back wall (rides with the arena so it stays on top of it).
            var scoreboard = new GameObject("Scoreboard");
            scoreboard.transform.SetParent(arena, false);
            scoreboard.transform.localPosition = new Vector3(0f, 3.4f, 8.1f);
            var scoreText = AddText(scoreboard, "", 2.2f, new Vector2(4.6f, 1.2f));
            scoreText.color = new Color(1f, 0.82f, 0.3f);
            var board = scoreboard.AddComponent<TestRangeScoreboard>();
            SetRef(board, "m_Label", scoreText);
            SetProp(board, "m_Title", prop => prop.stringValue = "SHIELD RANGE");

            var help = Label(root,
                "<b>SHIELD RANGE</b>\n" +
                "- Grab the shield off the pedestal and throw it\n" +
                "- The walls are bouncy: bank it off them\n" +
                "- Drones behind the barrier can only be hit on a ricochet\n" +
                "- It flies back after 4 bounces or 3 seconds. Grab to catch\n" +
                "- Hand menu: Recall, Re-center, Test Range: Go",
                new Vector3(1.4f, 1.4f, 0.9f), 0.3f, 1.0f);
            help.alignment = TextAlignmentOptions.Left;
            var p = help.transform.position;
            help.transform.rotation = Quaternion.LookRotation(new Vector3(p.x, 0f, p.z));
            return board;
        }

        /// <summary>Hovering target drone (same as the test range's).</summary>
        static void BuildDrone(Transform parent, Dictionary<string, Material> mats, string name, Vector3 localPosition)
        {
            var drone = new GameObject(name);
            drone.transform.SetParent(parent, false);
            drone.transform.localPosition = localPosition;

            Prim(PrimitiveType.Sphere, "Core", drone.transform, Vector3.zero, Vector3.one * 0.28f, mats["Drone"]);
            Prim(PrimitiveType.Cylinder, "Ring", drone.transform, Vector3.zero, new Vector3(0.5f, 0.01f, 0.5f), mats["DarkMetal"], keepCollider: false);

            var rb = drone.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var target = drone.AddComponent<AvengersTarget>();
            SetRef(target, "m_DebrisMaterial", mats["Drone"]);
        }

        // ---------- Portals ----------

        /// <summary>
        /// Standing ring portal on the floor at <paramref name="position"/>, facing the player.
        /// Select it (ray + pinch/trigger, or touch + grab) or walk through it to load <paramref name="sceneName"/>.
        /// </summary>
        static ScenePortal BuildPortal(Transform root, Dictionary<string, Material> mats, string sceneName, string title, Vector3 position)
        {
            var portal = new GameObject($"Portal to {title}").transform;
            portal.SetParent(root, false);
            portal.localPosition = position;
            portal.localRotation = Quaternion.LookRotation(new Vector3(-position.x, 0f, -position.z)); // +Z faces the player

            var gate = new GameObject("Gate").transform;
            gate.SetParent(portal, false);
            gate.localPosition = new Vector3(0f, 1.25f, 0f);

            var glow = mats["MysticGlow"];
            Spin(Ring(gate, "Outer Ring", 0.75f, 36, 0.05f, 0.03f, glow).gameObject, 25f);
            Spin(Ring(gate, "Inner Ring", 0.64f, 30, 0.02f, 0.03f, glow).gameObject, -40f);
            Prim(PrimitiveType.Cylinder, "Veil", gate, Vector3.zero, new Vector3(1.24f, 0.004f, 1.24f), mats["PortalVeil"], new Vector3(90f, 0f, 0f), keepCollider: false);
            Prim(PrimitiveType.Cylinder, "Base", portal, new Vector3(0f, 0.02f, 0f), new Vector3(0.9f, 0.02f, 0.3f), mats["DarkMetal"], keepCollider: false);

            // Thin box over the ring for pointing at / touching it.
            var hitbox = gate.gameObject.AddComponent<BoxCollider>();
            hitbox.size = new Vector3(1.4f, 1.4f, 0.1f);

            var label = Label(portal, $"{title}\n<size=55%>Point + select, or walk through</size>", new Vector3(0f, 2.25f, 0f), 0.35f, 1.6f);
            label.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // text reads toward the player
            label.color = new Color(1f, 0.75f, 0.45f);

            portal.gameObject.AddComponent<XRSimpleInteractable>();
            var scenePortal = portal.gameObject.AddComponent<ScenePortal>();
            SetProp(scenePortal, "m_SceneName", p => p.stringValue = sceneName);
            SetRef(scenePortal, "m_Gate", gate);

            foreach (var r in portal.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return scenePortal;
        }

        static void BuildHammer(Transform root, Dictionary<string, Material> mats)
        {
            var hammer = new GameObject("Hammer");
            hammer.transform.SetParent(root, false);
            hammer.transform.position = k_RackPosition + new Vector3(0f, 0.27f, 0f);

            Prim(PrimitiveType.Cylinder, "Handle", hammer.transform, Vector3.zero, new Vector3(0.035f, 0.17f, 0.035f), mats["Leather"]);
            Prim(PrimitiveType.Cylinder, "Pommel", hammer.transform, new Vector3(0f, -0.175f, 0f), new Vector3(0.05f, 0.012f, 0.05f), mats["Steel"], keepCollider: false);
            Prim(PrimitiveType.Cube, "Head", hammer.transform, new Vector3(0f, 0.22f, 0f), new Vector3(0.2f, 0.12f, 0.12f), mats["Steel"]);
            Prim(PrimitiveType.Cube, "Head Band", hammer.transform, new Vector3(0f, 0.22f, 0f), new Vector3(0.06f, 0.125f, 0.125f), mats["DarkMetal"], keepCollider: false);

            // Always grab by the handle: grip on the lower half, head up, striking face pointing
            // forward from the hand (the attach point's +Z is the hammer's +X).
            var grip = new GameObject("Handle Attach").transform;
            grip.SetParent(hammer.transform, false);
            grip.localPosition = new Vector3(0f, -0.07f, 0f);
            grip.localRotation = Quaternion.Euler(0f, 90f, 0f);

            var weapon = AddWeapon(hammer, mass: 3f);
            weapon.attachTransform = grip;
            weapon.useDynamicAttach = false;
            SetBool(weapon, "m_FlyWithoutGravity", false);
            SetFloat(weapon, "m_ThrowSpeedMultiplier", 1.6f);
            SetBool(weapon, "m_FlyStraight", true);             // dead straight, striking face first
            SetFloat(weapon, "m_StraightFlightSpeed", 9f);
            SetVector3(weapon, "m_LeadingAxis", Vector3.right); // the head's striking faces are at ±X
            SetBool(weapon, "m_LeadEitherEnd", true);           // both faces are the same; use the nearer one
            SetFloat(weapon, "m_ReturnDelay", 1.5f);         // turns back after ~13 m if it hits nothing
            SetBool(weapon, "m_SolidReturn", true);          // comes back solid...
            SetBool(weapon, "m_AvoidObstacles", true);       // ...curving around walls and obstacles
            SetInt(weapon, "m_MaxBounces", 0);
            SetFloat(weapon, "m_ReturnSpeed", 9f);

            // Lightning: crackles around the head; trigger (or raise overhead) = Thunder Strike on all targets.
            var anchor = new GameObject("Lightning Anchor").transform;
            anchor.SetParent(hammer.transform, false);
            anchor.localPosition = new Vector3(0f, 0.22f, 0f); // centre of the head
            var thunder = hammer.AddComponent<ThunderHammer>();
            SetRef(thunder, "m_Anchor", anchor);
            SetRef(thunder, "m_LightningMaterial", mats["Lightning"]);
        }

        static void BuildGauntlet(Transform root, Dictionary<string, Material> mats, Projectile projectile)
        {
            var gauntlet = new GameObject("Repulsor Gauntlet");
            gauntlet.transform.SetParent(root, false);
            gauntlet.transform.position = k_RackPosition + new Vector3(0.45f, 0.1f, 0f);

            Prim(PrimitiveType.Cube, "Body", gauntlet.transform, Vector3.zero, new Vector3(0.085f, 0.07f, 0.2f), mats["Red"]);
            Prim(PrimitiveType.Cube, "Plate", gauntlet.transform, new Vector3(0f, 0.04f, 0f), new Vector3(0.07f, 0.01f, 0.16f), mats["Gold"], keepCollider: false);
            Prim(PrimitiveType.Cylinder, "Repulsor", gauntlet.transform, new Vector3(0f, 0f, 0.101f), new Vector3(0.055f, 0.004f, 0.055f), mats["Glow"], new Vector3(90f, 0f, 0f), keepCollider: false);

            var muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(gauntlet.transform, false);
            muzzle.localPosition = new Vector3(0f, 0f, 0.13f);

            var grip = new GameObject("Grip Attach").transform;
            grip.SetParent(gauntlet.transform, false);
            grip.localPosition = new Vector3(0f, 0f, -0.05f);

            var weapon = AddWeapon(gauntlet, mass: 1f);
            weapon.attachTransform = grip;
            weapon.useDynamicAttach = false;
            SetBool(weapon, "m_ReturnToHand", false);
            SetBool(weapon, "m_EquipOnGrab", false); // hold to use; let go and it floats back to the rack
            SetFloat(weapon, "m_ThrowSpeedMultiplier", 1f);
            SetFloat(weapon, "m_ReturnDelay", 3f);

            var repulsor = gauntlet.AddComponent<RepulsorGauntlet>();
            SetRef(repulsor, "m_ProjectilePrefab", projectile);
            SetRef(repulsor, "m_Muzzle", muzzle);
        }

        static void BuildTargets(Transform root, Dictionary<string, Material> mats)
        {
            var group = new GameObject("Targets").transform;
            group.SetParent(root, false);

            const int count = 6;
            for (var i = 0; i < count; i++)
            {
                var angle = Mathf.Lerp(-50f, 50f, i / (count - 1f)) * Mathf.Deg2Rad;
                var radius = 3.2f + (i % 2) * 1.0f;
                var height = 1.2f + (i % 3) * 0.35f;

                var drone = new GameObject($"Target Drone {i + 1}");
                drone.transform.SetParent(group, false);
                drone.transform.position = new Vector3(Mathf.Sin(angle) * radius, height, Mathf.Cos(angle) * radius);

                Prim(PrimitiveType.Sphere, "Core", drone.transform, Vector3.zero, Vector3.one * 0.28f, mats["Drone"]);
                Prim(PrimitiveType.Cylinder, "Ring", drone.transform, Vector3.zero, new Vector3(0.5f, 0.01f, 0.5f), mats["DarkMetal"], keepCollider: false);

                var rb = drone.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                var target = drone.AddComponent<AvengersTarget>();
                SetRef(target, "m_DebrisMaterial", mats["Drone"]);
            }
        }

        /// <summary>
        /// Stylised "billionaire inventor" mentor built from primitives: dark suit, tinted glasses,
        /// goatee, glowing chest light. Stands back-left of the range facing the player.
        /// Figure faces its local +Z.
        /// </summary>
        static void BuildMentor(Transform root, Dictionary<string, Material> mats)
        {
            var mentor = new GameObject("Mentor");
            mentor.transform.SetParent(root, false);
            var pos = new Vector3(-1.5f, 0f, 2.3f);
            mentor.transform.localPosition = pos;
            mentor.transform.localRotation = Quaternion.LookRotation(new Vector3(-pos.x, 0f, -pos.z)); // face the player
            var m = mentor.transform;

            // One body collider so thrown weapons and bolts bounce off him.
            var body = mentor.AddComponent<CapsuleCollider>();
            body.center = new Vector3(0f, 0.9f, 0f);
            body.height = 1.8f;
            body.radius = 0.24f;

            // Feet and legs
            foreach (var side in new[] { -1f, 1f })
            {
                Prim(PrimitiveType.Cube, side < 0 ? "Left Shoe" : "Right Shoe", m, new Vector3(0.1f * side, 0.035f, 0.03f), new Vector3(0.11f, 0.07f, 0.26f), mats["Shoe"], keepCollider: false);
                Prim(PrimitiveType.Capsule, side < 0 ? "Left Leg" : "Right Leg", m, new Vector3(0.1f * side, 0.49f, 0f), new Vector3(0.13f, 0.42f, 0.13f), mats["Suit"], keepCollider: false);
            }

            // Torso (separate pivot so the breathing animation can scale it)
            var torso = new GameObject("Torso").transform;
            torso.SetParent(m, false);
            torso.localPosition = new Vector3(0f, 1.2f, 0f);
            Prim(PrimitiveType.Cube, "Jacket", torso, Vector3.zero, new Vector3(0.44f, 0.58f, 0.24f), mats["Suit"], keepCollider: false);
            Prim(PrimitiveType.Cube, "Shirt", torso, new Vector3(0f, 0.02f, 0.121f), new Vector3(0.16f, 0.46f, 0.01f), mats["Shirt"], keepCollider: false);
            var chest = Prim(PrimitiveType.Cylinder, "Chest Light", torso, new Vector3(0f, 0.08f, 0.128f), new Vector3(0.07f, 0.006f, 0.07f), mats["Glow"], new Vector3(90f, 0f, 0f), keepCollider: false);

            // Arms hang from shoulder pivots; the right one waves.
            Transform Arm(string name, float side)
            {
                var pivot = new GameObject(name).transform;
                pivot.SetParent(m, false);
                pivot.localPosition = new Vector3(0.27f * side, 1.45f, 0f);
                pivot.localRotation = Quaternion.Euler(0f, 0f, 6f * side); // slightly away from the body
                Prim(PrimitiveType.Capsule, "Sleeve", pivot, new Vector3(0f, -0.3f, 0f), new Vector3(0.11f, 0.3f, 0.11f), mats["Suit"], keepCollider: false);
                Prim(PrimitiveType.Sphere, "Hand", pivot, new Vector3(0f, -0.63f, 0f), Vector3.one * 0.09f, mats["Skin"], keepCollider: false);
                return pivot;
            }
            Arm("Left Arm", -1f);
            var rightArm = Arm("Right Arm", 1f);

            // Neck and head (head pivot at the base of the skull so it turns naturally)
            Prim(PrimitiveType.Cylinder, "Neck", m, new Vector3(0f, 1.53f, 0f), new Vector3(0.1f, 0.05f, 0.1f), mats["Skin"], keepCollider: false);
            var head = new GameObject("Head").transform;
            head.SetParent(m, false);
            head.localPosition = new Vector3(0f, 1.57f, 0f);
            Prim(PrimitiveType.Sphere, "Face", head, new Vector3(0f, 0.13f, 0f), new Vector3(0.21f, 0.26f, 0.23f), mats["Skin"], keepCollider: false);
            Prim(PrimitiveType.Sphere, "Hair", head, new Vector3(0f, 0.22f, -0.01f), new Vector3(0.22f, 0.13f, 0.235f), mats["Hair"], keepCollider: false);
            foreach (var side in new[] { -1f, 1f })
                Prim(PrimitiveType.Sphere, "Ear", head, new Vector3(0.105f * side, 0.13f, 0f), new Vector3(0.03f, 0.06f, 0.04f), mats["Skin"], keepCollider: false);

            // Tinted glasses
            foreach (var side in new[] { -1f, 1f })
            {
                Prim(PrimitiveType.Cube, "Lens", head, new Vector3(0.048f * side, 0.15f, 0.115f), new Vector3(0.075f, 0.04f, 0.012f), mats["Lens"], keepCollider: false);
                Prim(PrimitiveType.Cube, "Temple", head, new Vector3(0.1f * side, 0.155f, 0.06f), new Vector3(0.005f, 0.006f, 0.1f), mats["DarkMetal"], keepCollider: false);
            }
            Prim(PrimitiveType.Cube, "Bridge", head, new Vector3(0f, 0.158f, 0.117f), new Vector3(0.025f, 0.008f, 0.01f), mats["DarkMetal"], keepCollider: false);

            // Goatee + moustache
            Prim(PrimitiveType.Cube, "Goatee", head, new Vector3(0f, 0.03f, 0.08f), new Vector3(0.06f, 0.05f, 0.03f), mats["Hair"], keepCollider: false);
            Prim(PrimitiveType.Cube, "Moustache", head, new Vector3(0f, 0.075f, 0.105f), new Vector3(0.07f, 0.012f, 0.02f), mats["Hair"], keepCollider: false);
            foreach (var side in new[] { -1f, 1f })
                Prim(PrimitiveType.Cube, "Beard Line", head, new Vector3(0.035f * side, 0.055f, 0.092f), new Vector3(0.012f, 0.045f, 0.02f), mats["Hair"], keepCollider: false);

            // Speech bubble above his head
            var speechGo = new GameObject("Speech");
            speechGo.transform.SetParent(m, false);
            speechGo.transform.localPosition = new Vector3(0f, 2.05f, 0f);
            var speech = AddText(speechGo, "", 0.45f, new Vector2(1.3f, 0.4f));
            speech.color = new Color(1f, 0.93f, 0.7f);

            var npc = mentor.AddComponent<MentorNPC>();
            SetRef(npc, "m_Head", head);
            SetRef(npc, "m_Torso", torso);
            SetRef(npc, "m_WaveArm", rightArm);
            SetRef(npc, "m_ChestLight", chest.GetComponent<Renderer>());
            SetRef(npc, "m_Speech", speech);
        }

        /// <summary>
        /// Stylised sorcerer built from primitives, mirrored to the mentor's right: blue tunic, red cloak
        /// with a high collar, dark hair with grey temples, goatee, glowing green amulet, orange spell rings
        /// at both hands. Hovers slightly off the floor. Figure faces its local +Z.
        /// </summary>
        static void BuildSorcerer(Transform root, Dictionary<string, Material> mats)
        {
            var sorcerer = new GameObject("Sorcerer");
            sorcerer.transform.SetParent(root, false);
            var pos = new Vector3(1.5f, 0f, 2.3f);
            sorcerer.transform.localPosition = pos;
            sorcerer.transform.localRotation = Quaternion.LookRotation(new Vector3(-pos.x, 0f, -pos.z));

            var collider = sorcerer.AddComponent<CapsuleCollider>();
            collider.center = new Vector3(0f, 0.95f, 0f);
            collider.height = 1.85f;
            collider.radius = 0.26f;

            // Everything visual lives under "Body" so it can levitate (bob) without moving the collider.
            var body = new GameObject("Body").transform;
            body.SetParent(sorcerer.transform, false);
            body.localPosition = new Vector3(0f, 0.06f, 0f);
            var hover = Spin(body.gameObject, 0f);
            SetVector3(hover, "m_Axis", Vector3.up);
            SetFloat(hover, "m_BobHeight", 0.035f);
            SetFloat(hover, "m_BobSpeed", 1.2f);

            GameObject P(PrimitiveType t, string n, Transform p, Vector3 c, Vector3 s, string m, Vector3? e = null) =>
                Prim(t, n, p, c, s, mats[m], e, keepCollider: false);

            // Boots and legs
            foreach (var side in new[] { -1f, 1f })
            {
                P(PrimitiveType.Cube, "Boot", body, new Vector3(0.1f * side, 0.06f, 0.03f), new Vector3(0.11f, 0.12f, 0.25f), "Leather");
                P(PrimitiveType.Capsule, "Leg", body, new Vector3(0.1f * side, 0.5f, 0f), new Vector3(0.13f, 0.42f, 0.13f), "Tunic");
            }

            // Torso: tunic, belt, cross strap, amulet
            var torso = new GameObject("Torso").transform;
            torso.SetParent(body, false);
            torso.localPosition = new Vector3(0f, 1.2f, 0f);
            P(PrimitiveType.Cube, "Tunic", torso, Vector3.zero, new Vector3(0.42f, 0.6f, 0.24f), "Tunic");
            P(PrimitiveType.Cube, "Belt", torso, new Vector3(0f, -0.2f, 0f), new Vector3(0.44f, 0.07f, 0.26f), "Leather");
            P(PrimitiveType.Cube, "Strap", torso, new Vector3(0.02f, 0.02f, 0.122f), new Vector3(0.05f, 0.55f, 0.01f), "Leather", new Vector3(0f, 0f, 28f));
            P(PrimitiveType.Cube, "Tunic Skirt", torso, new Vector3(0f, -0.38f, 0f), new Vector3(0.4f, 0.28f, 0.22f), "Tunic");
            var amulet = P(PrimitiveType.Sphere, "Amulet", torso, new Vector3(0f, 0.12f, 0.135f), Vector3.one * 0.06f, "RelicGlow");
            var amuletRing = Ring(torso, "Amulet Frame", 0.045f, 12, 0.012f, 0.012f, mats["Gold"], 0.14f);
            amuletRing.localPosition = new Vector3(0f, 0.12f, 0.14f);

            // Cloak: back panel + side drapes + tall collar
            P(PrimitiveType.Cube, "Cloak Back", body, new Vector3(0f, 0.92f, -0.16f), new Vector3(0.52f, 1.36f, 0.035f), "Cloak", new Vector3(6f, 0f, 0f));
            foreach (var side in new[] { -1f, 1f })
            {
                P(PrimitiveType.Cube, "Cloak Drape", body, new Vector3(0.25f * side, 0.98f, -0.06f), new Vector3(0.035f, 1.2f, 0.22f), "Cloak", new Vector3(0f, 0f, -4f * side));
                P(PrimitiveType.Cube, "Collar", body, new Vector3(0.13f * side, 1.62f, -0.07f), new Vector3(0.17f, 0.28f, 0.03f), "Cloak", new Vector3(-8f, 28f * side, 0f));
            }
            P(PrimitiveType.Cube, "Collar Back", body, new Vector3(0f, 1.64f, -0.12f), new Vector3(0.28f, 0.3f, 0.03f), "Cloak", new Vector3(-10f, 0f, 0f));

            // Arms raised slightly forward, each with a spinning spell ring at the hand. Right arm "waves".
            Transform Arm(string name, float side)
            {
                var pivot = new GameObject(name).transform;
                pivot.SetParent(body, false);
                pivot.localPosition = new Vector3(0.27f * side, 1.45f, 0f);
                pivot.localRotation = Quaternion.Euler(-30f, 0f, 10f * side);
                P(PrimitiveType.Capsule, "Sleeve", pivot, new Vector3(0f, -0.3f, 0f), new Vector3(0.11f, 0.3f, 0.11f), "Tunic");
                P(PrimitiveType.Sphere, "Hand", pivot, new Vector3(0f, -0.63f, 0f), Vector3.one * 0.09f, "Skin");
                var spell = Ring(pivot, "Spell Ring", 0.13f, 20, 0.012f, 0.008f, mats["MysticGlow"]);
                spell.localPosition = new Vector3(0f, -0.66f, 0.07f);
                spell.localRotation = Quaternion.Euler(60f, 0f, 0f);
                var inner = Ring(spell, "Spell Ring Inner", 0.085f, 14, 0.01f, 0.008f, mats["MysticGlow"]);
                Spin(spell.gameObject, 90f * side);
                Spin(inner.gameObject, -140f * side);
                return pivot;
            }
            Arm("Left Arm", -1f);
            var rightArm = Arm("Right Arm", 1f);

            // Neck and head
            P(PrimitiveType.Cylinder, "Neck", body, new Vector3(0f, 1.53f, 0f), new Vector3(0.1f, 0.05f, 0.1f), "Skin");
            var head = new GameObject("Head").transform;
            head.SetParent(body, false);
            head.localPosition = new Vector3(0f, 1.57f, 0f);
            P(PrimitiveType.Sphere, "Face", head, new Vector3(0f, 0.13f, 0f), new Vector3(0.21f, 0.27f, 0.23f), "Skin");
            P(PrimitiveType.Sphere, "Hair", head, new Vector3(0f, 0.23f, -0.015f), new Vector3(0.225f, 0.14f, 0.24f), "Hair");
            P(PrimitiveType.Sphere, "Hair Swoop", head, new Vector3(0f, 0.27f, 0.04f), new Vector3(0.16f, 0.07f, 0.14f), "Hair", new Vector3(-15f, 0f, 0f));
            foreach (var side in new[] { -1f, 1f })
            {
                P(PrimitiveType.Sphere, "Ear", head, new Vector3(0.105f * side, 0.13f, 0f), new Vector3(0.03f, 0.06f, 0.04f), "Skin");
                P(PrimitiveType.Sphere, "Grey Temple", head, new Vector3(0.1f * side, 0.19f, -0.005f), new Vector3(0.04f, 0.07f, 0.09f), "GreyHair");
                P(PrimitiveType.Cube, "Sideburn", head, new Vector3(0.1f * side, 0.12f, 0.03f), new Vector3(0.012f, 0.05f, 0.025f), "Hair");
            }
            // Narrow goatee joined to a moustache
            P(PrimitiveType.Cube, "Goatee", head, new Vector3(0f, 0.025f, 0.078f), new Vector3(0.035f, 0.06f, 0.03f), "Hair");
            P(PrimitiveType.Cube, "Moustache", head, new Vector3(0f, 0.075f, 0.105f), new Vector3(0.075f, 0.012f, 0.02f), "Hair");
            foreach (var side in new[] { -1f, 1f })
                P(PrimitiveType.Cube, "Beard Line", head, new Vector3(0.036f * side, 0.05f, 0.095f), new Vector3(0.01f, 0.05f, 0.02f), "Hair");

            // Speech bubble
            var speechGo = new GameObject("Speech");
            speechGo.transform.SetParent(sorcerer.transform, false);
            speechGo.transform.localPosition = new Vector3(0f, 2.1f, 0f);
            var speech = AddText(speechGo, "", 0.45f, new Vector2(1.3f, 0.4f));
            speech.color = new Color(1f, 0.75f, 0.45f);

            var npc = sorcerer.AddComponent<MentorNPC>();
            SetRef(npc, "m_Head", head);
            SetRef(npc, "m_Torso", torso);
            SetRef(npc, "m_WaveArm", rightArm);
            SetRef(npc, "m_ChestLight", amulet.GetComponent<Renderer>());
            SetRef(npc, "m_Speech", speech);
            SetFloat(npc, "m_GreetDelay", 5f);
            SetFloat(npc, "m_IdleTipInterval", 31f); // offset from the mentor's 25 s so tips alternate
            SetStrings(npc, "m_Greetings", new[]
            {
                "Ah. The trainee. Try not to break anything irreplaceable.",
                "Welcome. Focus, breathe, and pick a weapon.",
            });
            SetStrings(npc, "m_HitLines", new[]
            {
                "Precise. The ancient texts would approve.",
                "Your focus is improving.",
                "Hmm. Adequate.",
                "Again. Faster this time.",
                "I foresaw that hit. In most timelines, anyway.",
                "Impressive. Even without magic.",
            });
            SetStrings(npc, "m_Tips", new[]
            {
                "Look at your palm. Your tools are waiting there.",
                "The shield rewards angles. Use the walls.",
                "Patience. Let the hammer return before you reach for it.",
                "Want to see the real world again? Turn the Sanctum off in your menu.",
                "Open hand, palm forward. Let the energy go.",
            });
        }

        static void SetStrings(Object target, string property, string[] values) => SetProp(target, property, p =>
        {
            p.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++)
                p.GetArrayElementAtIndex(i).stringValue = values[i];
        });

        // ---------- Sanctum background ----------

        /// <summary>
        /// Original mystic-mansion interior that surrounds the range: wood floor, burgundy walls with
        /// wainscoting, beamed ceiling, pillars, a grand staircase up to a landing under a large glowing
        /// round window, bookshelves, a candle chandelier, a relic and slowly turning mystic rings.
        /// No colliders (the real room's planes / training floor handle physics). Toggled by the hand menu.
        /// </summary>
        static GameObject BuildSanctum(Transform root, Dictionary<string, Material> mats)
        {
            var sanctum = new GameObject("Sanctum").transform;
            sanctum.SetParent(root, false);

            const float minX = -6f, maxX = 6f, minZ = -4f, maxZ = 11f, height = 7f;
            const float width = maxX - minX, depth = maxZ - minZ, midZ = (minZ + maxZ) * 0.5f;

            GameObject Box(string n, Transform p, Vector3 c, Vector3 s, string m, Vector3? euler = null) =>
                Prim(PrimitiveType.Cube, n, p, c, s, mats[m], euler, keepCollider: false);

            // --- Shell: floor, walls, trim, ceiling ---
            var room = new GameObject("Room").transform;
            room.SetParent(sanctum, false);

            Box("Floor", room, new Vector3(0f, -0.026f, midZ), new Vector3(width, 0.05f, depth), "WoodMid");
            for (var x = minX + 0.4f; x < maxX - 0.01f; x += 0.4f)
                Box("Floor Seam", room, new Vector3(x, 0.0005f, midZ), new Vector3(0.012f, 0.001f, depth), "WoodSeam");

            Box("Back Wall", room, new Vector3(0f, height / 2f, maxZ + 0.1f), new Vector3(width, height, 0.2f), "Burgundy");
            Box("Front Wall", room, new Vector3(0f, height / 2f, minZ - 0.1f), new Vector3(width, height, 0.2f), "Burgundy");
            Box("Left Wall", room, new Vector3(minX - 0.1f, height / 2f, midZ), new Vector3(0.2f, height, depth), "Burgundy");
            Box("Right Wall", room, new Vector3(maxX + 0.1f, height / 2f, midZ), new Vector3(0.2f, height, depth), "Burgundy");

            foreach (var side in new[] { -1f, 1f })
            {
                var wallX = side < 0 ? minX : maxX;
                Box("Wainscot", room, new Vector3(wallX - 0.025f * side, 0.6f, midZ), new Vector3(0.05f, 1.2f, depth), "WoodDark");
                Box("Chair Rail", room, new Vector3(wallX - 0.05f * side, 1.22f, midZ), new Vector3(0.06f, 0.05f, depth), "Gold");
                Box("Crown", room, new Vector3(wallX - 0.06f * side, height - 0.1f, midZ), new Vector3(0.12f, 0.15f, depth), "Gold");
            }
            Box("Wainscot", room, new Vector3(0f, 0.6f, minZ + 0.025f), new Vector3(width, 1.2f, 0.05f), "WoodDark");
            Box("Chair Rail", room, new Vector3(0f, 1.22f, minZ + 0.05f), new Vector3(width, 0.05f, 0.06f), "Gold");
            Box("Crown", room, new Vector3(0f, height - 0.1f, minZ + 0.06f), new Vector3(width, 0.15f, 0.12f), "Gold");
            Box("Crown", room, new Vector3(0f, height - 0.1f, maxZ - 0.06f), new Vector3(width, 0.15f, 0.12f), "Gold");

            Box("Ceiling", room, new Vector3(0f, height + 0.1f, midZ), new Vector3(width + 0.4f, 0.2f, depth + 0.4f), "WoodDark");
            for (var z = minZ + 1.5f; z < maxZ; z += 3f)
                Box("Beam", room, new Vector3(0f, height - 0.12f, z), new Vector3(width, 0.25f, 0.3f), "WoodMid");

            // Rug runner from the player toward the stairs (kept just under the training-floor grid)
            Box("Rug", room, new Vector3(0f, 0.001f, 3.5f), new Vector3(2.2f, 0.002f, 7f), "Rug");
            foreach (var side in new[] { -1f, 1f })
                Box("Rug Border", room, new Vector3(1.05f * side, 0.0015f, 3.5f), new Vector3(0.06f, 0.003f, 7f), "Gold");

            // Pillars
            foreach (var x in new[] { minX + 1f, maxX - 1f })
                foreach (var z in new[] { 0f, 4f, 8f })
                {
                    Prim(PrimitiveType.Cylinder, "Pillar", room, new Vector3(x, height / 2f, z), new Vector3(0.6f, height / 2f, 0.6f), mats["WoodDark"], keepCollider: false);
                    Box("Pillar Base", room, new Vector3(x, 0.1f, z), new Vector3(0.8f, 0.2f, 0.8f), "Gold");
                    Box("Pillar Capital", room, new Vector3(x, height - 0.35f, z), new Vector3(0.8f, 0.2f, 0.8f), "Gold");
                }

            BuildStaircase(sanctum, mats, width, maxZ);
            BuildRoundWindow(sanctum, mats, new Vector3(0f, 4.6f, maxZ - 0.02f));
            BuildBookshelf(sanctum, mats, new Vector3(minX + 0.25f, 0f, 2f), facingPositiveX: true, seed: 7);
            BuildBookshelf(sanctum, mats, new Vector3(maxX - 0.25f, 0f, 2f), facingPositiveX: false, seed: 13);
            BuildMysticSeal(sanctum, mats, new Vector3(maxX - 1.0f, 2.4f, 6f));
            BuildRelic(sanctum, mats, new Vector3(minX + 1.3f, 0f, 6f));
            BuildChandelier(sanctum, mats, new Vector3(0f, height - 1.6f, 3.5f), height);

            // No shadows: the ceiling would otherwise shadow the whole room from the directional light,
            // and it's cheaper on Quest.
            foreach (var r in sanctum.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }

            return sanctum.gameObject;
        }

        static void BuildStaircase(Transform parent, Dictionary<string, Material> mats, float roomWidth, float maxZ)
        {
            var stairs = new GameObject("Grand Staircase").transform;
            stairs.SetParent(parent, false);

            const int steps = 10;
            const float rise = 0.18f, run = 0.3f, stairWidth = 3f, startZ = 7f;
            const float landingTop = steps * rise;
            var landingZ = startZ + steps * run;

            for (var i = 0; i < steps; i++)
            {
                var top = (i + 1) * rise;
                var z = startZ + i * run + run / 2f;
                Prim(PrimitiveType.Cube, "Step", stairs, new Vector3(0f, top / 2f, z), new Vector3(stairWidth, top, run), mats["WoodMid"], keepCollider: false);
                Prim(PrimitiveType.Cube, "Stair Runner", stairs, new Vector3(0f, top + 0.003f, z), new Vector3(1.6f, 0.006f, run), mats["Rug"], keepCollider: false);
            }

            var landingDepth = maxZ - landingZ;
            Prim(PrimitiveType.Cube, "Landing", stairs, new Vector3(0f, landingTop / 2f, landingZ + landingDepth / 2f),
                new Vector3(roomWidth, landingTop, landingDepth), mats["WoodMid"], keepCollider: false);

            // Banisters up the stairs
            var railLength = Mathf.Sqrt(Mathf.Pow(steps * run, 2) + Mathf.Pow(landingTop, 2));
            var railAngle = Mathf.Atan2(landingTop, steps * run) * Mathf.Rad2Deg;
            foreach (var side in new[] { -1f, 1f })
            {
                var x = side * (stairWidth / 2f - 0.05f);
                for (var i = 0; i < steps; i += 2)
                {
                    var top = (i + 1) * rise;
                    Prim(PrimitiveType.Cylinder, "Baluster", stairs, new Vector3(x, top + 0.45f, startZ + i * run + run / 2f), new Vector3(0.05f, 0.45f, 0.05f), mats["WoodDark"], keepCollider: false);
                }
                Prim(PrimitiveType.Cube, "Handrail", stairs, new Vector3(x, landingTop / 2f + 0.95f, startZ + steps * run / 2f),
                    new Vector3(0.07f, 0.07f, railLength), mats["WoodDark"], new Vector3(-railAngle, 0f, 0f), keepCollider: false);
                Prim(PrimitiveType.Cube, "Newel Post", stairs, new Vector3(x, 0.55f, startZ), new Vector3(0.15f, 1.1f, 0.15f), mats["WoodDark"], keepCollider: false);
                Prim(PrimitiveType.Sphere, "Newel Cap", stairs, new Vector3(x, 1.15f, startZ), Vector3.one * 0.14f, mats["Gold"], keepCollider: false);

                // Balustrade along the landing edge, either side of the stairs
                var railStart = stairWidth / 2f;
                var railEnd = roomWidth / 2f;
                var railMid = side * (railStart + railEnd) / 2f;
                Prim(PrimitiveType.Cube, "Landing Rail", stairs, new Vector3(railMid, landingTop + 0.9f, landingZ + 0.05f),
                    new Vector3(railEnd - railStart, 0.07f, 0.07f), mats["WoodDark"], keepCollider: false);
                for (var px = railStart + 0.25f; px < railEnd; px += 0.5f)
                    Prim(PrimitiveType.Cylinder, "Baluster", stairs, new Vector3(side * px, landingTop + 0.45f, landingZ + 0.05f),
                        new Vector3(0.05f, 0.45f, 0.05f), mats["WoodDark"], keepCollider: false);
            }
        }

        /// <summary>Large glowing round window with an original radial lattice. Faces into the room (-Z).</summary>
        static void BuildRoundWindow(Transform parent, Dictionary<string, Material> mats, Vector3 position)
        {
            var window = new GameObject("Round Window").transform;
            window.SetParent(parent, false);
            window.localPosition = position;

            const float radius = 1.8f;
            Prim(PrimitiveType.Cylinder, "Glass", window, Vector3.zero, new Vector3(radius * 2f, 0.01f, radius * 2f), mats["WindowGlow"], new Vector3(90f, 0f, 0f), keepCollider: false);

            Ring(window, "Outer Frame", radius, 40, 0.18f, 0.12f, mats["WoodDark"], -0.06f);
            Ring(window, "Outer Trim", radius - 0.12f, 40, 0.03f, 0.1f, mats["Gold"], -0.07f);
            Ring(window, "Middle Ring", 0.9f, 28, 0.07f, 0.08f, mats["WoodDark"], -0.07f);
            Ring(window, "Core Ring", 0.35f, 16, 0.06f, 0.08f, mats["WoodDark"], -0.07f);
            Prim(PrimitiveType.Cylinder, "Core", window, new Vector3(0f, 0f, -0.04f), new Vector3(0.3f, 0.02f, 0.3f), mats["Gold"], new Vector3(90f, 0f, 0f), keepCollider: false);

            // Long spokes core -> frame, short spokes middle ring -> frame (offset), for a layered lattice.
            for (var i = 0; i < 8; i++)
            {
                Spoke(window, mats["WoodDark"], i * 45f, 0.35f, radius, 0.06f);
                Spoke(window, mats["WoodDark"], i * 45f + 22.5f, 0.9f, radius, 0.045f);
            }
        }

        static void Spoke(Transform parent, Material mat, float angleDeg, float innerRadius, float outerRadius, float thickness)
        {
            var a = angleDeg * Mathf.Deg2Rad;
            var length = outerRadius - innerRadius;
            var mid = (innerRadius + outerRadius) / 2f;
            Prim(PrimitiveType.Cube, "Spoke", parent, new Vector3(Mathf.Cos(a) * mid, Mathf.Sin(a) * mid, -0.07f),
                new Vector3(thickness, length, 0.08f), mat, new Vector3(0f, 0f, angleDeg - 90f), keepCollider: false);
        }

        /// <summary>Ring of box segments in the local XY plane (normal = local Z).</summary>
        static Transform Ring(Transform parent, string name, float radius, int segments, float thickness, float depth, Material mat, float z = 0f)
        {
            var ring = new GameObject(name).transform;
            ring.SetParent(parent, false);
            ring.localPosition = new Vector3(0f, 0f, z);
            var segLength = 2f * Mathf.PI * radius / segments * 1.08f;
            for (var i = 0; i < segments; i++)
            {
                var deg = i * 360f / segments;
                var a = deg * Mathf.Deg2Rad;
                Prim(PrimitiveType.Cube, "Segment", ring, new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0f),
                    new Vector3(thickness, segLength, depth), mat, new Vector3(0f, 0f, deg), keepCollider: false);
            }
            return ring;
        }

        static void BuildBookshelf(Transform parent, Dictionary<string, Material> mats, Vector3 position, bool facingPositiveX, int seed)
        {
            var shelf = new GameObject("Bookshelf").transform;
            shelf.SetParent(parent, false);
            shelf.localPosition = position;
            shelf.localRotation = Quaternion.Euler(0f, facingPositiveX ? 90f : -90f, 0f); // local +Z faces into the room

            const float w = 2f, h = 2.6f, d = 0.4f;
            Prim(PrimitiveType.Cube, "Back", shelf, new Vector3(0f, h / 2f, -d / 2f + 0.02f), new Vector3(w, h, 0.04f), mats["WoodDark"], keepCollider: false);
            foreach (var side in new[] { -1f, 1f })
                Prim(PrimitiveType.Cube, "Side", shelf, new Vector3(side * w / 2f, h / 2f, 0f), new Vector3(0.05f, h, d), mats["WoodDark"], keepCollider: false);
            Prim(PrimitiveType.Cube, "Top", shelf, new Vector3(0f, h, 0f), new Vector3(w + 0.1f, 0.06f, d + 0.02f), mats["WoodDark"], keepCollider: false);

            var bookMats = new[] { mats["Red"], mats["Blue"], mats["BookGreen"], mats["Leather"], mats["WoodMid"], mats["Burgundy"] };
            var rng = new System.Random(seed);
            float R(float min, float max) => min + (float)rng.NextDouble() * (max - min);

            foreach (var boardY in new[] { 0.05f, 0.7f, 1.35f, 2.0f })
            {
                Prim(PrimitiveType.Cube, "Shelf Board", shelf, new Vector3(0f, boardY, 0f), new Vector3(w - 0.05f, 0.04f, d - 0.02f), mats["WoodDark"], keepCollider: false);
                for (var x = -w / 2f + 0.06f; ;)
                {
                    var bw = R(0.045f, 0.09f);
                    if (x + bw > w / 2f - 0.06f)
                        break;
                    var bh = R(0.2f, 0.32f);
                    Prim(PrimitiveType.Cube, "Book", shelf, new Vector3(x + bw / 2f, boardY + 0.02f + bh / 2f, 0.02f),
                        new Vector3(bw, bh, 0.26f), bookMats[rng.Next(bookMats.Length)], keepCollider: false);
                    x += bw + 0.006f;
                    if (rng.NextDouble() < 0.07)
                        x += 0.12f; // occasional gap
                }
            }
        }

        /// <summary>Floating glowing seal of counter-rotating rings and squares, mounted near the right wall.</summary>
        static void BuildMysticSeal(Transform parent, Dictionary<string, Material> mats, Vector3 position)
        {
            var seal = new GameObject("Mystic Seal").transform;
            seal.SetParent(parent, false);
            seal.localPosition = position;
            seal.localRotation = Quaternion.Euler(0f, -90f, 0f); // ring normal points into the room (-X)
            var glow = mats["MysticGlow"];

            var outer = Ring(seal, "Outer Ring", 0.75f, 36, 0.035f, 0.02f, glow);
            Spin(outer.gameObject, 12f);

            var middle = Ring(seal, "Rune Ring", 0.6f, 32, 0.025f, 0.02f, glow);
            for (var i = 0; i < 12; i++)
            {
                var a = i * 30f * Mathf.Deg2Rad;
                Prim(PrimitiveType.Cube, "Rune", middle, new Vector3(Mathf.Cos(a) * 0.67f, Mathf.Sin(a) * 0.67f, 0f), new Vector3(0.05f, 0.05f, 0.02f), glow, new Vector3(0f, 0f, i * 30f), keepCollider: false);
            }
            Spin(middle.gameObject, -20f);

            var squares = new GameObject("Squares").transform;
            squares.SetParent(seal, false);
            foreach (var offset in new[] { 0f, 45f })
            {
                // Square inscribed in radius 0.5: four edges
                for (var e = 0; e < 4; e++)
                {
                    var a1 = (offset + e * 90f + 45f) * Mathf.Deg2Rad;
                    var a2 = (offset + (e + 1) * 90f + 45f) * Mathf.Deg2Rad;
                    var p1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * 0.5f;
                    var p2 = new Vector2(Mathf.Cos(a2), Mathf.Sin(a2)) * 0.5f;
                    var mid = (p1 + p2) / 2f;
                    var dir = p2 - p1;
                    var angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
                    Prim(PrimitiveType.Cube, "Edge", squares, new Vector3(mid.x, mid.y, 0f), new Vector3(0.025f, dir.magnitude, 0.02f), glow, new Vector3(0f, 0f, angle), keepCollider: false);
                }
            }
            Spin(squares.gameObject, 8f);
            Prim(PrimitiveType.Sphere, "Core", seal, Vector3.zero, Vector3.one * 0.1f, glow, keepCollider: false);
        }

        static void BuildRelic(Transform parent, Dictionary<string, Material> mats, Vector3 position)
        {
            var relic = new GameObject("Relic Pedestal").transform;
            relic.SetParent(parent, false);
            relic.localPosition = position;

            Prim(PrimitiveType.Cube, "Pedestal", relic, new Vector3(0f, 0.5f, 0f), new Vector3(0.6f, 1f, 0.6f), mats["WoodDark"], keepCollider: false);
            Prim(PrimitiveType.Cube, "Pedestal Top", relic, new Vector3(0f, 1.03f, 0f), new Vector3(0.7f, 0.06f, 0.7f), mats["Gold"], keepCollider: false);

            var orb = new GameObject("Floating Relic").transform;
            orb.SetParent(relic, false);
            orb.localPosition = new Vector3(0f, 1.38f, 0f);
            Prim(PrimitiveType.Sphere, "Orb", orb, Vector3.zero, Vector3.one * 0.18f, mats["RelicGlow"], keepCollider: false);
            var band = Ring(orb, "Band", 0.16f, 16, 0.02f, 0.02f, mats["Gold"]);
            band.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var spinner = Spin(orb.gameObject, 35f);
            var so = new SerializedObject(spinner);
            so.FindProperty("m_Axis").vector3Value = Vector3.up;
            so.FindProperty("m_BobHeight").floatValue = 0.04f;
            so.FindProperty("m_BobSpeed").floatValue = 1.5f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void BuildChandelier(Transform parent, Dictionary<string, Material> mats, Vector3 position, float ceilingY)
        {
            var chandelier = new GameObject("Chandelier").transform;
            chandelier.SetParent(parent, false);
            chandelier.localPosition = position;

            var chain = ceilingY - position.y;
            Prim(PrimitiveType.Cube, "Chain", chandelier, new Vector3(0f, chain / 2f, 0f), new Vector3(0.03f, chain, 0.03f), mats["DarkMetal"], keepCollider: false);
            Prim(PrimitiveType.Sphere, "Hub", chandelier, Vector3.zero, Vector3.one * 0.18f, mats["Gold"], keepCollider: false);
            var ring = Ring(chandelier, "Ring", 0.7f, 28, 0.04f, 0.04f, mats["Gold"]);
            ring.localRotation = Quaternion.Euler(90f, 0f, 0f);

            for (var i = 0; i < 10; i++)
            {
                var deg = i * 36f;
                var a = deg * Mathf.Deg2Rad;
                var p = new Vector3(Mathf.Cos(a) * 0.7f, 0f, Mathf.Sin(a) * 0.7f);
                if (i % 2 == 0)
                    Prim(PrimitiveType.Cube, "Arm", chandelier, p * 0.5f, new Vector3(0.7f, 0.03f, 0.03f), mats["Gold"], new Vector3(0f, -deg, 0f), keepCollider: false);
                Prim(PrimitiveType.Cylinder, "Candle", chandelier, p + new Vector3(0f, 0.08f, 0f), new Vector3(0.04f, 0.06f, 0.04f), mats["White"], keepCollider: false);
                Prim(PrimitiveType.Sphere, "Flame", chandelier, p + new Vector3(0f, 0.17f, 0f), new Vector3(0.03f, 0.05f, 0.03f), mats["CandleGlow"], keepCollider: false);
            }

            var lightGo = new GameObject("Candle Light");
            lightGo.transform.SetParent(chandelier, false);
            lightGo.transform.localPosition = new Vector3(0f, -0.2f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.75f, 0.45f);
            light.range = 14f;
            light.intensity = 2.5f;
            light.shadows = LightShadows.None;
        }

        static MysticSpinner Spin(GameObject go, float degreesPerSecond)
        {
            var spinner = go.AddComponent<MysticSpinner>();
            SetFloat(spinner, "m_DegreesPerSecond", degreesPerSecond);
            return spinner;
        }

        static void BuildCrates(Transform root, Dictionary<string, Material> mats, Vector3 position)
        {
            var group = new GameObject("Crate Stack").transform;
            group.SetParent(root, false);
            group.position = position;

            const float size = 0.3f;
            var rows = new[] { 3, 2, 1 };
            for (var row = 0; row < rows.Length; row++)
            {
                for (var col = 0; col < rows[row]; col++)
                {
                    var x = (col - (rows[row] - 1) * 0.5f) * (size + 0.01f);
                    var y = size * 0.5f + row * size;
                    var crate = Prim(PrimitiveType.Cube, $"Crate {row}-{col}", group, new Vector3(x, y, 0f), Vector3.one * size, mats["Wood"]);
                    var rb = crate.AddComponent<Rigidbody>();
                    rb.mass = 1f;
                    rb.interpolation = RigidbodyInterpolation.Interpolate;
                    crate.AddComponent<ResetWhenDisturbed>();
                }
            }
        }

        static TestRangeScoreboard BuildSigns(Transform root)
        {
            var scoreboard = new GameObject("Scoreboard");
            scoreboard.transform.SetParent(root, false);
            scoreboard.transform.position = new Vector3(0f, 2.5f, 5f);
            var scoreText = AddText(scoreboard, "AVENGERS TEST RANGE", 2.2f, new Vector2(4f, 1.2f));
            scoreText.color = new Color(1f, 0.82f, 0.3f);
            var board = scoreboard.AddComponent<TestRangeScoreboard>();
            SetRef(board, "m_Label", scoreText);

            var help = Label(root,
                "<b>HOW TO TEST</b>\n" +
                "- Grab (grip / pinch) a weapon off the rack\n" +
                "- Throw the shield: it ricochets, then returns\n" +
                "- Throw the hammer: it flies back to your hand. Grab to catch\n" +
                "- Hammer + trigger (or hold it above your head): lightning\n  strikes every drone at once\n" +
                "- Repulsor: hold it, trigger to fire\n" +
                "- Gem Gauntlet: hold it, hold trigger for a purple beam\n  (overheats after 4 s)\n" +
                "- Hands only: open hand, palm out, arm extended = repulsor blast\n" +
                "- Time Eye: hold it (alongside any weapon), trigger or hold it\n  up to your eyes to slow time for 5 s\n" +
                "- Web Shooter: hold it, hold trigger to web a crate,\n  swing and let go of the trigger to throw it at a drone\n" +
                "- Hit drones to score. Knock over the crates\n" +
                "- Portal on your left: the Shield Range (bank shots)\n" +
                "- Hand menu (look at your palm): Sanctum on/off, floor grid,\n  hand repulsors, recall weapons, re-center range",
                new Vector3(-1.2f, 1.4f, 1.3f), 0.3f, 1.0f);
            help.alignment = TextAlignmentOptions.Left;
            var p = help.transform.position;
            help.transform.rotation = Quaternion.LookRotation(new Vector3(p.x, 0f, p.z));
            return board;
        }

        // ---------- Helpers ----------

        static ThrowableWeapon AddWeapon(GameObject go, float mass)
        {
            if (!go.TryGetComponent(out Rigidbody rb))
                rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var weapon = go.AddComponent<ThrowableWeapon>();
            weapon.throwOnDetach = true;
            return weapon;
        }

        static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale,
            Material mat, Vector3? localEuler = null, bool keepCollider = true)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler ?? Vector3.zero);
            go.transform.localScale = localScale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (!keepCollider)
                Object.DestroyImmediate(go.GetComponent<Collider>());
            return go;
        }

        static TextMeshPro Label(Transform parent, string text, Vector3 localPos, float fontSize, float width)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            return AddText(go, text, fontSize, new Vector2(width, fontSize * 1.2f));
        }

        static TextMeshPro AddText(GameObject go, string text, float fontSize, Vector2 size)
        {
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = true;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.rectTransform.sizeDelta = size;
            return tmp;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        /// <summary>Adds the scene to Build Settings (enabled), either as the start scene or after the others.</summary>
        static void AddToBuildSettings(string scenePath, bool first)
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != scenePath).ToList();
            var entry = new EditorBuildSettingsScene(scenePath, true);
            if (first)
                scenes.Insert(0, entry);
            else
                scenes.Add(entry);
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        static void SetProp(Object target, string property, Action<SerializedProperty> apply)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(property);
            if (prop == null)
            {
                Debug.LogWarning($"{target.GetType().Name} has no serialized field '{property}'.", target);
                return;
            }
            apply(prop);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetRef(Object target, string property, Object value) => SetProp(target, property, p => p.objectReferenceValue = value);
        static void SetRefArray(Object target, string property, IList<Object> values) => SetProp(target, property, p =>
        {
            p.arraySize = values.Count;
            for (var i = 0; i < values.Count; i++)
                p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        });
        static void SetFloat(Object target, string property, float value) => SetProp(target, property, p => p.floatValue = value);
        static void SetInt(Object target, string property, int value) => SetProp(target, property, p => p.intValue = value);
        static void SetBool(Object target, string property, bool value) => SetProp(target, property, p => p.boolValue = value);
        static void SetVector3(Object target, string property, Vector3 value) => SetProp(target, property, p => p.vector3Value = value);
    }
}
