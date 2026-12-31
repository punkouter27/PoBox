Shader "PoBox/CrowdInstanced"
{
    Properties
    {
        _PhoneColor ("Phone light colour", Color) = (0.92, 0.96, 1, 1)
        _Height ("Spectator height (m)", Range(0.6, 2.2)) = 1.15
        _Width ("Spectator width (m)", Range(0.3, 1.2)) = 0.55
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "CrowdInstanced"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Spectator
            {
                float3 seatPos;
                float phase;
                float4 shirtColor;
                float excite;
                float jump;
                float leanAngle;
                float phoneLight;
            };

            StructuredBuffer<Spectator> _Crowd;

            CBUFFER_START(UnityPerMaterial)
                half4 _PhoneColor;
                float _Height;
                float _Width;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 shirt : COLOR;
                float phone : TEXCOORD1;
            };

            static const float2 Quad[6] =
            {
                float2(-0.5, 0.0), float2( 0.5, 0.0), float2( 0.5, 1.0),
                float2(-0.5, 0.0), float2( 0.5, 1.0), float2(-0.5, 1.0)
            };

            Varyings vert(uint vertexID : SV_VertexID)
            {
                Varyings OUT;
                uint idx = vertexID / 6;
                uint cIdx = vertexID % 6;
                Spectator s = _Crowd[idx];
                float2 q = Quad[cIdx];

                float3 camRight = normalize(float3(UNITY_MATRIX_V[0].x, 0.0, UNITY_MATRIX_V[0].z) + 1e-4);
                float3 basePos = s.seatPos + float3(0.0, s.jump, 0.0);
                float sway = sin(s.leanAngle) * q.y * 0.18;
                float3 worldPos = basePos + camRight * (q.x * _Width + sway) + float3(0.0, q.y * _Height, 0.0);

                OUT.positionCS = TransformWorldToHClip(worldPos);
                OUT.uv = float2(q.x + 0.5, q.y);
                OUT.shirt = half4(s.shirtColor.rgb, 1.0);
                OUT.phone = s.phoneLight;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Procedural silhouette: head + shoulders + optional glowing phone held overhead.
                float2 headCenter = float2(0.5, 0.80);
                float headDist = length((IN.uv - headCenter) * float2(1.9, 1.1));
                bool isHead = headDist < 0.24;
                bool isTorso = IN.uv.y < 0.68 && abs(IN.uv.x - 0.5) < lerp(0.42, 0.28, IN.uv.y / 0.68);
                bool isPhone = IN.phone > 0.1 && IN.uv.y > 0.84 && IN.uv.y < 0.96 && abs(IN.uv.x - 0.72) < 0.08;

                if (!isHead && !isTorso && !isPhone) discard;
                if (isPhone) return half4(_PhoneColor.rgb * (2.5 * IN.phone), 1.0);

                half shade = lerp(0.45h, 1.0h, (half)IN.uv.y);
                half3 skin = half3(0.66h, 0.50h, 0.40h) * shade;
                half3 col = isHead ? skin : IN.shirt.rgb * shade;
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Unlit"
}
