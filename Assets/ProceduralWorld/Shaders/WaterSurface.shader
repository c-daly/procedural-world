Shader "ProceduralWorld/WaterSurface"
{
    // Depth is BAKED into the mesh (uv.x = water depth, uv.y = sea flag) so the shader never relies
    // on the camera depth texture (which is unavailable in some render/capture paths). Sea and lake
    // looks are selected by the baked sea flag; foam is a sea-only shore effect.
    Properties
    {
        _SeaShallow  ("Sea Shallow", Color)  = (0.13, 0.40, 0.50, 1)
        _SeaDeep     ("Sea Deep", Color)     = (0.02, 0.09, 0.22, 1)
        _LakeShallow ("Lake Shallow", Color) = (0.24, 0.47, 0.46, 1)
        _LakeDeep    ("Lake Deep", Color)    = (0.05, 0.20, 0.24, 1)
        _DepthFade   ("Depth Fade", Float)   = 8
        _EdgeFade    ("Edge Fade", Float)    = 1.5
        _RippleScale ("Ripple Scale", Float) = 0.10
        _RippleSpeed ("Ripple Speed", Float) = 0.35
        _RippleStrength ("Ripple Strength", Float) = 0.25
        _FoamColor   ("Foam Color", Color)   = (0.95, 0.98, 1.0, 1)
        _FoamWidth   ("Foam Width", Float)   = 6
        _FoamSpeed   ("Foam Speed", Float)   = 0.6
        _SpecPower   ("Specular Power", Float) = 400
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        LOD 200

        Pass
        {
            Name "Water"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float4 _SeaShallow, _SeaDeep, _LakeShallow, _LakeDeep, _FoamColor;
            float _DepthFade, _EdgeFade, _RippleScale, _RippleSpeed, _RippleStrength, _FoamWidth, _FoamSpeed, _SpecPower;

            float hash21(float2 p){ p = frac(p*float2(123.34,345.45)); p += dot(p,p+34.345); return frac(p.x*p.y); }
            float vnoise(float2 p){ float2 i=floor(p),f=frac(p),u=f*f*(3-2*f);
                float a=hash21(i),b=hash21(i+float2(1,0)),c=hash21(i+float2(0,1)),d=hash21(i+float2(1,1));
                return lerp(lerp(a,b,u.x),lerp(c,d,u.x),u.y); }

            struct A { float4 positionOS:POSITION; float2 uv:TEXCOORD0; };
            struct V { float4 positionHCS:SV_POSITION; float3 wp:TEXCOORD0; float2 uv:TEXCOORD1; float fog:TEXCOORD2; };

            V vert (A IN)
            {
                V OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = p.positionCS;
                OUT.wp = p.positionWS;
                OUT.uv = IN.uv;                       // x = baked depth, y = sea flag
                OUT.fog = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            float3 RippleNormal(float2 uv)
            {
                float t = _Time.y * _RippleSpeed;
                float2 e = float2(0.04, 0);
                float hL = vnoise(uv - e.xy + t) + vnoise((uv - e.xy) * 1.9 - t * 1.3);
                float hR = vnoise(uv + e.xy + t) + vnoise((uv + e.xy) * 1.9 - t * 1.3);
                float hD = vnoise(uv - e.yx + t) + vnoise((uv - e.yx) * 1.9 - t * 1.3);
                float hU = vnoise(uv + e.yx + t) + vnoise((uv + e.yx) * 1.9 - t * 1.3);
                return normalize(float3((hL - hR) * _RippleStrength, 1, (hD - hU) * _RippleStrength));
            }

            half4 frag (V IN) : SV_Target
            {
                float depth = max(IN.uv.x, 0.0);     // baked water depth (surface - bed)
                float isSea = saturate(IN.uv.y);

                float3 N  = RippleNormal(IN.wp.xz * _RippleScale);
                float3 Vd = normalize(GetCameraPositionWS() - IN.wp);

                float3 shallow = lerp(_LakeShallow.rgb, _SeaShallow.rgb, isSea);
                float3 deep    = lerp(_LakeDeep.rgb,    _SeaDeep.rgb,    isSea);
                float3 col = lerp(shallow, deep, saturate(depth / _DepthFade));

                // Fresnel sky reflection.
                float fres = pow(1.0 - saturate(dot(N, Vd)), 5.0);
                float3 sky = lerp(unity_FogColor.rgb, float3(0.55, 0.7, 0.95), 0.4);
                col = lerp(col, sky, saturate(fres * 0.7 + 0.04));

                // Sun specular glint.
                Light L = GetMainLight();
                float3 H = normalize(L.direction + Vd);
                col += pow(saturate(dot(N, H)), _SpecPower) * L.color * 3.0;

                // Shore foam (sea only — lakes pass _FoamWidth 0 and/or sea flag 0).
                float foam = 0.0;
                if (_FoamWidth > 0.01)
                {
                    float shoreF = saturate(1.0 - depth / _FoamWidth);
                    float ft = _Time.y * _FoamSpeed;
                    float fn = vnoise(IN.wp.xz * 0.6 + ft) * 0.6 + vnoise(IN.wp.xz * 1.7 - ft * 1.2) * 0.4;
                    foam = smoothstep(0.30, 0.75, shoreF) * (0.55 + 0.45 * fn);
                    foam = max(foam, smoothstep(0.82, 1.0, shoreF));
                    foam = saturate(foam) * isSea;
                    col = lerp(col, _FoamColor.rgb, foam);
                }

                float alpha = saturate(depth / _EdgeFade);   // transparent at the shoreline
                alpha = max(alpha, fres * 0.5);
                alpha = max(alpha, foam);
                col = MixFog(col, IN.fog);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
