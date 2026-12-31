Shader "PoBox/CanvasDamageStamp"
{
    Properties
    {
        _MainTex ("Canvas Damage Map", 2D) = "black" {}
        _StampUV ("Stamp UV (x,y), Radius (z), Mode (w)", Vector) = (0.5, 0.5, 0.05, 0)
        _StampChannel ("Channel weights (R=sweat, G=scuff, B=blood, A=indent)", Vector) = (1, 0, 0, 0)
        _StampDir ("Impact direction (xy), Elongation (z), Smudge (w)", Vector) = (1, 0, 1, 0)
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
                float4 _StampDir;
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

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 prev = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv) * (half4)_Decay;
                float2 d = IN.uv - _StampUV.xy;
                float r = max(_StampUV.z, 0.001);

                // #19 Directional elliptical splatter projection (round pool on vertical drop, elongated streak on punch spray)
                float2 dir = length(_StampDir.xy) > 0.001 ? normalize(_StampDir.xy) : float2(1.0, 0.0);
                float2 perp = float2(-dir.y, dir.x);
                float along = dot(d, dir);
                float across = dot(d, perp);
                float elong = max(_StampDir.z, 1.0);
                float2 ellip = float2(along / elong, across);
                float dist = length(ellip) / r;

                // #20 Footwork smudge mode: advects wet sweat & blood puddles along foot-slip vector
                if (_StampDir.w > 0.05)
                {
                    float footMask = saturate(1.0 - dist * dist);
                    if (footMask > 0.01)
                    {
                        float2 srcUV = saturate(IN.uv - dir * (r * 0.65 * _StampDir.w));
                        half4 dragged = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, srcUV);
                        prev.r = max(prev.r, dragged.r * (half)(footMask * 0.92));
                        prev.b = max(prev.b, dragged.b * (half)(footMask * 0.95));
                    }
                }

                // Mode 0: organic radial/elliptical splat with satellite micro-droplets; Mode 1: knockdown ring indentation
                float mask;
                if (_StampUV.w > 0.5)
                {
                    mask = saturate(1.0 - abs(dist - 0.65) * 2.5) * step(dist, 1.15);
                }
                else
                {
                    // Irregular liquid splatter edge + fine satellite droplets around blood/sweat impacts
                    float ang = atan2(ellip.y, ellip.x);
                    float lobes = 0.85 + 0.22 * sin(ang * 5.0 + _StampUV.x * 41.0) + 0.14 * cos(ang * 9.0 + _StampUV.y * 57.0);
                    float core = saturate(1.0 - (dist / lobes) * (dist / lobes));
                    // Tiny satellite droplets ejected just beyond the splatter rim
                    float satHash = Hash21(floor(IN.uv * 420.0));
                    float satRing = smoothstep(0.75, 1.05, dist) * (1.0 - smoothstep(1.15, 1.65, dist));
                    float satellites = step(0.86, satHash) * satRing * 0.75;
                    mask = saturate(core * core + satellites);
                }

                return saturate(prev + (half4)(_StampChannel * mask));
            }
            ENDHLSL
        }
    }
}
