using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProceduralWorld.EditorTools
{
    /// <summary>
    /// One-click scene wiring: creates the terrain material, world streamer, a sun,
    /// a first-person player rig (reusing the existing Main Camera), and fog.
    /// </summary>
    public static class WorldSceneSetup
    {
        [MenuItem("Tools/Procedural World/Build Scene")]
        public static void BuildScene()
        {
            Material mat = CreateOrLoadMaterial();

            // World streamer
            var worldGo = GameObject.Find("Procedural World") ?? new GameObject("Procedural World");
            var world = worldGo.GetComponent<InfiniteWorld>() ?? worldGo.AddComponent<InfiniteWorld>();
            world.settings = new WorldSettings();   // always rebuild with the latest code defaults
            world.terrainMaterial = mat;
            world.autoCreatePlayer = false;   // wired explicitly below
            world.autoCreateLight = false;

            // Sun
            var light = Object.FindFirstObjectByType<Light>();
            if (light == null || light.type != LightType.Directional)
            {
                var lgo = new GameObject("Directional Light");
                var l = lgo.AddComponent<Light>();
                l.type = LightType.Directional;
                l.intensity = 1.1f;
                l.color = new Color(1f, 0.96f, 0.88f);
                l.shadows = LightShadows.Soft;
                lgo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }

            // Player rig
            var fpc = Object.FindFirstObjectByType<FirstPersonController>();
            GameObject player;
            if (fpc == null)
            {
                player = new GameObject("Player");
                var cc = player.AddComponent<CharacterController>();
                cc.height = 2f; cc.radius = 0.4f; cc.center = new Vector3(0f, 1f, 0f);
                fpc = player.AddComponent<FirstPersonController>();
            }
            else
            {
                player = fpc.gameObject;
            }

            var sampler = new WorldSampler(world.settings);
            player.transform.position = sampler.FindLandSpawn(Vector2.zero);

            // Camera (reuse Main Camera if present)
            Camera cam = Camera.main;
            GameObject camGo;
            if (cam != null)
            {
                camGo = cam.gameObject;
            }
            else
            {
                camGo = new GameObject("PlayerCamera");
                cam = camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
                camGo.tag = "MainCamera";
            }
            camGo.transform.SetParent(player.transform);
            camGo.transform.localPosition = new Vector3(0f, 1.7f, 0f);
            camGo.transform.localRotation = Quaternion.identity;
            cam.farClipPlane = world.viewDistance + world.settings.chunkSize * 2f;
            fpc.cam = camGo.transform;
            world.viewer = player.transform;

            // Atmosphere
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 0.0035f;
            RenderSettings.fogColor = new Color(0.62f, 0.72f, 0.82f);

            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Selection.activeGameObject = worldGo;
            Debug.Log("[Procedural World] Scene built. Press Play to explore — WASD move, mouse look, Shift sprint, Space jump, Esc to free the cursor.");
        }

        static Material CreateOrLoadMaterial()
        {
            const string root = "Assets/ProceduralWorld";
            const string dir = root + "/Materials";
            if (!AssetDatabase.IsValidFolder(dir))
            {
                if (!AssetDatabase.IsValidFolder(root))
                    AssetDatabase.CreateFolder("Assets", "ProceduralWorld");
                AssetDatabase.CreateFolder(root, "Materials");
            }

            const string path = dir + "/TerrainVertexColor.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader sh = Shader.Find("ProceduralWorld/VertexColorLit");
                if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
                AssetDatabase.SaveAssets();
            }
            return mat;
        }
    }
}
