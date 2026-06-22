Shader "ProceduralWorld/CreatureLit"
{
    Properties
    {
        [MainColor] _GuildColor ("Guild Color", Color) = (0.45,0.85,0.55,1)
        _Thickness  ("Thickness (0 fin .. 1 body)", Range(0,1)) = 1
        _Highlight  ("Selection Highlight", Range(0,1)) = 0
        _CounterDark ("Dorsal Darken", Range(0,1)) = 0.55
        _CounterPale ("Ventral Lighten", Range(0,2)) = 0.5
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

            // _GuildColor / _Thickness are per-renderer via MaterialPropertyBlock. They live in
            // UnityPerMaterial (NOT an instancing buffer) so the MPB override always applies -- the
            // instancing-buffer path only delivers the override when GPU instancing actually kicks in,
            // else every creature reads the material default. Those renderers drop out of SRP batching;
            // that's fine here (a few hundred part-draws; physics, not draw count, is the cap).
            CBUFFER_START(UnityPerMaterial)
                float4 _GuildColor;
                float  _Thickness;
                float  _Highlight;
                float4 _PaleColor, _RimColor, _SSSColor, _GloomColor;
                float  _CounterDark, _CounterPale, _RimPower, _RimStrength;
                float  _Wrap, _SSSPower, _SSSStrength;
                float  _FadeStart, _FadeEnd, _DepthFadeMax, _AmbientScale;
            CBUFFER_END
            float _SeaLevelY;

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
                float  thick = _Thickness;
                float3 N = normalize(IN.normalWS);
                if (!IS_FRONT_VFACE(face, true, false)) N = -N;
                float3 V = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                float3 albedo = _GuildColor.rgb;

                // Countershading as a hue-preserving VALUE ramp: bright belly, dark back -- keeps the
                // guild hue legible while giving the classic pelagic dark-top / pale-underside read.
                float up = saturate(N.y * 0.5 + 0.5);                 // 0 belly .. 1 back
                albedo *= lerp(1.0 + _CounterPale, 1.0 - _CounterDark, up);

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
                col = lerp(col, _GloomColor.rgb, distF * _DepthFadeMax);   // fade DISTANT creatures; absolute-depth gloom is fog/UnderwaterTint's job

                col += float3(0.35, 0.7, 1.1) * (_Highlight * (0.6 + fres * 1.6));   // selection glow on the body (survives the gloom fade)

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
