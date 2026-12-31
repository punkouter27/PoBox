// Physically plausible broadcast glass & sweat-lens refraction shader.
// Budget: 1 transparent forward pass, <= 2 texture taps (_CameraOpaqueTexture + optional normal), <= 65 ALU.
Shader "PoBox/BroadcastGlass"
{
    Properties
    {
        _Tint ("Absorption tint", Color) = (0.88, 0.96, 1.0, 1.0)
        _Thickness ("Optical thickness (cm)", Range(0.05, 2.0)) = 0.35
        _Ior ("Index of refraction distortion", Range(0.0, 0.08)) = 0.022
        _Chromatic ("Chromatic dispersion", Range(0.0, 0.008)) = 0.0025
        _Roughness ("Surface roughness", Range(0.02, 0.45)) = 0.08
        _SpecGain ("Specular highlight gain", Range(0.0, 4.0)) = 1.8
        _Condensation ("Sweat/condensation bead intensity", Range(0.0, 1.0)) = 0.35
        _DropScale ("Condensation droplet tiling", Range(4.0, 48.0)) = 18.0
        _DropSpeed ("Droplet slide speed", Range(0.0, 1.5)) = 0.22
        _Iridescence ("Thin-film edge iridescence", Range(0.0, 1.0)) = 0.25
        [Toggle(_CHROMATIC_ON)] _UseChromatic ("Enable chromatic split (disable on WebGL/Low)", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+3" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "BroadcastGlass"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ _CHROMATIC_ON
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            float4 _PoBoxFlashRim; // xyz = active flash world pos, w = intensity

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Thickness;
                float _Ior;
                float _Chromatic;
                float _Roughness;
                float _SpecGain;
                float _Condensation;
                float _DropScale;
                float _DropSpeed;
                float _Iridescence;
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
                float4 screenPos : TEXCOORD2;
                float2 uv : TEXCOORD3;
            };

            // Analytic sliding condensation droplets (zero extra texture taps).
            float3 CondensationNormalOffset(float2 uv, float t)
            {
                float2 grid = uv * _DropScale;
                float2 cell = floor(grid);
                float h = frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
                float2 local = frac(grid) - 0.5;
                float slide = frac(t * (0.4 + 0.6 * h) + h) * 0.65 - 0.325;
                float2 d = local - float2((h - 0.5) * 0.35, -slide);
                float r2 = dot(d, d);
                float mask = smoothstep(0.085, 0.015, r2);
                return float3(d.x * mask * 2.2, d.y * mask * 2.2, mask);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.screenPos = ComputeScreenPos(OUT.positionCS);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 n = normalize(IN.normalWS);
                float3 v = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Subtle gravity-sliding condensation beads perturb refraction & roughness.
                float3 drop = CondensationNormalOffset(IN.uv, _Time.y * _DropSpeed);
                float beadMask = drop.z * _Condensation;
                float3 upRef = abs(n.y) < 0.99 ? float3(0, 1, 0) : float3(1, 0, 0);
                float3 tang = normalize(cross(upRef, n));
                float3 bitang = cross(n, tang);
                n = normalize(n + (tang * drop.x + bitang * drop.y) * (_Condensation * 0.25));

                float ndv = saturate(dot(n, v));

                // Schlick Fresnel for dielectric glass/water (F0 = 0.04).
                float fresnel = 0.04 + 0.96 * pow(1.0 - ndv, 5.0);

                // Screen-space refraction offset driven by view-space normal + droplets.
                float3 nVS = TransformWorldToViewNormal(n);
                float2 baseUV = IN.screenPos.xy / max(IN.screenPos.w, 1e-4);
                float2 refractOff = nVS.xy * (_Ior * (1.0 + beadMask * 1.4));

                #if defined(_CHROMATIC_ON)
                    half r = SampleSceneColor(saturate(baseUV + refractOff * (1.0 + _Chromatic * 40.0))).r;
                    half g = SampleSceneColor(saturate(baseUV + refractOff)).g;
                    half b = SampleSceneColor(saturate(baseUV + refractOff * (1.0 - _Chromatic * 40.0))).b;
                    half3 refracted = half3(r, g, b);
                #else
                    half3 refracted = SampleSceneColor(saturate(baseUV + refractOff));
                #endif

                // Beer-Lambert optical absorption across grazing thickness.
                float pathLen = _Thickness / max(ndv, 0.2);
                half3 absorption = exp(-(1.0h - _Tint.rgb) * (half)pathLen);
                refracted *= absorption;

                // Crisp GGX specular lobe from main ring spot + Forward+ additional arena lights.
                float effRough = lerp(_Roughness, 0.03, beadMask);
                float a2 = max(effRough * effRough, 0.0015);
                Light mainLight = GetMainLight();
                float3 h = normalize(mainLight.direction + v);
                float ndh = saturate(dot(n, h));
                float d = (ndh * ndh) * (a2 - 1.0) + 1.0;
                float spec = (a2 / (3.14159 * d * d + 1e-4)) * _SpecGain;
                half3 specTotal = mainLight.color * (half)spec;

                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                for (uint li = 0u; li < lightCount; ++li)
                {
                    Light al = GetAdditionalLight(li, IN.positionWS, half4(1, 1, 1, 1));
                    float3 ah = normalize(al.direction + v);
                    float andh = saturate(dot(n, ah));
                    float ad = (andh * andh) * (a2 - 1.0) + 1.0;
                    float aspec = (a2 / (3.14159 * ad * ad + 1e-4)) * _SpecGain * 0.5;
                    specTotal += al.color * (half)(aspec * al.distanceAttenuation);
                }
                #endif

                // Ringside camera-flash rim glint published by ArenaShowLights.
                if (_PoBoxFlashRim.w > 0.01)
                {
                    float3 flDir = normalize(_PoBoxFlashRim.xyz - IN.positionWS);
                    float3 fh = normalize(flDir + v);
                    float fspec = pow(saturate(dot(n, fh)), 96.0) * _PoBoxFlashRim.w * 0.45;
                    specTotal += half3(0.95, 0.98, 1.0) * (half)fspec;
                }

                // Subtle thin-film grazing iridescence.
                half3 irid = (0.5h + 0.5h * cos(half3(0.0, 2.1, 4.2) + (half)((1.0 - ndv) * 6.2831))) * (half)(fresnel * _Iridescence);
                half3 reflection = (half3(0.95, 0.97, 1.0) * (half)(fresnel * 0.65) + irid) + specTotal;

                half3 col = lerp(refracted, reflection, (half)saturate(fresnel * 0.85)) + specTotal * 0.35h;
                return half4(col, saturate(0.28h + (half)fresnel * 0.72h + (half)beadMask * 0.12h));
            }
            ENDHLSL
        }
    }
}
