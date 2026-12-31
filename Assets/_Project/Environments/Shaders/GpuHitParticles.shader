Shader "PoBox/GpuHitParticles"
{
    Properties
    {
        _Stretch ("Velocity stretch factor", Range(0, 0.08)) = 0.025
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+2" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "GpuHitParticles"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Particle
            {
                float3 position;
                float life;
                float3 velocity;
                float maxLife;
                float4 color;
                float size;
                float drag;
                float gravity;
                float kind;
            };

            StructuredBuffer<Particle> _Particles;

            CBUFFER_START(UnityPerMaterial)
                float _Stretch;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            static const float2 QuadCorner[6] =
            {
                float2(-0.5, -0.5), float2( 0.5, -0.5), float2( 0.5,  0.5),
                float2(-0.5, -0.5), float2( 0.5,  0.5), float2(-0.5,  0.5)
            };

            Varyings vert(uint vertexID : SV_VertexID)
            {
                Varyings OUT;
                uint pIdx = vertexID / 6;
                uint cIdx = vertexID % 6;
                Particle p = _Particles[pIdx];

                if (p.life <= 0.0)
                {
                    OUT.positionCS = float4(0, 0, 2, 1);
                    OUT.uv = 0;
                    OUT.color = 0;
                    return OUT;
                }

                float2 corner = QuadCorner[cIdx];
                float life01 = saturate(p.life / max(p.maxLife, 0.001));
                float3 camRight = UNITY_MATRIX_V[0].xyz;
                float3 camUp = UNITY_MATRIX_V[1].xyz;

                float speed = length(p.velocity);
                float3 axisUp = speed > 0.25 && p.kind < 0.5 ? normalize(p.velocity) : camUp;
                float3 axisRight = normalize(cross(axisUp, UNITY_MATRIX_V[2].xyz) + 1e-4);
                float len = p.size * (p.kind < 0.5 ? (1.0 + speed * _Stretch) : (1.5 - 0.5 * life01));
                float wid = p.size * (p.kind < 0.5 ? 0.65 : (1.6 - 0.6 * life01));

                float3 worldPos = p.position + axisRight * (corner.x * wid) + axisUp * (corner.y * len);
                OUT.positionCS = TransformWorldToHClip(worldPos);
                OUT.uv = corner + 0.5;
                OUT.color = half4(p.color.rgb, p.color.a * life01);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 d = (IN.uv - 0.5) * 2.0;
                float r2 = dot(d, d);
                if (r2 > 1.0) discard;
                half alpha = IN.color.a * saturate(1.0 - r2);
                return half4(IN.color.rgb, alpha);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Unlit"
}
