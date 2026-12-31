// GPU UV-space shallow-water / thin-film sweat & blood fluid advection shader (WebGL2 & Desktop/Mobile safe).
// Channels: R = blood film thickness (0..1), G = sweat film thickness (0..1),
//           B = blood coagulation age (0 = fresh arterial, 1 = dark venous), A = cloth capillary soak mask.
Shader "PoBox/FighterFluidAdvect"
{
    Properties
    {
        _MainTex ("Previous Fluid State", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "FighterFluidAdvect"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _MainTex_TexelSize;

            // x = dt, y = gravityUVSpeed, z = sweatRate, w = bloodScale
            float4 _FluidStep;
            // x = coagRate, y = clothDiffusion, z = timeSec, w = surfaceTensionThresh
            float4 _FluidPhysics;
            // Up to 6 anatomical bleed injectors in UV space: xy = uv, z = radius, w = strength
            float4 _BleedInject[6];
            // Contact transfer smear: xy = centerUV, z = radius, w = strength; dir = xy velocity
            float4 _SmearRect;
            float4 _SmearDir;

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

            float Noise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.uv;
                float2 texel = max(_MainTex_TexelSize.xy, float2(1.0 / 256.0, 1.0 / 256.0));
                float dt = _FluidStep.x;
                float grav = _FluidStep.y;
                float sweatRate = _FluidStep.z;
                float bloodScale = _FluidStep.w;
                float coagRate = _FluidPhysics.x;
                float diffuse = _FluidPhysics.y;
                float tSec = _FluidPhysics.z;
                float tension = _FluidPhysics.w;

                half4 cur = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);

                // Curl-noise meandering perturbation so rivulets wander around muscle/cloth contours instead of straight lines.
                float nA = Noise2D(uv * 22.0 + float2(0.0, tSec * 0.08));
                float nB = Noise2D(uv * 22.0 + float2(3.7, tSec * 0.08));
                float2 meander = float2((nA - 0.5) * 0.55, 1.0 + (nB - 0.5) * 0.25);

                // Semi-Lagrangian upstream advection: thick film breaks surface tension and runs faster down gravity (+V upstream).
                float bloodMobility = saturate((cur.r - tension) / max(0.05, 1.0 - tension));
                float sweatMobility = saturate((cur.g - tension * 0.8) / max(0.05, 1.0 - tension * 0.8));

                // Sample slightly upstream (+V = above in standard UV charts) with velocity proportional to film thickness.
                float2 bloodUpUV = saturate(uv + meander * (grav * (0.28 + 1.35 * bloodMobility) * dt));
                float2 sweatUpUV = saturate(uv + meander * (grav * (0.45 + 1.60 * sweatMobility) * dt));

                half4 upBlood = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, bloodUpUV);
                half4 upSweat = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, sweatUpUV);

                // 4-neighbor Laplacian capillary wicking / cloth soak diffusion.
                half4 nL = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, saturate(uv + float2(-texel.x, 0)));
                half4 nR = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, saturate(uv + float2( texel.x, 0)));
                half4 nU = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, saturate(uv + float2(0,  texel.y)));
                half4 nD = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, saturate(uv + float2(0, -texel.y)));
                half4 avgN = 0.25h * (nL + nR + nU + nD);

                // Advect blood thickness with viscous drag & thin-film retention (leaves crimson trail behind moving head).
                half blood = max(cur.r * 0.996h, lerp(cur.r, upBlood.r * 0.985h, saturate(dt * 6.0 * (0.25 + bloodMobility))));
                blood = lerp(blood, avgN.r, saturate(diffuse * dt * 2.2));

                // Sweat film builds gradually and slips downward in glossy streaks.
                half sweat = max(cur.g * (1.0h - (half)(0.04 * dt)), lerp(cur.g, upSweat.g * 0.96h, saturate(dt * 5.0 * (0.3 + sweatMobility))));
                sweat = saturate(sweat + (half)(sweatRate * dt * (0.65 + 0.7 * nA)));

                // Cloth capillary soak expands slightly slower than surface blood rivulets.
                half soak = max(cur.a, lerp(cur.a, avgN.a, saturate(dt * 2.8)));
                soak = saturate(max(soak, blood * 0.55h));

                // Coagulation age advances where blood exists (0 = bright fresh arterial, 1 = dark venous).
                half coag = cur.b;
                if (blood > 0.01h)
                {
                    coag = saturate(lerp(cur.b, upBlood.b, 0.35h) + (half)(coagRate * dt));
                }

                // Inject fresh arterial blood at active anatomical bleed anchors (nose, eyes/brows, mouth, cheek).
                [unroll]
                for (int i = 0; i < 6; i++)
                {
                    float4 inj = _BleedInject[i];
                    if (inj.w <= 0.001) continue;
                    float2 d = uv - inj.xy;
                    float r = max(inj.z, 0.004);
                    float m = saturate(1.0 - dot(d, d) / (r * r));
                    m = m * m;
                    half addB = (half)(inj.w * bloodScale * m * dt * 6.0);
                    if (addB > 0.001h)
                    {
                        blood = saturate(blood + addB);
                        // Fresh arterial blood resets local coagulation age back toward 0.
                        coag = lerp(coag, 0.0h, saturate(addB * 4.0h));
                    }
                }

                // Contact transfer smear (glove-to-face or clinch rub).
                if (_SmearRect.w > 0.001)
                {
                    float2 d = uv - _SmearRect.xy;
                    float r = max(_SmearRect.z, 0.01);
                    float m = saturate(1.0 - dot(d, d) / (r * r));
                    half4 smeared = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, saturate(uv - _SmearDir.xy * 0.04));
                    blood = saturate(max(blood, max(smeared.r, (half)(_SmearRect.w * bloodScale)) * (half)(m * m)));
                    coag = lerp(coag, 0.08h, (half)(m * _SmearRect.w));
                }

                return half4(saturate(blood), saturate(sweat), saturate(coag), saturate(soak));
            }
            ENDHLSL
        }
    }
}
