using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEditor;
using UnityEditor.Compilation;
using ProceduralWorld;

public static class CoplayTools
{
    public static string SaveScene()
    {
        UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();
        AssetDatabase.SaveAssets();
        return "Scene + assets saved.";
    }

    public static string DigTest()
    {
        var iw = Object.FindFirstObjectByType<InfiniteWorld>();
        var player = GameObject.Find("Player");
        if (iw == null || player == null) return "no world/player";

        Vector3 fwd = player.transform.forward; fwd.y = 0; fwd.Normalize();
        Vector3 c = player.transform.position + fwd * 8f;
        for (int k = 0; k < 12; k++) iw.ModifyTerrain(c.x, c.z, 5f, -1.3f);

        var go = new GameObject("CoplayTempCam");
        var cam = go.AddComponent<Camera>();
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null) data.renderPostProcessing = true;
        cam.farClipPlane = 3000f;
        cam.transform.position = c + new Vector3(0f, 15f, -16f);
        cam.transform.rotation = Quaternion.Euler(40f, 0f, 0f);
        string r = RenderCam(cam);
        Object.DestroyImmediate(go);
        return r + " dug@" + c;
    }

    public static string WaterShot()
    {
        var iw = Object.FindFirstObjectByType<InfiniteWorld>();
        var player = GameObject.Find("Player");
        if (iw == null || player == null) return "no world/player";
        Vector3 p = player.transform.position;

        Vector3 found = p; bool ok = false;
        for (float r = 10; r < 900 && !ok; r += 8)
            for (int a = 0; a < 24 && !ok; a++)
            {
                float ang = a / 24f * 6.2832f;
                float x = p.x + Mathf.Cos(ang) * r, z = p.z + Mathf.Sin(ang) * r;
                if (iw.Sampler.Sample(x, z).isWater) { found = new Vector3(x, 0, z); ok = true; }
            }
        if (!ok) return "no water found near player";

        Vector3 dir = (found - p); dir.y = 0; dir.Normalize();
        var go = new GameObject("CoplayTempCam");
        var cam = go.AddComponent<Camera>();
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null) { data.renderPostProcessing = true; data.requiresDepthTexture = true; data.requiresColorTexture = true; }
        cam.farClipPlane = 3000f;
        cam.transform.position = found - dir * 25f + Vector3.up * 7f;
        cam.transform.rotation = Quaternion.LookRotation(new Vector3(dir.x, -0.18f, dir.z).normalized);
        string r2 = RenderCam(cam);
        Object.DestroyImmediate(go);
        return r2 + " water@" + found;
    }

    public static string GotoBiome(string args)
    {
        var iw = Object.FindFirstObjectByType<InfiniteWorld>();
        var player = GameObject.Find("Player");
        if (iw == null || player == null) return "no world/player";
        bool jungle = args != null && args.Contains("jungle");
        Vector3 p = player.transform.position;
        for (float r = 60; r < 5000; r += 40)
            for (int a = 0; a < 40; a++)
            {
                float ang = a / 40f * 6.2832f;
                float x = p.x + Mathf.Cos(ang) * r, z = p.z + Mathf.Sin(ang) * r;
                var s = iw.Sampler.Sample(x, z);
                if (s.isWater || s.height < 3 || s.height > 45) continue;
                bool match = jungle ? (s.temperature > 0.62f && s.moisture > 0.6f)
                                    : (s.temperature > 0.6f && s.moisture < 0.3f);
                if (match) { player.transform.position = new Vector3(x, s.height + 3f, z); return $"teleported to {(jungle ? "jungle" : "desert")} @{x:0},{z:0}"; }
            }
        return "biome not found nearby";
    }

    public static string GotoForest()
    {
        var iw = Object.FindFirstObjectByType<InfiniteWorld>();
        var player = GameObject.Find("Player");
        if (iw == null || player == null) return "no world/player";
        Vector3 p = player.transform.position;
        for (float r = 60; r < 6000; r += 40)
            for (int a = 0; a < 40; a++)
            {
                float ang = a / 40f * 6.2832f;
                float x = p.x + Mathf.Cos(ang) * r, z = p.z + Mathf.Sin(ang) * r;
                var s = iw.Sampler.Sample(x, z);
                if (s.isWater || s.height < 5 || s.height > 40) continue;
                if (s.temperature > 0.36f && s.temperature < 0.64f && s.moisture > 0.5f) // temperate wet forest
                { player.transform.position = new Vector3(x, s.height + 3f, z); return $"forest @{x:0},{z:0}"; }
            }
        return "no forest found";
    }

    public static string ShowModel()
    {
        string path = "Assets/ProceduralWorld/Models/palm.glb";
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) return "asset not found/imported: " + path;
        var inst = Object.Instantiate(asset);
        inst.transform.position = Vector3.zero;

        var rends = inst.GetComponentsInChildren<Renderer>();
        if (rends.Length == 0) { Object.DestroyImmediate(inst); return "no renderers in model"; }
        Bounds b = rends[0].bounds;
        foreach (var r in rends) b.Encapsulate(r.bounds);

        var go = new GameObject("CoplayTempCam");
        var cam = go.AddComponent<Camera>();
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null) data.renderPostProcessing = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.55f, 0.65f, 0.8f);
        cam.farClipPlane = 5000f;
        float sz = Mathf.Max(b.size.magnitude, 0.5f);
        cam.transform.position = b.center + new Vector3(sz * 0.4f, b.size.y * 0.25f, -sz * 0.9f);
        cam.transform.LookAt(b.center);

        string r2 = RenderCam(cam);
        Object.DestroyImmediate(go);
        Object.DestroyImmediate(inst);
        return r2 + $" bounds={b.size}";
    }

    public static string Diag()
    {
        var player = GameObject.Find("Player");
        var cam = Camera.main;
        var iw = Object.FindFirstObjectByType<InfiniteWorld>();
        var fpc = Object.FindFirstObjectByType<FirstPersonController>();
        float ground = (iw != null && player != null) ? iw.Sampler.HeightAt(player.transform.position.x, player.transform.position.z) : -999f;
        string camLocal = (cam != null && cam.transform.parent != null) ? cam.transform.localPosition.ToString() : "no-parent/none";
        return $"player={(player ? player.transform.position.ToString() : "null")} " +
               $"cam={(cam ? cam.transform.position.ToString() : "null")} camLocal={camLocal} " +
               $"ground={ground} iw={(iw != null)} fpc={(fpc != null)}";
    }

    public static string Refresh()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        CompilationPipeline.RequestScriptCompilation();
        return "Refresh + recompile requested.";
    }

    // Aerial 3/4 view of the terrain around the player.
    public static string AerialShot()
    {
        var player = GameObject.Find("Player");
        Vector3 p = player ? player.transform.position : Vector3.zero;

        var go = new GameObject("CoplayTempCam");
        var cam = go.AddComponent<Camera>();
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null) data.renderPostProcessing = true;
        cam.farClipPlane = 3000f;
        // Put the sun behind the camera so we view the lit faces of the terrain.
        Vector3 sun = RenderSettings.sun != null ? RenderSettings.sun.transform.forward : Vector3.down;
        Vector3 look = new Vector3(sun.x, -0.28f, sun.z).normalized;
        cam.transform.position = p - look * 210f + Vector3.up * 70f;
        cam.transform.rotation = Quaternion.LookRotation(look);

        string r = RenderCam(cam);
        Object.DestroyImmediate(go);
        return r;
    }

    // Eye-level vista with the sun behind the camera.
    public static string EyeShot()
    {
        var player = GameObject.Find("Player");
        Vector3 p = player ? player.transform.position : Vector3.zero;

        var go = new GameObject("CoplayTempCam");
        var cam = go.AddComponent<Camera>();
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null) data.renderPostProcessing = true;
        cam.farClipPlane = 3000f;

        Vector3 sun = RenderSettings.sun != null ? RenderSettings.sun.transform.forward : Vector3.down;
        Vector3 look = new Vector3(sun.x, -0.06f, sun.z).normalized;
        cam.transform.position = p + Vector3.up * 4f - look * 6f;
        cam.transform.rotation = Quaternion.LookRotation(look);

        string r = RenderCam(cam);
        Object.DestroyImmediate(go);
        return r;
    }

    // Close ground-level shot to inspect surface detail.
    public static string CloseShot()
    {
        var player = GameObject.Find("Player");
        Vector3 p = player ? player.transform.position : Vector3.zero;

        var go = new GameObject("CoplayTempCam");
        var cam = go.AddComponent<Camera>();
        var data = cam.GetUniversalAdditionalCameraData();
        if (data != null) data.renderPostProcessing = true;
        cam.farClipPlane = 3000f;

        Vector3 sun = RenderSettings.sun != null ? RenderSettings.sun.transform.forward : Vector3.down;
        Vector3 look = new Vector3(sun.x, -0.55f, sun.z).normalized;
        cam.transform.position = p + Vector3.up * 2.2f;
        cam.transform.rotation = Quaternion.LookRotation(look);

        string r = RenderCam(cam);
        Object.DestroyImmediate(go);
        return r;
    }

    // Render the main (player) camera to a PNG so the first-person view can be inspected.
    public static string Shot()
    {
        var cam = Camera.main;
        if (cam == null) return "No main camera.";
        return RenderCam(cam);
    }

    static string RenderCam(Camera cam)
    {
        int w = 1280, h = 720;
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
        var prevTarget = cam.targetTexture;
        var prevActive = RenderTexture.active;

        cam.targetTexture = rt;
        cam.Render();

        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();

        cam.targetTexture = prevTarget;
        RenderTexture.active = prevActive;

        var bytes = tex.EncodeToPNG();
        System.IO.File.WriteAllBytes("CoplayShot.png", bytes);

        Object.DestroyImmediate(tex);
        rt.Release();
        Object.DestroyImmediate(rt);

        var p = cam.transform.position;
        return $"shot saved. camPos={p}";
    }
}
