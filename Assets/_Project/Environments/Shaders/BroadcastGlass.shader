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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _Thickness;
                float _Ior;
                float _Chromatic;
                float _Roughness;
                float _SpecGain;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 screenPos : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.screenPos = ComputeScreenPos(OUT.positionCS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 n = normalize(IN.normalWS);
                float3 v = normalize(GetWorldSpaceViewDir(IN.positionWS));
                float ndv = saturate(dot(n, v));

                // Schlick Fresnel for dielectric glass/water (F0 = 0.04).
                float fresnel = 0.04 + 0.96 * pow(1.0 - ndv, 5.0);

                // Screen-space refraction offset driven by view-space normal.
                float3 nVS = TransformWorldToViewNormal(n);
                float2 baseUV = IN.screenPos.xy / max(IN.screenPos.w, 1e-4);
                float2 refractOff = nVS.xy * _Ior;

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

                // Crisp GGX specular lobe from the main ring spot.
                Light mainLight = GetMainLight();
                float3 h = normalize(mainLight.direction + v);
                float ndh = saturate(dot(n, h));
                float a2 = max(_Roughness * _Roughness, 0.002);
                float d = (ndh * ndh) * (a2 - 1.0) + 1.0;
                float spec = (a2 / (3.14159 * d * d + 1e-4)) * _SpecGain;
                half3 reflection = half3(0.95, 0.97, 1.0) * (half)(fresnel * 0.65) + mainLight.color * (half)spec;

                half3 col = lerp(refracted, reflection, (half)saturate(fresnel * 0.85)) + mainLight.color * (half)(spec * 0.35);
                return half4(col, saturate(0.28h + (half)fresnel * 0.72h));
            }
            ENDHLSL
        }
    }
}
