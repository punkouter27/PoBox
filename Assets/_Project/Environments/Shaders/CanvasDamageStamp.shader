Shader "PoBox/CanvasDamageStamp"
{
    Properties
    {
        _MainTex ("Canvas Damage Map", 2D) = "black" {}
        _StampUV ("Stamp UV (x,y), Radius (z), Mode (w)", Vector) = (0.5, 0.5, 0.05, 0)
        _StampChannel ("Channel weights (R=sweat, G=scuff, B=blood, A=indent)", Vector) = (1, 0, 0, 0)
        _Decay ("Dry/Decay multiplier (R,G,B,A)", Vector) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "CanvasDamageStamp"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _StampUV;
                float4 _StampChannel;
                float4 _Decay;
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
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 prev = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv) * (half4)_Decay;
                float2 d = IN.uv - _StampUV.xy;
                float r = max(_StampUV.z, 0.001);
                float dist = length(d) / r;
                // Mode 0: soft radial puddle/splat, Mode 1: knockdown ring indentation
                float mask = _StampUV.w > 0.5
                    ? saturate(1.0 - abs(dist - 0.65) * 2.5) * step(dist, 1.15)
                    : saturate(1.0 - dist * dist);
                mask = mask * mask;
                return saturate(prev + (half4)(_StampChannel * mask));
            }
            ENDHLSL
        }
    }
}
