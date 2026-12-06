// Localized world-anchored refractive impact shockwave ring.
// Replaces full-screen copy overhead with a small camera-facing annulus (<15% screen fill).
// Budget: 1 transparent pass, 1 texture tap (_CameraOpaqueTexture), <= 35 ALU.
Shader "PoBox/HitShockwaveLens"
{
    Properties
    {
        _RingRadius ("Normalized ring radius", Range(0.0, 1.0)) = 0.45
        _RingWidth ("Annulus width", Range(0.02, 0.35)) = 0.14
        _RefractStrength ("Refraction strength", Range(0.0, 0.08)) = 0.032
        _EdgeTint ("Shockwave edge highlight", Color) = (1.0, 0.92, 0.78, 0.55)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+6" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "HitShockwaveLens"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _RingRadius;
                float _RingWidth;
                float _RefractStrength;
                half4 _EdgeTint;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.screenPos = ComputeScreenPos(OUT.positionCS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 d = (IN.uv - 0.5) * 2.0;
                float r = length(d);
                if (r > 1.0) discard;

                float band = (r - _RingRadius) / max(_RingWidth, 0.01);
                float ring = exp(-band * band * 2.5) * saturate(1.0 - r);
                if (ring < 0.01) discard;

                float2 dir = d / max(r, 1e-4);
                float2 suv = IN.screenPos.xy / max(IN.screenPos.w, 1e-4);
                half3 refracted = SampleSceneColor(saturate(suv + dir * (ring * _RefractStrength)));
                half3 col = refracted + _EdgeTint.rgb * (half)(ring * _EdgeTint.a);
                return half4(col, saturate((half)(ring * 0.92)));
            }
            ENDHLSL
        }
    }
}
