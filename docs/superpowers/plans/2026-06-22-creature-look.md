# Creature Look Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax. Design: `docs/superpowers/specs/2026-06-22-creature-look-design.md`.

**Goal:** Make the near-field articulated swimmers read as living tissue — Phase 1: rounded ellipsoid bodies + an organic Forward shader (countershading, rim, fake SSS, depth-fade); Phase 2: one continuous skinned body lofted along the part graph that flexes as the hinges undulate.

**Architecture:** Rendering-only changes layered on the existing LOD ecology. Part colliders are already off, so the rendered mesh swaps freely without touching physics/drag/mass/joints. A new `CreatureLit` Forward shader (per-instance `_GuildColor`/`_Thickness` via MaterialPropertyBlock), a shared unit-sphere mesh, and a loft→`SkinnedMeshRenderer` builder. Phase 2 degrades gracefully to Phase 1 on any per-body loft failure.

**Tech Stack:** Unity C#, URP **Forward** (hand-written ShaderLab/HLSL), `SkinnedMeshRenderer` + GPU skinning, IMGUI-free.

## Global Constraints

- **NO git attribution trailers** (user CLAUDE.md). Environment is **not a git repo**; **commit only when the user asks** — the per-task "checkpoint" notes are verified stopping points, not commits.
- **URP Forward-ONLY:** `Assets/Settings/PC_RPAsset.asset` `m_RendererType: 1`. Custom shaders are invisible under Forward+ ([[render-pipeline-forward-only]]). `CreatureLit` clones the proven `VertexColorLit`/`PropLit` Forward skeleton. `shader.isSupported` is NOT a valid test — only play + screenshot under PC_RPAsset proves visibility.
- **Verify at runtime** via Coplay MCP: `check_compile_errors` → `play_game` → `OceanColony.WarpTo` a creature → screenshot. No unit-test harness; each task's "verification" is compile + (where visual) play+screenshot, mirroring this project's established flow.
- **Serialized fields:** `OceanColony` public dials are serialized in the scene; new fields use code defaults, existing-field default changes are inert.
- **Per-instance MPB props (`_GuildColor`,`_Thickness`) MUST live in the shader's instancing buffer**, never `UnityPerMaterial` (else all instances show the material default).

## File structure

| File | Responsibility | Task |
|---|---|---|
| `Assets/ProceduralWorld/Shaders/CreatureLit.shader` (new) | Forward creature shader; countershade/rim/SSS/depth-fade; per-instance color+thickness | 1 |
| `Assets/ProceduralWorld/Scripts/Life/CreatureMeshes.cs` (new) | shared unit-sphere mesh + bare `MakeSphereGO` | 2 |
| `Assets/ProceduralWorld/Scripts/Life/SwimmerBuilder.cs` (mod) | sphere mesh + shared material; emit `PartBuild` records | 3 |
| `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs` (mod) | `Tint` (Renderer walk, color+thickness); `_SeaLevelY`; `MakeAvatar` skin wiring; cull mesh-free; hysteresis | 4,7 |
| `Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs` (mod) | sphere mesh + shared material in `CreatureBuilder` | 5 |
| `Assets/ProceduralWorld/Scripts/Life/CreatureSkin.cs` (new) | loft → SkinnedMeshRenderer with the 8 correctness requirements | 6 |

---

## Task 1: CreatureLit Forward shader

**Files:** Create `Assets/ProceduralWorld/Shaders/CreatureLit.shader`.

**Interfaces — Produces:** shader `"ProceduralWorld/CreatureLit"` with per-instance `_GuildColor` (Color) + `_Thickness` (float).

- [ ] **Step 1: Create the shader file** with exactly this content (cloned from the proven `VertexColorLit`/`PropLit` Forward skeleton; the four effects layered in `frag`):

```hlsl
Shader "ProceduralWorld/CreatureLit"
{
    Properties
    {
        [MainColor] _GuildColor ("Guild Color", Color) = (0.45,0.85,0.55,1)
        _Thickness  ("Thickness (0 fin .. 1 body)", Range(0,1)) = 1
        _CounterDark ("Dorsal Darken", Range(0,1)) = 0.55
        _CounterPale ("Ventral Lighten", Range(0,2)) = 0.85
        _PaleColor   ("Ventral Tint", Color) = (0.85,0.90,0.95,1)
        _RimColor ("Rim Color", Color) = (0.55,0.85,1.0,1)
        _RimPower ("Rim Power", Range(0.5,8)) = 3.0
        _RimStrength ("Rim Strength", Range(0,4)) = 1.2
        _SSSColor ("SSS Color", Color) = (1.0,0.55,0.45,1)
        _Wrap ("Wrap Diffuse", Range(0,1)) = 0.5
        _SSSPower ("SSS Back Power", Range(1,16)) = 4.0
        _SSSStrength ("SSS Strength", Range(0,4)) = 1.5
        _GloomColor ("Gloom Color", Color) = (0.03,0.10,0.16,1)
        _FadeStart ("Fade Start (m)", Float) = 30
        _FadeEnd ("Fade End (m)", Float) = 75
        _DepthFadeMax ("Max Gloom Mix", Range(0,1)) = 0.85
        _AmbientScale ("Ambient Scale", Range(0,2)) = 1.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        LOD 200
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _PaleColor, _RimColor, _SSSColor, _GloomColor;
                float  _CounterDark, _CounterPale, _RimPower, _RimStrength;
                float  _Wrap, _SSSPower, _SSSStrength;
                float  _FadeStart, _FadeEnd, _DepthFadeMax, _AmbientScale;
            CBUFFER_END
            float _SeaLevelY;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _GuildColor)
                UNITY_DEFINE_INSTANCED_PROP(float,  _Thickness)
            UNITY_INSTANCING_BUFFER_END(Props)

            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionHCS:SV_POSITION; float3 normalWS:TEXCOORD0; float3 positionWS:TEXCOORD1; float fogFactor:TEXCOORD2; UNITY_VERTEX_INPUT_INSTANCE_ID };

            Varyings vert (Attributes IN)
            {
                Varyings OUT; UNITY_SETUP_INSTANCE_ID(IN); UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs   n = GetVertexNormalInputs(IN.normalOS);
                OUT.positionHCS = p.positionCS; OUT.positionWS = p.positionWS;
                OUT.normalWS = n.normalWS; OUT.fogFactor = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            half4 frag (Varyings IN, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                float4 guild = UNITY_ACCESS_INSTANCED_PROP(Props, _GuildColor);
                float  thick = UNITY_ACCESS_INSTANCED_PROP(Props, _Thickness);
                float3 N = normalize(IN.normalWS);
                if (!IS_FRONT_VFACE(face, true, false)) N = -N;
                float3 V = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                float3 albedo = guild.rgb;

                float dorsal = saturate(N.y), ventral = saturate(-N.y);
                albedo *= (1.0 - _CounterDark * dorsal);
                albedo  = lerp(albedo, _PaleColor.rgb, _CounterPale * ventral * 0.5);

                Light L = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                float wrapNdotL = saturate((dot(N, L.direction) + _Wrap) / (1.0 + _Wrap));
                float3 direct = albedo * L.color * (wrapNdotL * L.shadowAttenuation);
                float translucent = (1.0 - thick);
                float back = pow(saturate(dot(V, -L.direction)), _SSSPower);
                float3 sss = _SSSColor.rgb * L.color * (back * translucent * _SSSStrength * L.shadowAttenuation);
                float3 ambient = albedo * (SampleSH(N) * _AmbientScale + 0.30);
                float3 col = direct + ambient + sss;

                float fres = pow(1.0 - saturate(dot(N, V)), _RimPower);
                col += _RimColor.rgb * (fres * _RimStrength * (0.6 + 0.4 * translucent));

                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);
                float distF = saturate((camDist - _FadeStart) / max(1e-3, _FadeEnd - _FadeStart));
                float waterDepth = saturate((_SeaLevelY - IN.positionWS.y) / max(1e-3, _FadeEnd));
                col = lerp(col, _GloomColor.rgb, saturate(max(distF, waterDepth * 0.5)) * _DepthFadeMax);

                col = MixFog(col, IN.fogFactor);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
        Pass { Name "ShadowCaster" Tags{"LightMode"="ShadowCaster"} ZWrite On ZTest LEqual ColorMask 0 Cull Off
            HLSLPROGRAM
            #pragma vertex sv
            #pragma fragment sf
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            struct A{float4 p:POSITION;float3 n:NORMAL;UNITY_VERTEX_INPUT_INSTANCE_ID}; struct V{float4 p:SV_POSITION;};
            V sv(A IN){V o;UNITY_SETUP_INSTANCE_ID(IN);float3 w=TransformObjectToWorld(IN.p.xyz);float3 nw=TransformObjectToWorldNormal(IN.n);
                float4 c=TransformWorldToHClip(ApplyShadowBias(w,nw,_LightDirection));
                #if UNITY_REVERSED_Z
                    c.z=min(c.z,UNITY_NEAR_CLIP_VALUE);
                #else
                    c.z=max(c.z,UNITY_NEAR_CLIP_VALUE);
                #endif
                o.p=c;return o;}
            half4 sf(V IN):SV_Target{return 0;}
            ENDHLSL
        }
        Pass { Name "DepthOnly" Tags{"LightMode"="DepthOnly"} ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma vertex dv
            #pragma fragment df
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A{float4 p:POSITION;UNITY_VERTEX_INPUT_INSTANCE_ID}; struct V{float4 p:SV_POSITION;};
            V dv(A IN){V o;UNITY_SETUP_INSTANCE_ID(IN);o.p=TransformObjectToHClip(IN.p.xyz);return o;}
            half4 df(V IN):SV_Target{return 0;}
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
```

- [ ] **Step 2: Verify it compiles.** Coplay `check_compile_errors` → clean (shader errors surface here after import). Then via `execute_script` a one-liner confirming the shader resolved: `Debug.Log("CREATURELIT " + (Shader.Find("ProceduralWorld/CreatureLit") != null));` → logs `CREATURELIT True`. (Visibility under Forward is proven in Task 4 with real geometry — `isSupported` alone is not trustworthy here.)

- [ ] **Step 3 (checkpoint):** shader imports clean and resolves by name.

---

## Task 2: Shared unit-sphere mesh helper

**Files:** Create `Assets/ProceduralWorld/Scripts/Life/CreatureMeshes.cs`.

**Interfaces — Produces:** `ProceduralWorld.Life.CreatureMeshes.UnitSphere` (Mesh), `CreatureMeshes.MakeSphereGO(string)` (bare GameObject + MeshFilter(sphere) + MeshRenderer, no collider).

- [ ] **Step 1: Create the file:**

```csharp
using UnityEngine;

namespace ProceduralWorld.Life
{
    // The primitive Sphere mesh is a unit-diameter sphere (bounds [-0.5,+0.5]^3) -- the SAME unit box as
    // the primitive Cube. So scaling it by a part's existing localScale yields the ellipsoid inscribed in
    // exactly the box the cube filled (same centre/extents/orientation): no mass/drag/transform change.
    static class CreatureMeshes
    {
        static Mesh _unitSphere;
        public static Mesh UnitSphere
        {
            get
            {
                if (_unitSphere == null)
                {
                    var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    _unitSphere = tmp.GetComponent<MeshFilter>().sharedMesh;   // shared built-in; never Destroy the mesh
                    if (Application.isPlaying) Object.Destroy(tmp); else Object.DestroyImmediate(tmp);
                }
                return _unitSphere;
            }
        }

        // Bare render part: GameObject + MeshFilter(shared sphere) + MeshRenderer. NO collider
        // (CreatePrimitive would add one). Caller sets transform + localScale + material.
        public static GameObject MakeSphereGO(string name)
        {
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = UnitSphere;
            go.AddComponent<MeshRenderer>();
            return go;
        }
    }
}
```

- [ ] **Step 2: Verify.** `check_compile_errors` → clean.

- [ ] **Step 3 (checkpoint).**

---

## Task 3: SwimmerBuilder — ellipsoid mesh, shared material, build records

**Files:** Modify `Assets/ProceduralWorld/Scripts/Life/SwimmerBuilder.cs`.

**Interfaces — Produces:** `ProceduralWorld.Life.PartBuild` struct; `Swimmer.builds` (`List<PartBuild>`) populated in depth-first build order (consumed by Task 6).

- [ ] **Step 1: Read `SwimmerBuilder.cs`** to confirm the current `BuildPart` signature, the `Paint` method (the `_mat` dictionary + `Shader.Find("Universal Render Pipeline/Lit")`), the `Swimmer` class (its `drags` list), the `CreatePrimitive(PrimitiveType.Cube)` line, and the children-recursion loop (incl. the mirror branch). Confirm `PartType` lives in `BodyGraph.cs` and `PartGene` has `type`, `size`, `attach`.

- [ ] **Step 2: Add the `PartBuild` struct + a `builds` list on `Swimmer`.** At the top of the `Swimmer` class (next to `drags`):

```csharp
        public readonly System.Collections.Generic.List<PartBuild> builds = new System.Collections.Generic.List<PartBuild>();
```

And, in the same file (outside the `Swimmer` class, inside the namespace), define the record:

```csharp
    // One per developed part, captured in lockstep with Swimmer.drags. Carries the graph topology the
    // skinned loft needs (drags flattens it away). parentIndex == -1 for the root part.
    public struct PartBuild
    {
        public PartGene gene; public Transform xf; public Rigidbody rb;
        public int parentIndex; public int depth; public float side;
    }
```

- [ ] **Step 3: Swap the cube for the shared ellipsoid + use the shared CreatureLit material.** Replace `var go = GameObject.CreatePrimitive(PrimitiveType.Cube);` with `var go = CreatureMeshes.MakeSphereGO("Part");` (the following `SetParent`/`SetPositionAndRotation`/`ey`/`localScale`/`Paint` lines stay verbatim — `localScale` is unchanged so `rb.mass`, `drags.Add` area, and the hinge are untouched). Replace the `Paint` method body + its `_mat` dictionary with a single shared material:

```csharp
        static Material _creatureMat;
        static void Paint(GameObject go, Color _ignored)   // colour now comes from OceanColony.Tint via MPB
        {
            if (_creatureMat == null)
            {
                var sh = Shader.Find("ProceduralWorld/CreatureLit") ?? Shader.Find("Universal Render Pipeline/Lit");
                _creatureMat = new Material(sh) { enableInstancing = true };   // one shared mat -> GPU-instanced parts
            }
            go.GetComponent<Renderer>().sharedMaterial = _creatureMat;
        }
```

- [ ] **Step 4: Thread `parentIndex` and emit the record.** Add an `int parentIndex` parameter to `BuildPart` (the initial call passes `-1`). Immediately after the existing `ctx.sw.drags.Add(...)`, capture the index and push the record (keep it adjacent to `drags.Add` so `drags[i]`↔`builds[i]` stay aligned):

```csharp
            int myIndex = ctx.sw.builds.Count;
            ctx.sw.builds.Add(new PartBuild { gene = p, xf = go.transform, rb = rb, parentIndex = parentIndex, depth = depth, side = side });
```

In the children-recursion loop (both the normal and the mirror branch), pass `myIndex` as each child's `parentIndex`.

- [ ] **Step 5: Verify.** `check_compile_errors` → clean. (Visual is verified in Task 4 once `Tint` feeds the new shader.)

- [ ] **Step 6 (checkpoint):** compiles; `Swimmer.builds` populated.

---

## Task 4: OceanColony Tint + sea-level global → PHASE 1 visual

**Files:** Modify `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`.

**Interfaces — Consumes:** the CreatureLit shader (`_GuildColor`,`_Thickness`,`_SeaLevelY`). **Produces:** `CreatureMat()` (shared material) for Task 7.

- [ ] **Step 1: Replace `Tint` (L339-344)** so it walks `Renderer` (covers MeshRenderer AND, in Phase 2, SkinnedMeshRenderer), sets `_GuildColor`, and a per-renderer `_Thickness` inferred from the part's flatness. Read-modify-write the MPB:

```csharp
        static readonly int ID_GuildColor = Shader.PropertyToID("_GuildColor");
        static readonly int ID_Thickness  = Shader.PropertyToID("_Thickness");

        void Tint(GameObject go, Color c)
        {
            var mpb = new MaterialPropertyBlock();
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                r.GetPropertyBlock(mpb);
                mpb.SetColor(ID_GuildColor, c);
                mpb.SetFloat(ID_Thickness, ThicknessOf(r));
                r.SetPropertyBlock(mpb);
                mpb.Clear();
            }
        }

        // Thin Surface plates read as translucent fins (~0); chunky Segments are opaque (~1).
        // A skinned body is uniform per-creature (one renderer) -> default solid.
        static float ThicknessOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer) return 1f;
            Vector3 s = r.transform.localScale;
            float footprint = Mathf.Max(0.001f, 0.5f * (Mathf.Abs(s.x) + Mathf.Abs(s.z)));
            return Mathf.Clamp01(Mathf.InverseLerp(0.12f, 0.6f, Mathf.Abs(s.y) / footprint));
        }
```

- [ ] **Step 2: Add the shared-material helper + the sea-level global.** Add near `MakeAvatar`:

```csharp
        static Material _creatureMat;
        static Material CreatureMat()
        {
            if (_creatureMat == null)
            {
                var sh = Shader.Find("ProceduralWorld/CreatureLit") ?? Shader.Find("Universal Render Pipeline/Lit");
                _creatureMat = new Material(sh) { enableInstancing = true };
            }
            return _creatureMat;
        }
```

In `Start` (or `SeedColony`, wherever `seaY` is assigned), once after `seaY` is known:

```csharp
            Shader.SetGlobalFloat("_SeaLevelY", seaY);
```

- [ ] **Step 3: Compile.** `check_compile_errors` → clean.

- [ ] **Step 4: PHASE 1 visual verification.** `play_game`; let it seed; `execute_script` calling `OceanColony.WarpTo(...)` (or trigger a warp) to fly the player among creatures so avatars instantiate. Screenshot a near body. Confirm:
  - Bodies are **rounded ellipsoids** (segments) with **flat fins** (Surface parts), not cubes.
  - **Countershading** (darker back, paler belly), **rim glow** on silhouettes, **translucent fins**, gloom fade with distance.
  - **Guild colors still distinct** (drifter green / rifter orange / snow-eater pale).
  - **Visible under Forward** (the load-bearing check) — bodies are not invisible/magenta.
  - fps ≥ prior (`[LIFE] ... fps`).

- [ ] **Step 5 (checkpoint):** Phase 1 look shipped.

---

## Task 5: BodyGraph CreatureBuilder — ellipsoid mesh + shared material

**Files:** Modify `Assets/ProceduralWorld/Scripts/Life/BodyGraph.cs`.

- [ ] **Step 1: Read `BodyGraph.cs`** `CreatureBuilder.BuildSubtree` (the `CreatePrimitive(PrimitiveType.Cube)` line + its `SetParent`/`ey`/`localScale`/`Paint`/`sc`/mass/AeroSurface) and its `Paint` method. (Note: if `CreatureBuilder` is not exercised by the ocean sim — the near-field avatars use `SwimmerBuilder` — this task is consistency-only; verify by compile.)

- [ ] **Step 2: Swap the cube for the shared ellipsoid.** Replace `var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);` with `var cube = CreatureMeshes.MakeSphereGO(p.type.ToString());`. The following `SetParent`/`ey`/`localScale`/`Paint`/`sc`/mass/`AeroSurface` lines stay verbatim (identical `localScale` → identical mass/aero).

- [ ] **Step 3: Replace `CreatureBuilder.Paint`** with the shared-material version (same as Task 3 Step 3):

```csharp
        static Material _creatureMat;
        static void Paint(GameObject go, Color _ignored)
        {
            if (_creatureMat == null)
            {
                var sh = Shader.Find("ProceduralWorld/CreatureLit") ?? Shader.Find("Universal Render Pipeline/Lit");
                _creatureMat = new Material(sh) { enableInstancing = true };
            }
            go.GetComponent<Renderer>().sharedMaterial = _creatureMat;
        }
```

- [ ] **Step 4: Verify.** `check_compile_errors` → clean. If `CreatureBuilder` output is visible anywhere in-sim, screenshot to confirm ellipsoids; otherwise compile-clean is the deliverable.

- [ ] **Step 5 (checkpoint).**

---

## Task 6: CreatureSkin — loft → SkinnedMeshRenderer (Phase 2 core)

**Files:** Create `Assets/ProceduralWorld/Scripts/Life/CreatureSkin.cs`.

**Interfaces — Consumes:** `Swimmer.builds` (`List<PartBuild>`), the part transforms. **Produces:** `CreatureSkin.Build(List<PartBuild>, Transform root, Material, out SkinnedMeshRenderer)` → `true` (skin built) / `false` (caller keeps Phase-1 meshes).

This is the engineering-risk task. Every numbered comment below corresponds to a bug the adversarial review found; do not drop them.

- [ ] **Step 1: Create the file:**

```csharp
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralWorld.Life
{
    // Builds ONE skinned mesh lofted along the body graph, bones = the part rigidbody transforms, so the
    // live hinge undulation deforms a continuous skin. Returns false (caller keeps the per-part ellipsoids)
    // on any degenerate graph or failure.
    public static class CreatureSkin
    {
        const int RING = 8;
        const int MaxVerts = 4000;

        public static bool Build(List<PartBuild> builds, Transform root, Material mat, out SkinnedMeshRenderer smr)
        {
            smr = null;
            if (builds == null || builds.Count < 2) return false;
            try
            {
                int n = builds.Count;
                var bones = new Transform[n];
                var bind  = new Matrix4x4[n];
                Matrix4x4 meshL2W = root.localToWorldMatrix;   // req 1: real root pose (NOT identity); verts authored in this space
                for (int i = 0; i < n; i++) { bones[i] = builds[i].rb.transform; bind[i] = bones[i].worldToLocalMatrix * meshL2W; }

                var spine = AxialSpine(builds);                 // req 4
                int segOnSpine = 0; foreach (int s in spine) if (builds[s].gene.type == PartType.Segment) segOnSpine++;
                if (spine.Count < 2 || segOnSpine < 2) return false;   // req 5: degenerate -> fallback, not a nonsense tube
                var onSpine = new HashSet<int>(spine);

                var verts = new List<Vector3>(); var norms = new List<Vector3>();
                var tris  = new List<int>();      var wts   = new List<BoneWeight>();

                int prevRing = -1;
                for (int s = 0; s < spine.Count; s++)
                {
                    int bi = spine[s]; var bt = bones[bi]; var g = builds[bi].gene;
                    float rx = Mathf.Max(0.06f, g.size.x * 0.5f);
                    float ry = Mathf.Max(0.06f, (g.type == PartType.Surface ? 0.06f : g.size.y) * 0.5f);
                    int ringStart = verts.Count;
                    for (int k = 0; k < RING; k++)
                    {
                        float a = (k / (float)RING) * Mathf.PI * 2f;
                        Vector3 lp = new Vector3(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry, 0f);
                        Vector3 wp = bt.position + bt.rotation * lp;        // req 2: position+rotation only (NO TransformPoint -> no part-scale double-apply; the constant scale cancels in the runtime skinning delta)
                        verts.Add(root.InverseTransformPoint(wp));
                        Vector3 wn = bt.rotation * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                        norms.Add(root.InverseTransformDirection(wn).normalized);
                        wts.Add(W1(bi));                                    // req 6: explicit weight 1
                    }
                    if (prevRing >= 0) Stitch(tris, prevRing, ringStart, RING);
                    prevRing = ringStart;
                }

                for (int i = 0; i < n; i++)
                {
                    if (onSpine.Contains(i)) continue;
                    var g = builds[i].gene;
                    if (g.type == PartType.Surface) Plate(i, bones[i], root, g, verts, norms, tris, wts);
                    else                            Blob (i, bones[i], root, g, verts, norms, tris, wts);
                    if (verts.Count > MaxVerts) break;
                }
                if (tris.Count < 3) return false;

                var mesh = new Mesh { name = "CreatureSkin" };
                mesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetTriangles(tris, 0);
                mesh.boneWeights = wts.ToArray(); mesh.bindposes = bind;
                mesh.RecalculateBounds();

                smr = root.gameObject.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh; smr.bones = bones; smr.rootBone = bones[0]; smr.sharedMaterial = mat;
                smr.updateWhenOffscreen = true;   // req 3: bones swim away from the stationary root -> recompute bounds, don't false-cull
                return true;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"CreatureSkin failed -> per-part fallback: {ex.Message}");
                if (smr != null) { Object.Destroy(smr); smr = null; }
                return false;
            }
        }

        static BoneWeight W1(int i) => new BoneWeight { boneIndex0 = i, weight0 = 1f };

        // req 4: an axial chain of Segments from the root, skipping mirror twins (side<0) and lateral fins.
        static List<int> AxialSpine(List<PartBuild> b)
        {
            var kids = new List<int>[b.Count];
            for (int i = 0; i < b.Count; i++) kids[i] = new List<int>();
            for (int i = 0; i < b.Count; i++) if (b[i].parentIndex >= 0) kids[b[i].parentIndex].Add(i);
            var chain = new List<int> { 0 }; var seen = new HashSet<int> { 0 }; int cur = 0;
            while (true)
            {
                int next = -1; float best = 0.12f;
                foreach (int c in kids[cur])
                {
                    if (seen.Contains(c)) continue;
                    var g = b[c].gene;
                    if (g.type != PartType.Segment) continue;   // spine = segments only
                    if (b[c].side < 0f) continue;               // keep one of a mirror pair
                    float axial = Mathf.Abs(g.attach.z);        // forward alignment along parent +Z
                    if (axial > best) { best = axial; next = c; }
                }
                if (next < 0) break;
                chain.Add(next); seen.Add(next); cur = next;
            }
            return chain;
        }

        static void Stitch(List<int> t, int a, int c, int ring)
        {
            for (int k = 0; k < ring; k++)
            {
                int k1 = (k + 1) % ring; int a0 = a + k, a1 = a + k1, c0 = c + k, c1 = c + k1;
                t.Add(a0); t.Add(c0); t.Add(a1); t.Add(a1); t.Add(c0); t.Add(c1);
            }
        }

        // thin double-sided fin plate in the bone's local x/z plane.
        static void Plate(int bi, Transform bt, Transform root, PartGene g, List<Vector3> v, List<Vector3> nrm, List<int> t, List<BoneWeight> w)
        {
            float hx = Mathf.Max(0.1f, g.size.x) * 0.5f, hz = Mathf.Max(0.1f, g.size.z) * 0.5f;
            Vector3[] q = { new Vector3(-hx,0,-hz), new Vector3(hx,0,-hz), new Vector3(hx,0,hz), new Vector3(-hx,0,hz) };
            int b0 = v.Count;
            foreach (var lp in q)
            {
                v.Add(root.InverseTransformPoint(bt.position + bt.rotation * lp));
                nrm.Add(root.InverseTransformDirection(bt.rotation * Vector3.up).normalized);
                w.Add(W1(bi));
            }
            t.Add(b0); t.Add(b0+1); t.Add(b0+2); t.Add(b0); t.Add(b0+2); t.Add(b0+3);
            t.Add(b0); t.Add(b0+2); t.Add(b0+1); t.Add(b0); t.Add(b0+3); t.Add(b0+2);   // back face (double-sided)
        }

        // crude 6-vert octahedron for a branch Segment.
        static void Blob(int bi, Transform bt, Transform root, PartGene g, List<Vector3> v, List<Vector3> nrm, List<int> t, List<BoneWeight> w)
        {
            float rx = Mathf.Max(0.08f, g.size.x*0.5f), ry = Mathf.Max(0.08f, g.size.y*0.5f), rz = Mathf.Max(0.1f, g.size.z*0.5f);
            Vector3[] p = { new Vector3(0,0,rz), new Vector3(0,0,-rz), new Vector3(rx,0,0), new Vector3(-rx,0,0), new Vector3(0,ry,0), new Vector3(0,-ry,0) };
            int b0 = v.Count;
            foreach (var lp in p)
            {
                v.Add(root.InverseTransformPoint(bt.position + bt.rotation * lp));
                nrm.Add(root.InverseTransformDirection(bt.rotation * lp.normalized).normalized);
                w.Add(W1(bi));
            }
            int[] f = { 0,4,2, 2,4,1, 1,4,3, 3,4,0, 0,2,5, 2,1,5, 1,3,5, 3,0,5 };
            foreach (int idx in f) t.Add(b0 + idx);
        }
    }
}
```

- [ ] **Step 2: Verify.** `check_compile_errors` → clean. (Confirm `PartGene` exposes `type`/`size`/`attach`; adjust field names if Step 1-read of `BodyGraph.cs` differs.)

- [ ] **Step 3 (checkpoint):** loft builder compiles; not yet wired.

---

## Task 7: Wire the skin into MakeAvatar + cull/hysteresis → PHASE 2 visual

**Files:** Modify `Assets/ProceduralWorld/Scripts/Life/OceanColony.cs`.

- [ ] **Step 1: Wire `MakeAvatar` (L329-337)** to build the skin, disabling the per-part `MeshRenderer`s on success (Tint then tints the SMR via the Renderer walk; on failure the per-part ellipsoids stay and Tint tints them):

```csharp
        Swimmer MakeAvatar(Ent e)
        {
            var go = SwimmerBuilder.Develop(e.genome, e.pos, 1f, out var sw);
            go.name = e.vent ? "Rifter~" : (TrophyOf(e) == 2 ? "Snow~" : "Drifter~");
            go.transform.SetParent(transform, true);
            Color col = e.vent ? new Color(1f, 0.5f, 0.2f) : (TrophyOf(e) == 2 ? new Color(0.82f, 0.85f, 0.92f) : new Color(0.45f, 0.85f, 0.55f));
            if (CreatureSkin.Build(sw.builds, go.transform, CreatureMat(), out _))
                foreach (var mr in go.GetComponentsInChildren<MeshRenderer>()) mr.enabled = false;   // hide phase-1 boxes; SMR replaces them
            Tint(go, col);   // walks Renderer -> tints the SMR (or the per-part meshes on fallback)
            return sw;
        }
```

- [ ] **Step 2: Free the generated mesh on cull (req 8).** In the cull loop (L233-235) Destroy the SkinnedMeshRenderer's runtime mesh before destroying the GameObject (destroying the GO does not free the Mesh asset → leak):

```csharp
                    var id = toCull[i]; var sw = avatars[id];
                    if (sw != null)
                    {
                        var smr = sw.GetComponentInChildren<SkinnedMeshRenderer>();
                        if (smr != null && smr.sharedMesh != null) Destroy(smr.sharedMesh);
                        Destroy(sw.gameObject);
                    }
                    avatars.Remove(id);
```

- [ ] **Step 3: Add near-shell hysteresis (req 8)** so bodies don't rebuild every frame at the boundary. Replace the near-selection (L215-225) `r2`/loop so avatars are ADDED within `nearRadius` but KEPT until `nearRadius*1.15`:

```csharp
            Vector3 center = viewer.position;
            float addR2 = nearRadius * nearRadius;
            float keepR2 = (nearRadius * 1.15f) * (nearRadius * 1.15f);

            nearIds.Clear();
            for (int i = 0; i < pop.Count; i++)
            {
                var e = pop[i];
                float d2 = (e.pos - center).sqrMagnitude;
                if (d2 >= keepR2) continue;                 // outside the keep band
                nearIds.Add(e.id);                          // keep set (hysteresis)
                if (avatars.TryGetValue(e.id, out var sw)) { if (sw != null) { e.pos = SwimCenter(sw); float over = e.pos.y - (seaY - 1f); if (over > 0f) { for (int k = 0; k < sw.drags.Count; k++) if (sw.drags[k].rb != null) sw.drags[k].rb.position -= new Vector3(0f, over, 0f); e.pos.y = seaY - 1f; } sw.desiredHeading = FoodHeading(e); sw.waterVel = CurrentVel(e.pos); } }
                else if (d2 < addR2 && avatars.Count < maxAvatars) avatars[e.id] = MakeAvatar(e);   // only ADD within the inner radius
            }
```

(The cull block at L227-237 is unchanged — it already culls anything not in `nearIds`, i.e. beyond the keep radius.)

- [ ] **Step 4: Compile.** `check_compile_errors` → clean.

- [ ] **Step 5: PHASE 2 visual verification.** `play_game`; warp among creatures. Screenshot near bodies and confirm:
  - Each body is **one continuous skin** that **flexes** as it swims (not a chain of separate blobs).
  - **Bind-frame match:** a just-spawned body's skin sits where its parts are (no displacement by ~`e.pos`, no origin spikes) — if bodies appear thousands of units away or with spikes to one point, the mesh-space/bone-weight reqs (1/6) are violated.
  - **No cull-pop:** a body does not vanish while swimming within range (req 3).
  - **Guild color** preserved on the skinned bodies (req 7).
  - **Graceful fallback:** bodies whose graph fails the loft still render as Phase-1 ellipsoids (look for both styles coexisting; check the log for `CreatureSkin failed` warnings — occasional is fine).
  - Watch fps and GC as bodies churn at the shell (`[LIFE] ... fps`); confirm no steady mesh leak (memory stable over a few minutes).

- [ ] **Step 6 (checkpoint):** Phase 2 continuous bodies live, with fallback + no leak.

---

## Self-Review

**Spec coverage:** Phase 1 A (shader) → Task 1; B (ellipsoids) → Tasks 2,3,5; guild color/thickness Tint → Task 4. Phase 2 C1 loft → Task 6; MakeAvatar wiring + fallback → Task 7. The 8 loft correctness requirements: req 1 (mesh space) Task 6 Step 1 + Task 7 Step 5 gate; req 2 (no TransformPoint) Task 6; req 3 (bounds/updateWhenOffscreen) Task 6; req 4 (axial spine) Task 6 `AxialSpine`; req 5 (degenerate fallback) Task 6; req 6 (bone weights) Task 6 `W1`; req 7 (Tint reaches SMR) Task 4 Renderer walk + Task 7; req 8 (mesh-free + hysteresis) Task 7 Steps 2-3. Perf reality (physics-bound cap) — verification watches fps/GC, no maxAvatars change is assumed. ✓

**Placeholder scan:** no TBD/TODO; every code step has full code; verification steps are concrete (Coplay calls + what to look for). The only "read first" steps (Task 3 Step 1, Task 5 Step 1, Task 6 Step 2 field-name check) exist because line drift is possible since the verification workflow read those files — they precede concrete edits, not replace them. ✓

**Type consistency:** `PartBuild`{gene,xf,rb,parentIndex,depth,side} defined Task 3, consumed Task 6. `Swimmer.builds` produced Task 3, consumed Task 7 (`CreatureSkin.Build(sw.builds, ...)`). `CreatureMeshes.MakeSphereGO` produced Task 2, used Tasks 3,5. `CreatureMat()` produced Task 4, used Task 7. Shader props `_GuildColor`/`_Thickness`/`_SeaLevelY` consistent across shader (Task 1), Tint (Task 4), global (Task 4). `CreatureSkin.Build(List<PartBuild>, Transform, Material, out SkinnedMeshRenderer)` signature matches its call in Task 7. ✓

**Risk notes:** Task 6/7 is the risk; the bind-frame screenshot gate (Task 7 Step 5) catches the showstopper class (mesh-space, weights). If the loft is fiddly per-graph, Phase 1 (Tasks 1-5) already ships the transformative look and Phase 2 degrades to it. `PartGene` field names (`type`/`size`/`attach`/mirror `side`) are assumed from the verification read of `BodyGraph.cs`/`SwimmerBuilder.cs`; the read-first steps confirm them before editing.
