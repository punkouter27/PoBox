// Real-time anisotropic Kajiya-Kay / Marschner-inspired hair renderer shader for PoBox boxers.
// Lives in Shaders/Resources so Unity never strips it in WebGL2 / Android builds.
// Supports both dynamic multi-strand ribbon meshes (BoxerHairRenderer.cs) and sculpted hair submeshes
// with GPU vertex-stage head-jolt inertial whip-back.
Shader "PoBox/URP/BoxerHair"
{
    Properties
    {
        _BaseMap ("Hair Albedo / Strand Map", 2D) = "white" {}
        _BaseColor ("Hair Root Color", Color) = (0.18, 0.12, 0.08, 1.0)
        _TipColor ("Hair Tip Color", Color) = (0.28, 0.19, 0.13, 1.0)
        _SpecColor1 ("Primary Sheen Color", Color) = (0.95, 0.93, 0.90, 1.0)
        _SpecColor2 ("Secondary Sheen Color", Color) = (0.45, 0.30, 0.20, 1.0)
        _Shift1 ("Primary Aniso Tangent Shift", Range(-0.6, 0.6)) = -0.12
        _Shift2 ("Secondary Aniso Tangent Shift", Range(-0.6, 0.6)) = 0.22
        _SpecExp1 ("Primary Specular Power", Range(8, 256)) = 84.0
        _SpecExp2 ("Secondary Specular Power", Range(4, 128)) = 28.0
        _RimGain ("Arena Spotlight Back-Rim Gain", Range(0, 2.5)) = 0.85
        _StrandFreq ("Procedural Strand Striation Freq", Range(4, 48)) = 18.0
        _Cutoff ("Alpha Strand Cutoff", Range(0.0, 0.9)) = 0.25
        _IsDynamicRibbon ("1 = Dynamic Verlet Ribbons, 0 = Sculpted Mesh", Float) = 1.0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }

        Pass
        {
            Name "HairForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _TipColor;
                half4 _SpecColor1;
                half4 _SpecColor2;
                float _Shift1;
                float _Shift2;
                float _SpecExp1;
                float _SpecExp2;
                float _RimGain;
                float _StrandFreq;
                float _Cutoff;
                float _IsDynamicRibbon;
            CBUFFER_END

            // Per-fighter inertial head-jolt flow uniforms (pushed by BoxerHairRenderer via MaterialPropertyBlock).
            float4 _HairRootWS;   // xyz = scalp crown world pos, w = flow reference length (m)
            float4 _HairLagWS;    // xyz = spring-damped inertial tip displacement (m), w = whip intensity (0..1)
            float4 _HairWindWS;   // xyz = subtle breeze/velocity dir, w = phase

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float3 tangentWS  : TEXCOORD3;
                half4  color      : TEXCOORD4;
                half   fogFactor  : TEXCOORD5;
            };

            float StrandKajiyaKay(float3 T, float3 V, float3 L, float expPow)
            {
                float3 H = normalize(L + V);
                float tdoth = dot(T, H);
                float sinTH = sqrt(max(0.0, 1.0 - tdoth * tdoth));
                float dirAtten = smoothstep(-1.0, 0.0, tdoth);
                return dirAtten * pow(max(sinTH, 1e-4), expPow);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 nWS = TransformObjectToWorldNormal(IN.normalOS);
                float3 tWS = TransformObjectToWorldDir(IN.tangentOS.xyz);

                // For sculpted hair submeshes (e.g. Matt's avaturn_hair_0), apply root-pinned vertex jolt flow.
                if (_IsDynamicRibbon < 0.5 && _HairRootWS.w > 0.01)
                {
                    float distFromCrown = length(posWS - _HairRootWS.xyz);
                    float tipW = smoothstep(0.05, max(0.09, _HairRootWS.w), distFromCrown);
                    float flutter = sin(_Time.y * 14.0 + posWS.x * 24.0 + posWS.z * 21.0) * 0.004 * _HairLagWS.w;
                    posWS += (_HairLagWS.xyz + float3(0, -0.008 * _HairLagWS.w, 0) + nWS * flutter) * (tipW * tipW);
                }

                OUT.positionWS = posWS;
                OUT.positionCS = TransformWorldToHClip(posWS);
                OUT.normalWS = normalize(nWS);
                OUT.tangentWS = normalize(tWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.color = IN.color;
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN, half facing : VFACE) : SV_Target
            {
                // Procedural multi-strand alpha & fiber breakup along ribbon width (uv.x) and length (uv.y: 0=root, 1=tip).
                float strandWave = 0.5 + 0.5 * sin(IN.uv.x * _StrandFreq * 6.28318 + IN.color.r * 19.0);
                float strandDetail = 0.5 + 0.5 * sin(IN.uv.x * (_StrandFreq * 2.3) * 6.28318 + IN.uv.y * 4.0);
                float fiber = lerp(0.72, 1.18, strandWave * 0.65 + strandDetail * 0.35);

                if (_IsDynamicRibbon > 0.5)
                {
                    // Taper strand tip into feathered wisps while keeping root solid.
                    float edgeDist = abs(IN.uv.x - 0.5) * 2.0;
                    float tipTaper = 1.0 - smoothstep(0.55, 1.0, IN.uv.y);
                    float feather = saturate((1.0 - edgeDist * (0.65 + 0.55 * IN.uv.y)) * (0.65 + 0.55 * strandWave));
                    float alpha = feather * lerp(1.0, tipTaper + 0.35 * strandWave, smoothstep(0.45, 0.98, IN.uv.y));
                    clip(alpha - _Cutoff);
                }

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                if (_IsDynamicRibbon < 0.5 && _Cutoff > 0.01) clip(tex.a - _Cutoff);

                half rootToTip = saturate((half)IN.uv.y);
                half3 baseCol = lerp(_BaseColor.rgb, _TipColor.rgb, rootToTip) * tex.rgb * (half)fiber;
                // Subtle root ambient occlusion so hair sits deeply on the scalp.
                baseCol *= lerp(0.68h, 1.06h, smoothstep(0.0h, 0.35h, rootToTip));

                float3 N = normalize(IN.normalWS) * (facing > 0 ? 1.0 : -1.0);
                float3 T = normalize(IN.tangentWS);
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Shift tangent by per-strand jitter for realistic broken Kajiya-Kay anisotropic glint bands.
                float jitter = (strandWave - 0.5) * 0.16;
                float3 T1 = normalize(T + N * (_Shift1 + jitter));
                float3 T2 = normalize(T + N * (_Shift2 + jitter * 0.7));

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord, IN.positionWS, half4(1, 1, 1, 1));
                float3 L = mainLight.direction;

                // Soft wrapped hair diffuse + root specular damping (prevents pinpoint crown glint under overhead spots).
                half ndl = saturate((dot(N, L) + 0.45) / 1.45);
                float rootSpecFade = smoothstep(0.10, 0.30, IN.uv.y);
                float spec1 = StrandKajiyaKay(T1, V, L, _SpecExp1) * rootSpecFade;
                float spec2 = StrandKajiyaKay(T2, V, L, _SpecExp2) * (0.4 + 0.6 * rootSpecFade);
                half3 specCol = _SpecColor1.rgb * (half)(spec1 * 0.42) + _SpecColor2.rgb * baseCol * (half)(spec2 * 0.78);

                // Overhead arena spotlight transmission rim glow when hair whips into the light.
                half rim = pow(1.0h - saturate((half)abs(dot(N, V))), 3.0h) * (half)_RimGain * (0.45h + 0.55h * rootToTip);
                half3 lit = baseCol * (SampleSH(N) * 0.9h + mainLight.color * ndl * mainLight.shadowAttenuation)
                          + mainLight.color * (specCol + baseCol * rim * 0.65h) * (0.35h + 0.65h * mainLight.shadowAttenuation);

                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                for (uint li = 0u; li < lightCount; ++li)
                {
                    Light al = GetAdditionalLight(li, IN.positionWS, half4(1, 1, 1, 1));
                    half atten = al.distanceAttenuation * al.shadowAttenuation;
                    half andl = saturate((dot(N, al.direction) + 0.45) / 1.45);
                    float aspec = StrandKajiyaKay(T1, V, al.direction, _SpecExp1 * 0.75);
                    lit += (baseCol * andl + _SpecColor1.rgb * (half)(aspec * 0.4)) * al.color * atten;
                }
                #endif

                lit = MixFog(lit, IN.fogFactor);
                return half4(lit, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vertShadow
            #pragma fragment fragShadow
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vertShadow(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                return OUT;
            }

            half4 fragShadow(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
