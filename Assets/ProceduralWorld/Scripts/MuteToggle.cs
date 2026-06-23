using UnityEngine;
using UnityEngine.InputSystem;

namespace ProceduralWorld
{
    // Quick global audio mute -- press M to toggle. Auto-spawns at runtime (RuntimeInitializeOnLoadMethod),
    // so it needs no scene wiring; it just works on the next Play. Mutes via AudioListener.volume (audio keeps
    // running, silently), so unmuting is instant and click-free.
    public class MuteToggle : MonoBehaviour
    {
        bool muted;
        GUIStyle style;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Spawn()
        {
            var go = new GameObject("MuteToggle");
            DontDestroyOnLoad(go);
            go.AddComponent<MuteToggle>();
            AudioListener.volume = 1f;   // start unmuted regardless of any stale editor value
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.mKey.wasPressedThisFrame)
            {
                muted = !muted;
                AudioListener.volume = muted ? 0f : 1f;
            }
        }

        void OnGUI()
        {
            if (!muted) return;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 18 };
                style.normal.textColor = Color.white;
            }
            GUI.Label(new Rect(12f, 12f, 260f, 26f), "<b>MUTED</b>  <color=#9aa6b2>(M to unmute)</color>", style);
        }
    }
}
