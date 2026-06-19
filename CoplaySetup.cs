using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using System.Text;
using ProceduralWorld;

public static class CoplaySetup
{
    static Material LoadOrCreateMat(string path, Shader shader)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
        else if (m.shader != shader) m.shader = shader;
        return m;
    }

    public static string Atmosphere()
    {
        var sb = new StringBuilder();

        // Force-reimport the terrain shader + material so edits aren't variant-cached.
        AssetDatabase.ImportAsset("Assets/ProceduralWorld/Shaders/VertexColorLit.shader", ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset("Assets/ProceduralWorld/Materials/TerrainVertexColor.mat", ImportAssetOptions.ForceUpdate);

        // Assign the generated terrain textures to the material.
        var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/ProceduralWorld/Materials/TerrainVertexColor.mat");
        if (mat != null)
        {
            mat.SetTexture("_GrassTex",   AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/grass.png"));
            mat.SetTexture("_RockTex",    AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/rock.png"));
            mat.SetTexture("_SnowTex",    AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/snow.png"));
            mat.SetTexture("_SandTex",    AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/sand.png"));
            mat.SetTexture("_SavannaTex", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/savanna.png"));
            mat.SetTexture("_JungleTex",  AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/jungle.png"));
            mat.SetTexture("_TundraTex",  AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/tundra.png"));
            EditorUtility.SetDirty(mat);
            sb.AppendLine("Textures assigned.");
        }
        else sb.AppendLine("Terrain material not found for texture assign.");

        // ---- Prop (3D, vertex-coloured) + grass billboard + water materials ----
        var propShader = Shader.Find("ProceduralWorld/PropLit");
        var treeShader = Shader.Find("ProceduralWorld/TreeCutout");
        var waterShader = Shader.Find("ProceduralWorld/WaterSurface");

        Material prop = propShader != null ? LoadOrCreateMat("Assets/ProceduralWorld/Materials/Props.mat", propShader) : null;
        if (prop != null)
        {
            prop.SetTexture("_LeafTex", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/leaf.png"));
            prop.SetTexture("_BarkTex", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/bark.png"));
            prop.SetTexture("_RockTex", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/rock.png"));
            EditorUtility.SetDirty(prop);
        }

        Material grass = null;
        if (treeShader != null)
        {
            grass = LoadOrCreateMat("Assets/ProceduralWorld/Materials/GrassTuft.mat", treeShader);
            grass.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ProceduralWorld/Textures/grasstuft.png"));
            EditorUtility.SetDirty(grass);
        }

        Material water = waterShader != null ? LoadOrCreateMat("Assets/ProceduralWorld/Materials/Water.mat", waterShader) : null;
        if (water != null) EditorUtility.SetDirty(water);

        var iw = Object.FindFirstObjectByType<InfiniteWorld>();
        if (iw != null)
        {
            iw.propMaterial = prop;
            iw.grassMaterial = grass;
            iw.waterMaterial = water;
            // oak.glb came back untextured (Meshy limit) — skip it; temperate falls back to pine.
            iw.oakModel   = null;
            iw.pineModel  = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ProceduralWorld/Models/pine.glb");
            iw.palmModel  = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ProceduralWorld/Models/palm.glb");
            iw.birchModel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/ProceduralWorld/Models/birch.glb");
            iw.enableTrees = true;
            EditorUtility.SetDirty(iw);
            sb.AppendLine("Prop + grass + water materials assigned.");
        }
        else sb.AppendLine("No InfiniteWorld to assign materials.");

        // ---- Sun ----
        Light sun = null;
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
            if (l.type == LightType.Directional) { sun = l; break; }
        if (sun == null)
        {
            var go = new GameObject("Directional Light");
            sun = go.AddComponent<Light>();
            sun.type = LightType.Directional;
        }
        sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        sun.color = new Color(1.0f, 0.96f, 0.88f);
        sun.intensity = 1.75f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.5f;
        RenderSettings.sun = sun;
        sb.AppendLine("Sun set.");

        // ---- Procedural sky ----
        var skyShader = Shader.Find("Skybox/Procedural");
        if (skyShader != null)
        {
            var sky = new Material(skyShader);
            sky.SetFloat("_SunSize", 0.04f);
            sky.SetFloat("_SunSizeConvergence", 5f);
            sky.SetFloat("_AtmosphereThickness", 1.0f);
            sky.SetColor("_SkyTint", new Color(0.42f, 0.54f, 0.72f));
            sky.SetColor("_GroundColor", new Color(0.24f, 0.26f, 0.24f));
            sky.SetFloat("_Exposure", 1.1f);
            AssetDatabase.CreateAsset(sky, "Assets/ProceduralWorld/Sky.mat");
            RenderSettings.skybox = sky;
            sb.AppendLine("Procedural sky assigned.");
        }
        else sb.AppendLine("Skybox/Procedural not found.");

        // ---- Ambient from sky ----
        RenderSettings.ambientMode = AmbientMode.Skybox;
        RenderSettings.ambientIntensity = 1.15f;
        DynamicGI.UpdateEnvironment();

        // ---- Fog ----
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.0009f;
        RenderSettings.fogColor = new Color(0.74f, 0.81f, 0.88f);
        sb.AppendLine("Fog set.");

        // ---- Post-processing volume ----
        VolumeProfile profile = null;
        var existing = Object.FindFirstObjectByType<Volume>();
        if (existing != null && existing.sharedProfile != null)
            profile = existing.sharedProfile;
        else
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, "Assets/ProceduralWorld/PostProfile.asset");
            var go = new GameObject("Global Volume");
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = profile;
        }

        if (!profile.TryGet<Tonemapping>(out var tone)) tone = profile.Add<Tonemapping>(true);
        tone.active = true; tone.mode.overrideState = true; tone.mode.value = TonemappingMode.Neutral;

        if (!profile.TryGet<ColorAdjustments>(out var ca)) ca = profile.Add<ColorAdjustments>(true);
        ca.active = true;
        ca.postExposure.overrideState = true; ca.postExposure.value = 0.15f;
        ca.contrast.overrideState = true; ca.contrast.value = 13f;
        ca.saturation.overrideState = true; ca.saturation.value = 28f;

        if (!profile.TryGet<Bloom>(out var bloom)) bloom = profile.Add<Bloom>(true);
        bloom.active = true;
        bloom.intensity.overrideState = true; bloom.intensity.value = 0.18f;
        bloom.threshold.overrideState = true; bloom.threshold.value = 1.4f;

        if (!profile.TryGet<Vignette>(out var vig)) vig = profile.Add<Vignette>(true);
        vig.active = true;
        vig.intensity.overrideState = true; vig.intensity.value = 0.28f;
        vig.smoothness.overrideState = true; vig.smoothness.value = 0.4f;

        EditorUtility.SetDirty(profile);
        sb.AppendLine("Post-processing configured.");

        // ---- Ensure camera renders post ----
        var cam = Camera.main;
        if (cam != null)
        {
            var data = cam.GetUniversalAdditionalCameraData();
            if (data != null)
            {
                data.renderPostProcessing = true;
                data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                data.requiresDepthTexture = true;   // water reads scene depth
                data.requiresColorTexture = true;   // water refraction reads the opaque texture
            }
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, 1200f);
            sb.AppendLine("Camera post enabled.");
        }

        AssetDatabase.SaveAssets();
        return sb.ToString();
    }
}
