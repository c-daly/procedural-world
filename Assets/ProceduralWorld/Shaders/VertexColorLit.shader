Shader "ProceduralWorld/VertexColorLit"
{
    Properties
    {
        _GrassTex ("Grass", 2D)     = "white" {}
        _SavannaTex ("Savanna", 2D) = "white" {}
        _JungleTex ("Jungle", 2D)   = "white" {}
        _SandTex ("Sand", 2D)       = "white" {}
        _TundraTex ("Tundra", 2D)   = "white" {}
        _RockTex ("Rock", 2D)       = "grey" {}
        _RockTex2 ("Rock 2 (blend)", 2D) = "grey" {}
        _SnowTex ("Snow", 2D)       = "white" {}
        _TexScale ("Texture Scale", Float) = 0.18
        _Warp ("UV Warp", Float) = 9
        _SnowLine ("Snow Line", Float) = 72
        _SnowLatScale ("Snow Latitude Drop", Float) = 62
        _SnowSeasonScale ("Snow Season Drop", Float) = 55
        _RockSlope ("Rock Slope", Range(0,1)) = 0.42
        _AmbientScale ("Ambient Scale", Range(0,2)) = 1.0
        _BumpStrength ("Bump Strength", Range(0,4)) = 1.2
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_GrassTex);   SAMPLER(sampler_GrassTex);
            TEXTURE2D(_SavannaTex); SAMPLER(sampler_SavannaTex);
            TEXTURE2D(_JungleTex);  SAMPLER(sampler_JungleTex);
            TEXTURE2D(_SandTex);    SAMPLER(sampler_SandTex);
            TEXTURE2D(_TundraTex);  SAMPLER(sampler_TundraTex);
            TEXTURE2D(_RockTex);    SAMPLER(sampler_RockTex);
            TEXTURE2D(_RockTex2);   SAMPLER(sampler_RockTex2);
            TEXTURE2D(_SnowTex);    SAMPLER(sampler_SnowTex);
            float _TexScale, _Warp, _SnowLine, _RockSlope, _AmbientScale, _BumpStrength;
            float _SnowLatScale, _SnowSeasonScale;
            float _SeasonPhase, _SeasonAmp, _EquatorZ;   // globals, set by Atmosphere

            float hash21(float2 p){ p = frac(p*float2(123.34,345.45)); p += dot(p,p+34.345); return frac(p.x*p.y); }
            float vnoise(float2 p){ float2 i=floor(p),f=frac(p),u=f*f*(3-2*f);
                float a=hash21(i),b=hash21(i+float2(1,0)),c=hash21(i+float2(0,1)),d=hash21(i+float2(1,1));
                return lerp(lerp(a,b,u.x),lerp(c,d,u.x),u.y); }

            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float4 color:COLOR; };
            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS    : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float4 color       : COLOR;
                float  fogFactor   : TEXCOORD2;
            };

            Varyings vert (Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs p = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs   n = GetVertexNormalInputs(IN.normalOS);
                OUT.positionHCS = p.positionCS;
                OUT.positionWS  = p.positionWS;
                OUT.normalWS    = n.normalWS;
                OUT.color       = IN.color;
                OUT.fogFactor   = ComputeFogFactor(p.positionCS.z);
                return OUT;
            }

            float3 TriSample(TEXTURE2D_PARAM(tex, samp), float s, float3 p, float3 n)
            {
                return SAMPLE_TEXTURE2D(tex, samp, p.zy * s).rgb * n.x
                     + SAMPLE_TEXTURE2D(tex, samp, p.xz * s).rgb * n.y
                     + SAMPLE_TEXTURE2D(tex, samp, p.xy * s).rgb * n.z;
            }
            float3 TriRock(float3 p, float3 wn)
            {
                float3 n = pow(abs(wn), 4.0); n /= (n.x + n.y + n.z + 1e-4);
                float s = _TexScale * 0.5;
                // Primary rock, sampled at two scales to soften its own repeat.
                float3 a = TriSample(TEXTURE2D_ARGS(_RockTex, sampler_RockTex), s, p, n) * 0.6
                         + TriSample(TEXTURE2D_ARGS(_RockTex, sampler_RockTex), s * 0.34, p, n) * 0.4;
                // A second, different rock texture.
                float3 b = TriSample(TEXTURE2D_ARGS(_RockTex2, sampler_RockTex2), s * 0.78, p, n);
                // Large-scale noise makes the two rock types meander across the cliff, so the
                // eye never locks onto a single repeating tile.
                float mask = smoothstep(0.32, 0.68, vnoise(p.xz * 0.006) * 0.6 + vnoise(p.zy * 0.013) * 0.4);
                return lerp(a, b, mask);
            }

            half4 frag (Varyings IN) : SV_Target
            {
                float3 N = normalize(IN.normalWS);
                float3 wp = IN.positionWS;
                float temp = IN.color.r, moist = IN.color.g;
                float h = wp.y;
                float slope = 1.0 - saturate(N.y);

                // Domain-warped top-projection UV (kills grid tiling).
                float2 w = (float2(vnoise(wp.xz * 0.021), vnoise(wp.zx * 0.021 + 13.7)) - 0.5) * _Warp;
                float2 uv = (wp.xz + w) * _TexScale;

                float3 grass   = SAMPLE_TEXTURE2D(_GrassTex,   sampler_GrassTex,   uv).rgb;
                float3 savanna = SAMPLE_TEXTURE2D(_SavannaTex, sampler_SavannaTex, uv).rgb;
                float3 jungle  = SAMPLE_TEXTURE2D(_JungleTex,  sampler_JungleTex,  uv).rgb;
                float3 sand    = SAMPLE_TEXTURE2D(_SandTex,    sampler_SandTex,    uv).rgb;
                float3 tundra  = SAMPLE_TEXTURE2D(_TundraTex,  sampler_TundraTex,  uv).rgb;

                // Biome blend from temperature + moisture.
                float cold    = smoothstep(0.40, 0.28, temp);
                float hot     = smoothstep(0.60, 0.72, temp);
                float dry     = smoothstep(0.42, 0.28, moist);
                float wet     = smoothstep(0.45, 0.62, moist);
                float desert  = hot * dry;
                float dryWarm = (1.0 - cold) * dry * (1.0 - desert);
                float jungleW = hot * wet;

                float3 ground = grass;
                ground = lerp(ground, jungle,  jungleW);
                ground = lerp(ground, savanna, dryWarm);
                ground = lerp(ground, sand,    desert);
                ground = lerp(ground, tundra,  cold);

                // Sandy beaches near the waterline.
                float beachW = 1.0 - smoothstep(1.5, 5.0, h);
                ground = lerp(ground, sand, beachW);

                // Rock on steep slopes.
                float3 p = wp + float3(w.x, 0, w.y);
                float3 rock = TriRock(p, N);
                float rockW = smoothstep(_RockSlope - 0.10, _RockSlope + 0.12, slope);
                float3 a = lerp(ground, rock, rockW);

                // Snow: the snow line drops where it's cold (latitude, via vertex temp) and again in
                // THIS hemisphere's winter, so polar caps form and snow advances/retreats with seasons.
                float hemi   = (wp.z - _EquatorZ) >= 0.0 ? 1.0 : -1.0;
                float warmth = sin(_SeasonPhase * 6.2831853) * _SeasonAmp * hemi;   // + summer, - winter (opposite hemispheres)
                float snowLine = _SnowLine - (1.0 - temp) * _SnowLatScale + warmth * _SnowSeasonScale;
                float3 snow = SAMPLE_TEXTURE2D(_SnowTex, sampler_SnowTex, uv * 0.6).rgb;
                float snowW = smoothstep(snowLine - 10.0, snowLine + 10.0, h)
                            * (1.0 - smoothstep(0.5, 0.72, slope)) * (1.0 - desert);
                a = lerp(a, snow, snowW);

                // Large-scale brightness variation to further hide tiling.
                float macro = vnoise(wp.xz * 0.012) * vnoise(wp.xz * 0.045);
                a *= lerp(0.84, 1.13, macro);

                // Detail normal-mapping from albedo luminance (Mikkelsen surface gradient).
                float lum = dot(a, float3(0.299, 0.587, 0.114));
                float3 dPdx = ddx(wp);
                float3 dPdy = ddy(wp);
                float3 r1 = cross(dPdy, N);
                float3 r2 = cross(N, dPdx);
                float det = dot(dPdx, r1);
                float3 surfGrad = sign(det) * (ddx(lum) * r1 + ddy(lum) * r2);
                N = normalize(abs(det) * N - _BumpStrength * surfGrad);

                // Lighting.
                float4 shadowCoord = TransformWorldToShadowCoord(wp);
                Light mainLight = GetMainLight(shadowCoord);
                float ndotl = saturate(dot(N, mainLight.direction));
                float3 direct = a * mainLight.color * (ndotl * mainLight.shadowAttenuation);
                float3 ambient = a * (SampleSH(N) * _AmbientScale + 0.22);
                float3 col = direct + ambient;

                col = MixFog(col, IN.fogFactor);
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

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On ColorMask 0
            HLSLPROGRAM
            #pragma vertex depthVert
            #pragma fragment depthFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A { float4 positionOS:POSITION; };
            struct V { float4 positionHCS:SV_POSITION; };
            V depthVert (A IN) { V OUT; OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz); return OUT; }
            half4 depthFrag (V IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
