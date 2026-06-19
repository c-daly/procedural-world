Shader "ProceduralWorld/WaterSurface"
{
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.18, 0.45, 0.52, 1)
        _DeepColor ("Deep Color", Color) = (0.02, 0.11, 0.20, 1)
        _DepthFade ("Depth Fade", Float) = 7
        _EdgeFade ("Edge Fade", Float) = 2.0
        _RippleScale ("Ripple Scale", Float) = 0.12
        _RippleSpeed ("Ripple Speed", Float) = 0.35
        _RippleStrength ("Ripple Strength", Float) = 0.22
        _Refraction ("Refraction", Float) = 0.03
        _FoamColor ("Foam Color", Color) = (0.92, 0.96, 0.98, 1)
        _FoamWidth ("Foam Width", Float) = 2.2
        _FoamSpeed ("Foam Speed", Float) = 0.5
        _SpecPower ("Specular Power", Float) = 500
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float4 _ShallowColor, _DeepColor, _FoamColor;
            float _DepthFade, _EdgeFade, _RippleScale, _RippleSpeed, _RippleStrength, _Refraction;
            float _FoamWidth, _FoamSpeed, _SpecPower;

            float hash21(float2 p){ p = frac(p*float2(123.34,345.45)); p += dot(p,p+34.345); return frac(p.x*p.y); }
            float vnoise(float2 p){ float2 i=floor(p),f=frac(p),u=f*f*(3-2*f);
                float a=hash21(i),b=hash21(i+float2(1,0)),c=hash21(i+float2(0,1)),d=hash21(i+float2(1,1));
                return lerp(lerp(a,b,u.x),lerp(c,d,u.x),u.y); }

            struct A { float4 positionOS:POSITION; };
            struct V { float4 positionHCS:SV_POSITION; float3 wp:TEXCOORD0; float4 sp:TEXCOORD1; float fog:TEXCOORD2; };

            V vert (A IN)
            {
                V OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = p.positionCS;
                OUT.wp = p.positionWS;
                OUT.sp = ComputeScreenPos(p.positionCS);
                OUT.fog = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            // Animated ripple normal from scrolling value noise.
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
                float2 suv = IN.sp.xy / IN.sp.w;

                float sceneRaw = SampleSceneDepth(suv);
                float sceneEye = LinearEyeDepth(sceneRaw, _ZBufferParams);
                float surfEye = IN.sp.w;
                float waterDepth = max(0.0, sceneEye - surfEye);

                float3 N = RippleNormal(IN.wp.xz * _RippleScale);
                float3 V = normalize(GetCameraPositionWS() - IN.wp);

                // Refracted view of the lakebed through the surface.
                float2 refr = suv + N.xz * _Refraction;
                float refrRaw = SampleSceneDepth(refr);
                if (LinearEyeDepth(refrRaw, _ZBufferParams) < surfEye) refr = suv; // don't refract objects in front
                float3 bottom = SampleSceneColor(refr).rgb;

                float3 depthCol = lerp(_ShallowColor.rgb, _DeepColor.rgb, saturate(waterDepth / _DepthFade));
                float murk = saturate(waterDepth / (_DepthFade * 1.3));
                float3 body = lerp(bottom, depthCol, murk * 0.85 + 0.15);

                // Fresnel sky reflection.
                float fres = pow(1.0 - saturate(dot(N, V)), 5.0);
                float3 sky = lerp(unity_FogColor.rgb, float3(0.55, 0.7, 0.95), 0.4);
                float3 col = lerp(body, sky, saturate(fres * 0.8 + 0.05));

                // Sun specular glint.
                Light L = GetMainLight();
                float3 H = normalize(L.direction + V);
                float spec = pow(saturate(dot(N, H)), _SpecPower);
                col += spec * L.color * 3.0;

                // Shore foam (sea only — calm lakes set width 0): bright animated band + edge crest.
                float shoreF = _FoamWidth > 0.01 ? saturate(1.0 - waterDepth / _FoamWidth) : 0.0;
                float ft = _Time.y * _FoamSpeed;
                float fn = vnoise(IN.wp.xz * 0.6 + ft) * 0.6 + vnoise(IN.wp.xz * 1.7 - ft * 1.2) * 0.4;
                float foam = smoothstep(0.30, 0.75, shoreF) * (0.55 + 0.45 * fn);  // broken band
                foam = max(foam, smoothstep(0.82, 1.0, shoreF));                    // bright crest at the edge
                foam = saturate(foam);
                col = lerp(col, _FoamColor.rgb, foam);

                float alpha = saturate(waterDepth / _EdgeFade);     // transparent at the shoreline
                alpha = max(alpha, fres * 0.6);
                alpha = max(alpha, foam);                            // foam stays opaque
                col = MixFog(col, IN.fog);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
