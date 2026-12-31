// Bounded-budget volumetric ring light-shaft & curling arena smoke shader.
// Budget: 1 additive/alpha pass, 1 depth texture tap, 0 heavy raymarch loops on mobile/WebGL (<= 65 ALU).
Shader "PoBox/ArenaSmokeVolumetric"
{
    Properties
    {
        _SmokeColor ("Volumetric smoke / beam colour", Color) = (0.85, 0.88, 0.96, 0.24)
        _Density ("Base density", Range(0.0, 1.5)) = 0.42
        _CurlSpeed ("Curl advection speed", Range(0.0, 1.5)) = 0.22
        _Anisotropy ("Forward scattering anisotropy", Range(0.0, 0.85)) = 0.55
        _SoftFade ("Depth soft intersection distance (m)", Range(0.1, 4.0)) = 1.4
        _EdgePower ("Fresnel cone edge softness", Range(0.5, 5.0)) = 2.2
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+1" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "ArenaSmokeVolumetric"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            float _PoBoxCrowdExcite;
            float4 _PoBoxSmokeVortex;     // xyz = last heavy punch/knockdown pos, w = strength
            float  _PoBoxSmokeVortexTime; // world time of impulse

            CBUFFER_START(UnityPerMaterial)
                half4 _SmokeColor;
                float _Density;
                float _CurlSpeed;
                float _Anisotropy;
                float _SoftFade;
                float _EdgePower;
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
                float4 screenPos : TEXCOORD3;
            };

            // Temporal Interleaved Gradient Noise eliminates ray-slice banding without textures.
            float IgnJitter(float2 pixelPos, float framePhase)
            {
                float2 p = pixelPos + framePhase * float2(5.588238, 11.176476);
                return frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));
            }

            // Bounded 2-octave procedural curl-like smoke billow with impact vortex swirl.
            float SmokeBillow(float3 p, float t)
            {
                float age = max(0.0, _Time.y - _PoBoxSmokeVortexTime);
                float vortexAmp = _PoBoxSmokeVortex.w * exp(-age * 1.4);
                if (vortexAmp > 0.01)
                {
                    float3 delta = p - _PoBoxSmokeVortex.xyz;
                    float dist = length(delta) + 0.25;
                    float falloff = exp(-dist * 0.75) * vortexAmp;
                    float angle = falloff * 3.2;
                    float s = sin(angle), c = cos(angle);
                    delta.xz = float2(delta.x * c - delta.z * s, delta.x * s + delta.z * c);
                    p = _PoBoxSmokeVortex.xyz + delta + float3(0, falloff * 0.45, 0);
                }
                float3 q = p * 0.55 + float3(t * 0.4, -t * 0.25, t * 0.3);
                float a = sin(q.x + cos(q.z * 1.3 + t)) * cos(q.y * 1.1 + sin(q.x * 0.9));
                float b = sin(q.z * 2.1 - t * 1.1) * cos(q.x * 1.9 + q.y * 1.7);
                return saturate(0.5 + 0.32 * a + 0.18 * b);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.screenPos = ComputeScreenPos(OUT.positionCS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 n = normalize(IN.normalWS);
                float3 v = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float ndv = abs(dot(n, v));
                float edgeSoft = pow(saturate(ndv), _EdgePower);

                // Soft depth intersection so smoke/shafts never hard-clip the ring canvas or boxers.
                float2 screenUV = IN.screenPos.xy / max(IN.screenPos.w, 1e-4);
                float sceneDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float fragDepth = LinearEyeDepth(IN.positionCS.z, _ZBufferParams);
                float depthFade = saturate((sceneDepth - fragDepth) / max(_SoftFade, 0.05));

                // Henyey-Greenstein forward scattering from main overhead ring light.
                Light mainLight = GetMainLight();
                float cosTheta = dot(-v, mainLight.direction);
                float g = _Anisotropy;
                float g2 = g * g;
                float hg = (1.0 - g2) / (4.0 * 3.14159 * pow(max(1.0 + g2 - 2.0 * g * cosTheta, 0.05), 1.5));

                // 3-slice jittered raymarch along view direction for true volumetric plume depth.
                float jitter = IgnJitter(IN.positionCS.xy, frac(_Time.y * 17.0));
                float t = _Time.y * _CurlSpeed;
                float billow = 0.0;
                [unroll]
                for (int s = 0; s < 3; s++)
                {
                    float offset = (s + jitter) * 0.42;
                    billow += SmokeBillow(IN.positionWS - v * offset, t);
                }
                billow *= 0.333333;

                float verticalFade = smoothstep(0.0, 0.25, IN.uv.y) * smoothstep(1.0, 0.15, IN.uv.y);
                float exciteBoost = 1.0 + saturate(_PoBoxCrowdExcite) * 0.45;

                half alpha = saturate((half)(_SmokeColor.a * _Density * billow * edgeSoft * depthFade * verticalFade * exciteBoost));
                half3 col = _SmokeColor.rgb * (0.65h + (half)saturate(hg * 1.4) * mainLight.color);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
