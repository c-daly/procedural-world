using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using static ProceduralWorld.Life.TraitSchema;

namespace ProceduralWorld.Life
{
    // What the inspector reads from the colony. Small + read-mostly: the population to scan/pick from, the
    // viewer (camera) transform + nearRadius for proximity, the pickRadius dial, avatar membership/highlight,
    // and the naming/sense helpers for the readout. No simulation rng, no Ent mutation.
    internal interface IInspectorHost
    {
        List<Ent> Pop { get; }
        Transform Viewer { get; }
        float NearRadius { get; }
        float PickRadius { get; }
        bool HasAvatar(int id);
        void SetHighlight(int id);
        string FullNameOf(Ent e);
        string SeesBy(Ent e);
    }

    // The on-screen creature inspector: hold Left Alt to free the cursor and click the nearest visible
    // creature to read its evolved trait profile. Moved out of OceanColony 2026-06-27 (A0 inert extraction,
    // sibling of ColonyAvatars/Warper). PURE presentation + input -- draws no simulation rng and mutates no
    // Ent, so the [LIFE] census (and the golden master) is unaffected. Reads colony state via IInspectorHost.
    internal class ColonyInspector
    {
        readonly IInspectorHost _host;
        Ent _picked;
        bool _inspecting;
        FirstPersonController _fpc;
        GUIStyle _style;

        public ColonyInspector(IInspectorHost host) { _host = host; }

        // Hold Left Alt: free the cursor (disable the FPC) and turn the mouse into a pointer that picks the
        // nearest creature on screen. Called every Update from the host.
        public void Tick()
        {
            var kb = Keyboard.current; var ms = Mouse.current;
            if (kb == null || ms == null) return;
            if (kb.leftAltKey.wasPressedThisFrame)   // toggle inspect mode (frees the cursor)
            {
                _inspecting = !_inspecting;
                if (_fpc == null) _fpc = Object.FindFirstObjectByType<FirstPersonController>();
                if (_fpc != null) _fpc.enabled = !_inspecting;
                Cursor.lockState = _inspecting ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = _inspecting;
                if (!_inspecting) _picked = null;
            }
            if (_inspecting)
            {
                if (ms.leftButton.wasPressedThisFrame)
                    _picked = PickNearest(ms.position.ReadValue());   // on a creature -> select; empty water -> null (deselect)
                else if (_picked != null && !StillPickable(_picked)) _picked = null;   // selection died or swam out of range
            }
            // glow the selected creature's body (clears the previously-highlighted one)
            _host.SetHighlight((_inspecting && _picked != null) ? _picked.id : -1);
        }

        bool StillPickable(Ent e)
        {
            var viewer = _host.Viewer;
            if (e == null || viewer == null) return false;
            float nr = _host.NearRadius;
            if ((e.pos - viewer.position).sqrMagnitude >= nr * nr) return false;
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++) if (pop[i] == e) return true;
            return false;
        }

        Ent PickNearest(Vector2 screenPos)
        {
            var cam = Camera.main; if (cam == null) return null;
            var viewer = _host.Viewer;
            Vector3 center = viewer != null ? viewer.position : cam.transform.position;
            float nr = _host.NearRadius;
            float r2 = nr * nr, pr = Mathf.Max(_host.PickRadius, 130f), bestD = pr * pr; Ent best = null;
            var pop = _host.Pop;
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                if (!_host.HasAvatar(e.id)) continue;          // only pick VISIBLE creatures (those with a body), not data-only records
                if ((e.pos - center).sqrMagnitude >= r2) continue;
                Vector3 sp = cam.WorldToScreenPoint(e.pos);
                if (sp.z <= 0f) continue;
                float dd = (new Vector2(sp.x, sp.y) - screenPos).sqrMagnitude;
                if (dd < bestD) { bestD = dd; best = e; }
            }
            return best;
        }

        // The inspect modal. Called every OnGUI from the host.
        public void DrawGUI()
        {
            if (!_inspecting) return;
            GUI.depth = -100;   // draw the inspect modal above the other HUD panels
            int fs = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 30f), 24, 46);
            if (_style == null || _style.fontSize != fs)
            {
                _style = new GUIStyle(GUI.skin.box) { richText = true, alignment = TextAnchor.UpperLeft, fontSize = fs, padding = new RectOffset(14, 14, 12, 12) };
                _style.normal.textColor = Color.white;
            }
            GUI.Label(new Rect(12, Screen.height - 30, 680, 26), "<b>INSPECT</b>  click a creature to select · click water to clear · Alt toggles / flies", _style);
            if (_picked == null) return;
            var cam = Camera.main; if (cam == null) return;
            Vector3 sp = cam.WorldToScreenPoint(_picked.pos);
            if (sp.z <= 0f) return;                  // selected creature is behind the camera
            float guiY = Screen.height - sp.y;       // GUI space (y down)
            float box = Mathf.Clamp(1200f / sp.z, 30f, 180f);   // approx on-screen size, for panel placement (body is highlighted via the shader)
            var e = _picked;
            string diet = e.carnivory > 0.66f ? "apex predator" : e.carnivory > 0.25f ? "omnivore" : "grazer";
            string body =
                $"<b>{_host.FullNameOf(e)}</b>\n" +
                $"gen {e.gen}   {(e.vent ? "rifter" : "drifter")} · {diet}   energy {e.energy:F1}   mass {e.mass:F2}   hull {(e.integrity * 100f):F0}%\n" +
                $"density {e.density:F1} ({(e.density < 3.4f ? "buoyant" : e.density > 5f ? "dense" : "neutral")})\n" +
                $"{Narrative.Describe(e.eff, e.vent)}\n" +
                $"met {e.eff[F_Met]:F2}  feed {e.eff[F_Feed]:F2}  loco {e.eff[F_Loco]:F2}  det {e.eff[F_Detritus]:F2}\n" +
                $"mouth {e.mouth:F2}  bulk {e.bulk:F2}  mass {e.mass:F2}  parts {e.parts}\n" +
                $"crack {e.eff[F_Crack]:F2}  detox {e.eff[F_Detox]:F2}  press {e.eff[F_Press]:F2}\n" +
                $"baro {e.eff[F_Baro]:F2}  carnivory {e.carnivory:F2}\n" +
                $"senses ({_host.SeesBy(e)}) — eye {e.eff[F_Sense]:F2} nose {e.eff[F_Smell]:F2} line {e.eff[F_Lateral]:F2} spark {e.eff[F_Electro]:F2}";
            var content = new GUIContent(body);
            Vector2 sz = _style.CalcSize(content);
            // Place the panel in the roomy quadrant AWAY from the creature (never over it); solid opaque backing so it reads over the busy 3D scene.
            float gx = sp.x < Screen.width * 0.5f ? sp.x + box * 0.5f + 12f : sp.x - box * 0.5f - 12f - sz.x;
            gx = Mathf.Clamp(gx, 6f, Screen.width - sz.x - 6f);
            float gy = guiY < Screen.height * 0.5f ? guiY + 12f : guiY - 12f - sz.y;
            gy = Mathf.Clamp(gy, 6f, Screen.height - sz.y - 6f);
            var insPrev = GUI.color; GUI.color = new Color(0.04f, 0.06f, 0.09f, 0.98f);
            GUI.DrawTexture(new Rect(gx - 4f, gy - 4f, sz.x + 8f, sz.y + 8f), Texture2D.whiteTexture);   // opaque backing -> readable over the scene
            GUI.color = insPrev;
            GUI.Label(new Rect(gx, gy, sz.x, sz.y), content, _style);
        }
    }
}
