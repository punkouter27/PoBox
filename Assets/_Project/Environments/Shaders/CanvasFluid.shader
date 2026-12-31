// Dual-phase flowmap-advected fluid & ring-canvas sweat/blood puddle shader.
// Samples _BaseMap (preserving Arena's blue checkerboard canvas texture) and _PoBoxCanvasDamageMap
// published by SurfaceDamageMap.cs (R=sweat, G=scuff, B=blood, A=indent).
// Budget: 1 opaque URP forward pass, WebGL2 & Desktop/Mobile safe.
Shader "PoBox/CanvasFluid"
{
    Properties
    {
        _BaseMap ("Canvas Albedo Map", 2D) = "white" {}
        _BaseColor ("Dry canvas / fluid colour", Color) = (0.82, 0.82, 0.84, 1.0)
        _BloodColor ("Fresh arterial blood tint", Color) = (0.56, 0.02, 0.022, 1.0)
        _DriedBloodColor ("Coagulated blood stain", Color) = (0.20, 0.014, 0.018, 1.0)
        _ScuffColor ("Scuff tint", Color) = (0.35, 0.34, 0.32, 1.0)
        _FlowSpeed ("Fluid advection speed", Range(0.0, 2.0)) = 0.45
        _RippleScale ("Capillary ripple scale", Range(2.0, 40.0)) = 14.0
        _WetSmoothness ("Wet puddle glossiness", Range(0.2, 0.98)) = 0.94
        _FluidMode ("0 = Canvas with puddles, 1 = Bucket water surface", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "CanvasFluid"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_PoBoxCanvasDamageMap);
            SAMPLER(sampler_PoBoxCanvasDamageMap);
            float4 _PoBoxCanvasBounds; // xy = ringCentre.xz, z = ringHalf, w = 1 / (2 * ringHalf)
            float4 _PoBoxCanvasRipple; // xz = impact world pos, y = impact strength, w = impact start time

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _BloodColor;
                half4 _DriedBloodColor;
                half4 _ScuffColor;
                float _FlowSpeed;
                float _RippleScale;
                float _WetSmoothness;
                float _FluidMode;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half fogFactor : TEXCOORD3;
            };

            float AdvectedRipple(float2 p, float t)
            {
                float p0 = frac(t);
                float p1 = frac(t + 0.5);
                float blend = abs(2.0 * p0 - 1.0);
                // Divergence-free curl swirl perturbation for realistic puddle advection.
                float2 curl = float2(cos(p.y * 2.1 + t * 1.3), -sin(p.x * 2.1 - t * 1.1)) * 0.14;
                float2 f0 = p + (float2(0.3, 0.2) + curl) * p0;
                float2 f1 = p - (float2(0.25, 0.35) - curl) * p1;
                float w0 = sin(f0.x * _RippleScale) * cos(f0.y * _RippleScale * 1.13);
                float w1 = sin(f1.x * _RippleScale * 1.27 + 1.4) * cos(f1.y * _RippleScale * 0.91);
                float baseWave = lerp(w0, w1, blend);

                // Expanding shallow-water shock ripple triggered by knockdowns & hard foot pivots.
                float age = max(0.0, _Time.y - _PoBoxCanvasRipple.w);
                float amp = _PoBoxCanvasRipple.y * exp(-age * 2.4);
                if (amp > 0.005)
                {
                    float dist = length(p - _PoBoxCanvasRipple.xz);
                    float front = age * 2.8;
                    float env = exp(-abs(dist - front) * 3.5);
                    baseWave += sin((dist - front) * 24.0) * env * amp * 2.2;
                }
                return baseWave;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 pw = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionWS = pw;
                OUT.positionCS = TransformWorldToHClip(pw);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 canvasUV = (IN.positionWS.xz - _PoBoxCanvasBounds.xy + _PoBoxCanvasBounds.z) * max(_PoBoxCanvasBounds.w, 0.001);
                float inBounds = step(0.0, canvasUV.x) * step(canvasUV.x, 1.0) * step(0.0, canvasUV.y) * step(canvasUV.y, 1.0);
                half4 dmg = SAMPLE_TEXTURE2D(_PoBoxCanvasDamageMap, sampler_PoBoxCanvasDamageMap, saturate(canvasUV)) * (half)inBounds;
                half bR = SAMPLE_TEXTURE2D(_PoBoxCanvasDamageMap, sampler_PoBoxCanvasDamageMap, saturate(canvasUV + float2(0.003, 0))).b * (half)inBounds;
                half bU = SAMPLE_TEXTURE2D(_PoBoxCanvasDamageMap, sampler_PoBoxCanvasDamageMap, saturate(canvasUV + float2(0, 0.003))).b * (half)inBounds;

                half sweat = dmg.r;
                half scuff = dmg.g;
                half blood = dmg.b;
                half indent = dmg.a;
                half wetness = saturate(max(sweat, blood * 1.25h) + (half)_FluidMode);

                float t = _Time.y * _FlowSpeed;
                float rA = AdvectedRipple(IN.positionWS.xz, t);
                float rB = AdvectedRipple(IN.positionWS.xz + float2(0.05, 0.0), t);
                float rC = AdvectedRipple(IN.positionWS.xz + float2(0.0, 0.05), t);
                float3 rippleN = normalize(float3((rA - rB) * 0.35 + (blood - bR) * 2.4, 1.0, (rA - rC) * 0.35 + (blood - bU) * 2.4));

                float3 n = normalize(lerp(IN.normalWS, rippleN, wetness * (0.28 + 0.45 * _FluidMode)));
                float3 v = normalize(GetWorldSpaceViewDir(IN.positionWS));

                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb * _BaseColor.rgb;
                albedo = lerp(albedo, _ScuffColor.rgb, scuff * 0.48h);
                albedo = lerp(albedo, albedo * 0.78h, sweat * 0.55h); // subtle darkened wet sweat spot on canvas/floor (never white halo!)
                half3 poolRed = lerp(_DriedBloodColor.rgb, _BloodColor.rgb, smoothstep(0.15h, 0.65h, blood));
                albedo = lerp(albedo, poolRed, smoothstep(0.06h, 0.36h, blood) * 0.92h);
                albedo *= (1.0h - indent * 0.16h);

                float4 shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light mainLight = GetMainLight(shadowCoord, IN.positionWS, half4(1, 1, 1, 1));
                half ndl = saturate(dot(n, mainLight.direction));
                float3 h = normalize(mainLight.direction + v);
                half specPow = lerp(48.0h, 240.0h, wetness * (half)_WetSmoothness);
                half spec = pow(saturate(dot(n, h)), specPow) * wetness * (0.28h + 0.35h * blood);
                half fresnel = pow(1.0h - saturate(dot(n, v)), 5.0h) * wetness * 0.10h;

                half3 lit = albedo * (SampleSH(n) + mainLight.color * ndl * mainLight.shadowAttenuation)
                          + mainLight.color * (spec + fresnel) * (0.35h + 0.65h * mainLight.shadowAttenuation);

                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                for (uint li = 0u; li < lightCount; ++li)
                {
                    Light al = GetAdditionalLight(li, IN.positionWS, half4(1, 1, 1, 1));
                    half atten = al.distanceAttenuation * al.shadowAttenuation;
                    half andl = saturate(dot(n, al.direction));
                    float3 ah = normalize(al.direction + v);
                    half aspec = pow(saturate(dot(n, ah)), specPow) * wetness * (0.75h + 0.45h * blood);
                    lit += (albedo * andl + aspec) * al.color * atten;
                }
                #endif

                lit = MixFog(lit, IN.fogFactor);
                return half4(lit, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
