// Dual-phase flowmap-advected fluid & ring-canvas sweat/blood puddle shader.
// Samples _PoBoxCanvasDamageMap published by SurfaceDamageMap.cs (R=sweat, G=scuff, B=blood, A=indent).
// Budget: 1 opaque URP forward pass, <= 3 texture taps, <= 75 ALU.
Shader "PoBox/CanvasFluid"
{
    Properties
    {
        _BaseColor ("Dry canvas / fluid colour", Color) = (0.82, 0.82, 0.84, 1.0)
        _BloodColor ("Blood tint", Color) = (0.36, 0.03, 0.03, 1.0)
        _ScuffColor ("Scuff tint", Color) = (0.35, 0.34, 0.32, 1.0)
        _FlowSpeed ("Fluid advection speed", Range(0.0, 2.0)) = 0.45
        _RippleScale ("Capillary ripple scale", Range(2.0, 40.0)) = 14.0
        _WetSmoothness ("Wet puddle glossiness", Range(0.2, 0.98)) = 0.90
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
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_PoBoxCanvasDamageMap);
            SAMPLER(sampler_PoBoxCanvasDamageMap);
            float4 _PoBoxCanvasBounds; // xy = ringCentre.xz, z = ringHalf, w = 1 / (2 * ringHalf)

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _BloodColor;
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
            };

            // Cheap dual-phase procedural advection wave (0 extra texture taps).
            float AdvectedRipple(float2 p, float t)
            {
                float p0 = frac(t);
                float p1 = frac(t + 0.5);
                float blend = abs(2.0 * p0 - 1.0);
                float2 f0 = p + float2(0.3, 0.2) * p0;
                float2 f1 = p - float2(0.25, 0.35) * p1;
                float w0 = sin(f0.x * _RippleScale) * cos(f0.y * _RippleScale * 1.13);
                float w1 = sin(f1.x * _RippleScale * 1.27 + 1.4) * cos(f1.y * _RippleScale * 0.91);
                return lerp(w0, w1, blend);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 pw = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionWS = pw;
                OUT.positionCS = TransformWorldToHClip(pw);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 canvasUV = (IN.positionWS.xz - _PoBoxCanvasBounds.xy + _PoBoxCanvasBounds.z) * max(_PoBoxCanvasBounds.w, 0.001);
                half4 dmg = SAMPLE_TEXTURE2D(_PoBoxCanvasDamageMap, sampler_PoBoxCanvasDamageMap, saturate(canvasUV));
                half wetness = saturate(max(dmg.r, dmg.b) + (half)_FluidMode);
                half scuff = dmg.g;
                half blood = dmg.b;
                half indent = dmg.a;

                float t = _Time.y * _FlowSpeed;
                float rA = AdvectedRipple(IN.positionWS.xz, t);
                float rB = AdvectedRipple(IN.positionWS.xz + float2(0.05, 0.0), t);
                float rC = AdvectedRipple(IN.positionWS.xz + float2(0.0, 0.05), t);
                float3 rippleN = normalize(float3((rA - rB) * 0.35, 1.0, (rA - rC) * 0.35));

                float3 n = normalize(lerp(IN.normalWS, rippleN, wetness * (0.25 + 0.45 * _FluidMode)));
                float3 v = normalize(GetWorldSpaceViewDir(IN.positionWS));

                half3 albedo = _BaseColor.rgb;
                albedo = lerp(albedo, _ScuffColor.rgb, scuff * 0.55h);
                albedo = lerp(albedo, albedo * 0.78h, dmg.r * 0.65h); // wet fabric darkens
                albedo = lerp(albedo, _BloodColor.rgb, blood * 0.85h);
                albedo *= (1.0h - indent * 0.16h); // subtle AO darkening in mat depression

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                half ndl = saturate(dot(n, mainLight.direction));
                float3 h = normalize(mainLight.direction + v);
                half specPow = lerp(16.0h, 140.0h, wetness * (half)_WetSmoothness);
                half spec = pow(saturate(dot(n, h)), specPow) * wetness * 0.9h;
                half fresnel = pow(1.0h - saturate(dot(n, v)), 4.0h) * wetness * 0.35h;

                half3 lit = albedo * (SampleSH(n) + mainLight.color * ndl * mainLight.shadowAttenuation)
                          + mainLight.color * (spec + fresnel);
                return half4(lit, 1.0h);
            }
            ENDHLSL
        }
    }
}
