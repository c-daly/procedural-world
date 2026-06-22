# Creature Look — Design (biological near-field bodies)

**Status:** APPROVED design (2026-06-22). Brainstormed + technically pre-verified by a 5-agent workflow (Forward shader, geometry swap, skinned loft, integration + an adversarial loft critique). Thread 1 of `2026-06-22-visual-legibility-research.md`.
**Scope:** Make the ≤N near-field articulated swimmers read as living tissue instead of tinted cube clusters, while keeping guild identity glanceable. Data tier + physics untouched. Built in two phases (A+B then C1) sharing one shader.

## Goal

Near-field creatures look biological: rounded translucent bodies with countershading and rim-light (Phase 1), upgrading to a single continuous skinned body that flexes as the hinges undulate (Phase 2) — a swimming eel/ray, not a chain of blocks.

## Global Constraints (verbatim, carried into the plan)

- **NO git attribution trailers** (user CLAUDE.md). Environment is **not a git repo**; **commit only when the user asks**.
- **URP Forward-ONLY.** `Assets/Settings/PC_RPAsset.asset` has `m_RendererType: 1` (Forward, **not** Forward+). Custom hand-written shaders are **invisible** under Forward+ ([[render-pipeline-forward-only]]). `CreatureLit` clones the proven `VertexColorLit`/`PropLit` ShaderLab skeleton (same `RenderPipeline=UniversalPipeline` tag, same `LightMode"="UniversalForward"` pass, same Core.hlsl+Lighting.hlsl includes). `shader.isSupported` is **not** a sufficient test — the only valid check is play + screenshot under PC_RPAsset.
- **Verify at runtime** (Coplay MCP): `check_compile_errors` → `play_game` → `WarpTo` a creature for a near view → screenshot. No unit-test harness.
- **Serialized fields:** `OceanColony` public dials are serialized in the scene; new fields use code defaults, existing-field default changes are inert.

## Architecture & seams

All changes are rendering-only. Part colliders are already off (`rb.detectCollisions=false`), so the rendered mesh is free to swap without touching physics, drag, mass, or joints.

- **New** `Assets/ProceduralWorld/Shaders/CreatureLit.shader` — Forward URP creature shader; per-instance `_GuildColor` + `_Thickness` via `MaterialPropertyBlock`.
- **New** `Assets/ProceduralWorld/Scripts/Life/CreatureMeshes.cs` — shared unit-sphere mesh + a `MakeSphereGO` helper (Phase 1).
- **New** `Assets/ProceduralWorld/Scripts/Life/CreatureSkin.cs` — the loft → `SkinnedMeshRenderer` builder (Phase 2).
- **Modify** `Life/SwimmerBuilder.cs` (`BuildPart` ~L94, `Paint` ~L132) — sphere mesh + shared `CreatureLit` material; expose a per-part build record for the loft.
- **Modify** `Life/BodyGraph.cs` (`CreatureBuilder.BuildSubtree` ~L302, `Paint`) — same mesh/material swap.
- **Modify** `Life/OceanColony.cs` — `Tint` (~L339) walks `Renderer` (covers MeshRenderer **and** SkinnedMeshRenderer) and sets `_GuildColor`+`_Thickness`; `MakeAvatar` (~L329) builds the skin with a fallback; one-time `Shader.SetGlobalFloat("_SeaLevelY", seaY)`.

---

## Phase 1 — A (organic shader) + B (rounded geometry)

### B — geometry (verified, confidence high)

Unity's primitive **Sphere** mesh has the **same unit bounding box** as the primitive Cube (radius 0.5 → extent ±0.5 = cube edge 1). So scaling the unit sphere by the part's **existing, unchanged `localScale`** produces an ellipsoid inscribed in exactly the box the cube filled — same center, extents, orientation. Segments → fat ellipsoids; thin `Surface` parts (`ey = SurfaceThickness`) → flat ellipsoid **fins**, automatically. Because `localScale` is identical, `mass = sc.x*sc.y*sc.z*density` and `dragArea = sc.x*sc.z` are unchanged; nothing downstream moves.

- **Do not** use `CreatePrimitive(Sphere)` per part (it adds an unwanted `SphereCollider` whose bounds differ from the old `BoxCollider`). Build a **bare** GameObject + `MeshFilter(sharedSphere)` + `MeshRenderer`, no collider. Fetch the shared unit-sphere mesh **once** from a throwaway primitive's `sharedMesh` (destroy the temp GO, never the mesh) and cache it static.
- The `MeshRenderer` is what the per-guild MPB tint targets, so tinting is preserved.
- Note: sphere normals are smooth (not hard cube faces) → creatures read rounder/softer under the same light. Intended.

### A — shader (verified, confidence high; full effect bundle)

`CreatureLit` clones the proven Forward skeleton and layers four cheap per-pixel effects over a per-instance guild base color. **Countershading is a value (lightness) ramp, never a hue/saturation shift**, with a high ambient floor — so the guild hue (drifter green / rifter orange / snow-eater pale) stays readable even on the belly or unlit. `_Thickness` (per-instance) drives translucency: thin `Surface` fins (~0) glow/translucent, solid Segments (~1) opaque.

Key correctness points baked in (from the verification pass):
- `_GuildColor` + `_Thickness` live in the **instancing buffer** (`UNITY_INSTANCING_BUFFER`), **not** `UnityPerMaterial` — putting MPB-overridden props in the CBUFFER causes the "all instances show the material default" bug. With `enableInstancing=true` + one shared material, the many Phase-1 part-spheres GPU-instance into few draws. (MPB *does* exclude a renderer from the SRP batcher; the instancing buffer is the correct per-instance path.)
- `Cull Off` (thin fins are 2-sided) → flip the normal toward the camera using `VFACE` before any normal-based term, or countershading/rim invert on backfaces.
- **DepthOnly** pass included — `PC_RPAsset` has `m_RequireDepthTexture:1`, so URP runs a depth prepass; omitting it can drop the creature from depth (and from the depth-baked water). ShadowCaster uses the standard `ApplyShadowBias` + `UNITY_REVERSED_Z` clamp.
- Depth-fade is driven by **camera distance** (`length(positionWS - _WorldSpaceCameraPos)`) + an optional `_SeaLevelY` water-depth term — **not** `_CameraDepthTexture` ([[water-depth-baked]]: this project's offscreen `cam.Render()` captures lack URP depth/opaque textures).
- Reads only `POSITION` + `NORMAL` (primitive meshes have no vertex-color stream — do not add a `COLOR` semantic).

The canonical shader (the core deliverable):

```hlsl
Shader "ProceduralWorld/CreatureLit"
{
    Properties
    {
        [MainColor] _GuildColor ("Guild Color", Color) = (0.45,0.85,0.55,1)   // per-instance (MPB)
        _Thickness  ("Thickness (0 fin .. 1 body)", Range(0,1)) = 1            // per-instance (MPB)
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
        _FadeStart ("Fade Start (m)", Float) = 35
        _FadeEnd ("Fade End (m)", Float) = 110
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
            float _SeaLevelY;   // global, set once by OceanColony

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
                if (!IS_FRONT_VFACE(face, true, false)) N = -N;          // 2-sided fins
                float3 V = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                float3 albedo = guild.rgb;

                // (a) countershading — value ramp; dark dorsal (N.y>0), pale ventral (N.y<0)
                float dorsal = saturate(N.y), ventral = saturate(-N.y);
                albedo *= (1.0 - _CounterDark * dorsal);
                albedo  = lerp(albedo, _PaleColor.rgb, _CounterPale * ventral * 0.5);

                Light L = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                float wrapNdotL = saturate((dot(N, L.direction) + _Wrap) / (1.0 + _Wrap));
                float3 direct = albedo * L.color * (wrapNdotL * L.shadowAttenuation);
                float translucent = (1.0 - thick);
                float back = pow(saturate(dot(V, -L.direction)), _SSSPower);   // (c) fake SSS through thin parts
                float3 sss = _SSSColor.rgb * L.color * (back * translucent * _SSSStrength * L.shadowAttenuation);
                float3 ambient = albedo * (SampleSH(N) * _AmbientScale + 0.30);  // high floor keeps hue legible
                float3 col = direct + ambient + sss;

                float fres = pow(1.0 - saturate(dot(N, V)), _RimPower);          // (b) fresnel rim
                col += _RimColor.rgb * (fres * _RimStrength * (0.6 + 0.4 * translucent));

                float camDist = length(IN.positionWS - _WorldSpaceCameraPos);    // (d) depth-fade -> gloom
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

### Guild color + thickness (Tint, both phases)

`Tint` walks `Renderer` (the common base of `MeshRenderer` and `SkinnedMeshRenderer`) so it tints Phase 1 **and** Phase 2 the same way. Read-modify-write the MPB so `_Thickness` set at build time survives. `MakeAvatar`'s existing guild-color selection is unchanged — that color now flows into `_GuildColor`. `_Thickness` per-part: thin `Surface` ~0, Segment ~1 (the builder knows the part type at build time; for a skinned body it is per-vertex, see Phase 2). Use `Shader.PropertyToID` for the keys.

---

## Phase 2 — C1 (continuous skinned-loft body)

At spawn, generate **one** `Mesh` lofted along the body graph and bind its vertices to the part rigidbody transforms as bones; add a `SkinnedMeshRenderer` on the root with that mesh + the `CreatureLit` material. The live hinge undulation deforms the skin. Per-part Phase-1 `MeshRenderer`s are disabled on success; on any failure they stay enabled (graceful degrade to Phase 1).

**Loft algorithm:** identify the main **spine**, emit an N-sided ring (8) around each spine part, stitch consecutive rings into a tube; append each non-spine part as its own shape (thin double-sided plate for `Surface` fins, small octahedral blob for branch Segments) skinned to its bone. Bones = the part rigidbody transforms; `rootBone` = the core part (`builds[0]`), **not** the inert Swimmer root (which has no rigidbody and stays at spawn).

To carry topology the loft needs (which `Swimmer.drags` flattens away), `SwimmerBuilder` emits a parallel `List<PartBuild>{ gene, xf, rb, parentIndex, depth, side }` in lockstep with `drags` (thread the parent's index through `BuildPart`).

### Correctness requirements (every one is a fix for a bug the adversarial pass found — these are mandatory, not optional)

1. **Mesh space (the showstopper).** The Swimmer root sits at `e.pos` (e.g. ~(1739, seaY-3, 8696)), **not** the origin — never assume "identity-ish." Author every vertex in **renderer-local** space via `root.InverseTransformPoint(worldPos)`, and set `bindposes[i] = bones[i].worldToLocalMatrix * root.localToWorldMatrix` at bind time. Verts-space and bindpose-space must match or the skin is displaced by ~`e.pos`. **Verification gate:** at the bind frame the skinned body must look identical to the box layout.

2. **Bones carry the part's box scale — author ring geometry from `bone.position + bone.rotation*offset`, NOT `bone.TransformPoint(offset)`** (which multiplies the offset by the part's box dims and flattens a fin's ring to a sliver), with ring radii taken from `gene.size` directly. This is correct **without** restructuring physics: the part's `localScale` is **constant**, so it cancels in the runtime skinning delta `bone.L2W(now)·bone.W2L(bind)` (`T R S · S⁻¹R⁻¹T⁻¹` → pure rotation+translation). Normals therefore transform cleanly too. (If, against expectation, shear/normal artifacts appear, the documented fallback is to insert an unscaled pivot transform per part and bind to that.)

3. **Bounds — bones swim away from the stationary root.** A small fixed `localBounds` false-culls the body within seconds. Default to `smr.updateWhenOffscreen = true` (recomputes bounds from skinned verts each frame; fine at this avatar count). Optimization (later): set `localBounds` each frame from `SwimCenter` relative to root, or parent the SMR transform to track `SwimCenter`.

4. **Spine selection must be axial, not "deepest chain."** The genome has no guaranteed axis, and mirrored children (`side != 0`, two subtrees off the same parent) create equal-depth ties — "deepest/straightest" can loft a tube down a *fin*. Choose the spine by an explicit axial metric (project each child's `attach` onto the parent's local +Z; require the dominant axial child) and **exclude mirror-pair members from spine candidacy**.

5. **Degenerate bodies take the fallback, not a nonsense tube.** A very common genome is root + a few depth-1 mirrored `Surface` fins → a 2-ring tube down a fin. Trigger the fallback when the spine is *meaningless* (fewer than 2 Segment parts on it, or its only child is a Surface fin), not merely when `spine.Count < 2`.

6. **Every vertex gets an explicit, normalized BoneWeight** (`weight0=1, weight1..3=0`, or `0.5/0.5` at a seam). A default (all-zero) `BoneWeight` collapses the vertex to mesh origin (= `e.pos` spike). Assert per-vertex weight sum ≈ 1.

7. **Tint must reach the SkinnedMeshRenderer.** After disabling the per-part `MeshRenderer`s, the old `GetComponentsInChildren<MeshRenderer>()` path no-ops (an SMR is not a MeshRenderer) and bodies lose guild color. `Tint` walks `Renderer` (handled in Phase 1's Tint change), so it tints the SMR. Thickness on a skinned body is **uniform per-creature** via the same MPB `_Thickness` scalar (one SMR = one renderer) — set it to a representative value (e.g. a mid/`bulk`-derived thickness). The shader stays single-variant (reads MPB `_Thickness`); no vertex-channel and no `COLOR` semantic (primitive spheres have no reliable color stream). *Future refinement (only if uniform translucency reads wrong):* bake per-vertex thickness into the skin mesh's UV2 and add a `_SKIN_THICKNESS` shader keyword — explicitly out of scope for this phase.

8. **Lifetime + perf.** Avatars churn as entities cross the near shell, so: **`Destroy` the generated `Mesh` on cull** (destroying the GameObject does not free the Mesh → leak); add **hysteresis** to the near-radius enter/exit so bodies don't rebuild every frame at the boundary; wrap `Build` in try/catch and make the fallback **re-enable** any MeshRenderers it disabled before the SMR was proven valid.

---

## Perf reality & the avatar budget (important, honest framing)

The user wants to **raise `maxAvatars`** (currently 55; code cap 150). This look work helps the **render** side — Phase 1's one shared material lets the part-spheres GPU-instance into few draws; Phase 2 collapses each body's many part-draws into one skinned draw (though each skinned mesh is unique, so no cross-body instancing). **But the avatar cap is governed by *physics*, not rendering:** each body is `sum(parts)` rigidbodies with `solverIterations=12` plus the per-`FixedUpdate` `Swimmer` drag/steer loops, and `MakeAvatar` spawn spikes (`CreatePrimitive` + `AddComponent` + now mesh allocation). Phase 2 keeps every rigidbody/hinge (the bones *are* the part rigidbodies) — so it does **not** by itself remove the physics cost. **Conclusion:** the look work makes a higher cap *cheaper to render*, but materially raising `maxAvatars` is a separate physics effort (fewer bones / simpler joints / a procedural-swim proxy), out of scope here. We will re-measure `maxAvatars` after Phase 1 and again after Phase 2 and raise it as far as physics allows, but should not expect a large jump from rendering alone.

## Verification (runtime, per phase)

1. `check_compile_errors` clean.
2. `play_game`; `OceanColony.WarpTo` flies the player to a creature (and bumps `nearRadius` so a body instantiates) — screenshot a near body.
3. **Phase 1:** confirm rounded ellipsoid bodies + fins, countershading (dark back/pale belly), rim glow, translucent fins, guild colors still distinct, **visible under Forward** (the load-bearing check). fps ≥ prior.
4. **Phase 2:** confirm the body is one continuous skin that flexes while swimming, matches the box layout at spawn (bind-frame gate), does not pop/cull while swimming, keeps guild color, and degrades to Phase-1 ellipsoids for any body that fails the loft. Watch GC/fps as bodies churn.

## File structure

| File | Responsibility |
|---|---|
| `Shaders/CreatureLit.shader` (new) | Forward creature shader; per-instance guild color + thickness; countershade/rim/SSS/depth-fade |
| `Scripts/Life/CreatureMeshes.cs` (new) | shared unit-sphere mesh + bare `MakeSphereGO` (Phase 1) |
| `Scripts/Life/CreatureSkin.cs` (new) | loft → SkinnedMeshRenderer with the 8 correctness requirements (Phase 2) |
| `Scripts/Life/SwimmerBuilder.cs` (mod) | sphere mesh + shared material; emit `PartBuild` records |
| `Scripts/Life/BodyGraph.cs` (mod) | sphere mesh + shared material in `CreatureBuilder` |
| `Scripts/Life/OceanColony.cs` (mod) | `Tint` walks Renderer (guild color + thickness); `MakeAvatar` builds skin + fallback; `_SeaLevelY` global |

## Risks & open items

- **Phase 2 is the engineering risk** (medium confidence). The 8 requirements above neutralize the known failure modes; the bind-frame screenshot gate is the catch-all. If the loft proves fiddly per-graph, Phase 1 already ships the transformative look and Phase 2 degrades to it gracefully.
- **Thickness on skinned bodies** uses a baked vertex channel (req. 7) — slightly more mesh-build work than the MPB scalar.
- We accept that **Phase 2 reduces draws, not physics** — `maxAvatars` is re-tuned empirically, not assumed.
