using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Dev tool: films the glide with a fixed camera framing the whole path, then encodes an animated GIF.
    public class GliderCapture : MonoBehaviour
    {
        const int W = 320, H = 180;
        Camera cam; RenderTexture rt; Transform target; float lastCap; bool done;
        readonly List<Color32[]> frames = new List<Color32[]>();

        void Start()
        {
            var go = new GameObject("CaptureCam");
            cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = 55f; cam.farClipPlane = 600f;
            rt = new RenderTexture(W, H, 24);
        }

        void LateUpdate()
        {
            if (done) return;
            if (target == null) { var g = GameObject.Find("Glider"); if (g != null) target = g.transform; else return; }

            // trailing follow: behind, above, to the side, looking slightly ahead and down
            cam.transform.position = target.position + new Vector3(-7f, 3f, -9f);
            cam.transform.LookAt(target.position + new Vector3(0f, -1f, 3f));

            if (Time.time - lastCap >= 0.22f && frames.Count < 80)
            {
                lastCap = Time.time;
                cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, W, H), 0, 0); tex.Apply();
                frames.Add(tex.GetPixels32());
                RenderTexture.active = prev; cam.targetTexture = null; Destroy(tex);
            }

            if ((target.position.y <= 1.5f && frames.Count > 3) || frames.Count >= 80)
            {
                done = true;
                string path = Path.Combine(Application.dataPath, "..", "Temp", "glide.gif");
                GifEncoder.Write(path, frames, W, H, 8);
                Debug.Log($"[CAP] wrote glide.gif frames={frames.Count} bytes={new FileInfo(path).Length}");
            }
        }
    }
}
