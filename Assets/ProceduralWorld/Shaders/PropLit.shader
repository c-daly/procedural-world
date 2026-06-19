Shader "ProceduralWorld/PropLit"
{
    Properties
    {
        _LeafTex ("Leaf", 2D) = "white" {}
        _BarkTex ("Bark", 2D) = "white" {}
        _RockTex ("Rock", 2D) = "grey" {}
        _TexScale ("Texture Scale", Float) = 1.0
        _Tint ("Tint Strength", Range(0,1)) = 0.6
        _Variation ("Color Variation", Range(0,1)) = 0.18
        _BumpStrength ("Bump Strength", Range(0,4)) = 0.6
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
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_LeafTex); SAMPLER(sampler_LeafTex);
            TEXTURE2D(_BarkTex); SAMPLER(sampler_BarkTex);
            TEXTURE2D(_RockTex); SAMPLER(sampler_RockTex);
            float _TexScale, _Tint, _Variation, _BumpStrength, _AmbientScale;

            float hash21(float2 p){ p = frac(p*float2(123.34,345.45)); p += dot(p,p+34.345); return frac(p.x*p.y); }
            float vnoise(float2 p){ float2 i=floor(p),f=frac(p),u=f*f*(3-2*f);
                float a=hash21(i),b=hash21(i+float2(1,0)),c=hash21(i+float2(0,1)),d=hash21(i+float2(1,1));
                return lerp(lerp(a,b,u.x),lerp(c,d,u.x),u.y); }

            float3 Tri(TEXTURE2D_PARAM(tex, smp), float3 wp, float3 wn, float scale)
            {
                float3 n = pow(abs(wn), 4.0); n /= (n.x + n.y + n.z + 1e-4);
                return SAMPLE_TEXTURE2D(tex, smp, wp.zy * scale).rgb * n.x
                     + SAMPLE_TEXTURE2D(tex, smp, wp.xz * scale).rgb * n.y
                     + SAMPLE_TEXTURE2D(tex, smp, wp.xy * scale).rgb * n.z;
            }

            struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; float4 color:COLOR; };
            struct V { float4 positionHCS:SV_POSITION; float3 nWS:TEXCOORD0; float3 pWS:TEXCOORD1; float4 color:COLOR; float fog:TEXCOORD2; };

            V vert (A IN)
            {
                V OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = p.positionCS;
                OUT.pWS = p.positionWS;
                OUT.nWS = GetVertexNormalInputs(IN.normalOS).normalWS;
                OUT.color = IN.color;
                OUT.fog = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            half4 frag (V IN) : SV_Target
            {
                float3 N = normalize(IN.nWS);
                float3 wp = IN.pWS;
                float id = IN.color.a;   // 0 leaf, 0.5 bark, 1 rock

                float3 leaf = Tri(TEXTURE2D_ARGS(_LeafTex, sampler_LeafTex), wp, N, _TexScale);
                float3 bark = Tri(TEXTURE2D_ARGS(_BarkTex, sampler_BarkTex), wp, N, _TexScale * 1.4);
                float3 rock = Tri(TEXTURE2D_ARGS(_RockTex, sampler_RockTex), wp, N, _TexScale * 0.5);
                float3 tex = lerp(leaf, bark, smoothstep(0.25, 0.5, id));
                tex = lerp(tex, rock, smoothstep(0.75, 1.0, id));

                // Tint by the prop's base vertex colour (hue-preserving), keeping texture detail.
                float3 base = IN.color.rgb;
                float mean = max((base.r + base.g + base.b) / 3.0, 1e-3);
                float3 albedo = tex * lerp(float3(1, 1, 1), base / mean, _Tint);

                // Per-prop brightness variation so clones differ.
                float var = vnoise(floor(wp.xz * 0.25));
                albedo *= lerp(1.0 - _Variation, 1.0 + _Variation, var);

                // Bump from albedo luminance (Mikkelsen surface gradient).
                float lum = dot(albedo, float3(0.299, 0.587, 0.114));
                float3 dPdx = ddx(wp), dPdy = ddy(wp);
                float3 r1 = cross(dPdy, N), r2 = cross(N, dPdx);
                float det = dot(dPdx, r1);
                float3 surfGrad = sign(det) * (ddx(lum) * r1 + ddy(lum) * r2);
                N = normalize(abs(det) * N - _BumpStrength * surfGrad);

                float4 sc = TransformWorldToShadowCoord(wp);
                Light L = GetMainLight(sc);
                float ndotl = saturate(dot(N, L.direction));
                float3 direct = albedo * L.color * (ndotl * L.shadowAttenuation);
                float3 ambient = albedo * (SampleSH(N) * _AmbientScale + 0.25);
                float3 col = direct + ambient;
                col = MixFog(col, IN.fog);
                return half4(col, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull Back

            HLSLPROGRAM
            #pragma vertex shadowVert
            #pragma fragment shadowFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
            struct V { float4 positionHCS:SV_POSITION; };
            V shadowVert (A IN)
            {
                V OUT;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 nWS   = TransformObjectToWorldNormal(IN.normalOS);
                float4 pos   = TransformWorldToHClip(ApplyShadowBias(posWS, nWS, _LightDirection));
                #if UNITY_REVERSED_Z
                    pos.z = min(pos.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    pos.z = max(pos.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                OUT.positionHCS = pos;
                return OUT;
            }
            half4 shadowFrag (V IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
