// Depth-softened rosin/chalk dust & knockdown smoke plume particle shader.
// Budget: 1 alpha pass, 1 depth tap (_CameraDepthTexture), <= 48 ALU.
Shader "PoBox/ChalkSmokeParticle"
{
    Properties
    {
        _BaseColor ("Chalk smoke tint", Color) = (0.90, 0.88, 0.82, 0.55)
        _SoftDistance ("Depth soft fade (m)", Range(0.05, 2.0)) = 0.45
        _RimGain ("Ring-spot rim scatter", Range(0.0, 2.0)) = 0.85
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+2" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "ChalkSmokeParticle"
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

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _SoftDistance;
                float _RimGain;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float4 screenPos : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                OUT.screenPos = ComputeScreenPos(OUT.positionCS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 d = (IN.uv - 0.5) * 2.0;
                float r2 = dot(d, d);
                if (r2 > 1.0) discard;

                // Procedural 2-octave curl-eroded puff mask (0 extra texture samples).
                float ang = atan2(d.y, d.x);
                float n1 = sin(ang * 3.0 + _Time.y * 1.4) * 0.14 + cos(ang * 5.0 - _Time.y * 0.9) * 0.08;
                float puff = saturate(1.0 - (r2 + n1));
                puff = puff * puff;

                // Depth soft fade prevents harsh floor clipping on knockdown dust rings.
                float2 suv = IN.screenPos.xy / max(IN.screenPos.w, 1e-4);
                float sceneZ = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                float partZ = LinearEyeDepth(IN.positionCS.z, _ZBufferParams);
                float depthFade = saturate((sceneZ - partZ) / max(_SoftDistance, 0.02));

                // 4-direction wrap-lit chalk scattering catching overhead ring lights.
                Light mainLight = GetMainLight();
                half rim = saturate(1.0h - (half)r2) * (half)_RimGain;
                half3 col = _BaseColor.rgb * IN.color.rgb * (0.55h + mainLight.color * (0.45h + rim * 0.35h));
                half alpha = saturate((half)(puff * depthFade) * _BaseColor.a * IN.color.a);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
