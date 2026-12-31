Shader "PoBox/URP/FighterSoftbodyLit"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1.0
        _MetallicGlossMap ("Metallic / Roughness Map", 2D) = "white" {}
        _Metallic ("Metallic", Range(0, 1)) = 0.0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.35
        _IsGltfMR ("glTF MetallicRoughness Packing (G=Rough, B=Metal)", Float) = 0.0
        _OcclusionMap ("Occlusion Map", 2D) = "white" {}
        _OcclusionStrength ("Occlusion Strength", Range(0, 1)) = 1.0
        _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.0
        // Per-fighter real-time sweat & blood fluid dynamics inputs (set by FighterFluidSim via MaterialPropertyBlock)
        _FluidMap ("UV Fluid Advection Map (R=Blood, G=Sweat, B=Coag, A=Soak)", 2D) = "black" {}
        _FluidParams ("x=Sweat01, y=BloodScale, z=HeadY, w=FootY", Vector) = (0, 1, 1.62, 0.0)
        _FluidHeadPos ("xyz=HeadCenterWS, w=ActiveBleeds", Vector) = (0, 1.62, 0, 0)
        _FluidForward ("xyz=FighterForwardWS, w=GloveBloodSmear", Vector) = (0, 0, 1, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "../SoftbodyImpact.hlsl"

            TEXTURE2D(_BaseMap);            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap);   SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_OcclusionMap);       SAMPLER(sampler_OcclusionMap);
            TEXTURE2D(_FluidMap);           SAMPLER(sampler_FluidMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _BumpScale;
                half _Metallic;
                half _Smoothness;
                half _IsGltfMR;
                half _OcclusionStrength;
                half4 _EmissionColor;
                half _Cutoff;
            CBUFFER_END

            // Per-renderer fluid properties pushed by FighterFluidSim (outside CBUFFER so MaterialPropertyBlock updates cleanly).
            float4 _FluidParams;        // x = sweat01, y = bloodScale, z = headY, w = footY
            float4 _FluidHeadPos;       // xyz = headWS, w = activeBleedCount
            float4 _FluidForward;       // xyz = forwardWS, w = gloveBloodSmear
            // 6 anatomical head bleed anchors: L-Brow, R-Brow, L-Nostril, R-Nostril, Mouth/Lip, Cheek
            float4 _BleedAnchors[6];    // xyz = world anchor pos, w = cut severity (0..1)
            float4 _BleedFlows[6];      // x = drip length down body (m, 0..1.85), y = coag age (0..1), z = stream width (m), w = swell rim (0..1)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float4 tangentWS  : TEXCOORD3;
                half   fogFactor  : TEXCOORD4;
            };

            // High-frequency sparkle hash for realistic pinpoint sweat micro-beads (never alters base albedo).
            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            // World-space anatomical head-to-toe gravity rivulet cascade (100% seamless across head/neck/shirt/pants UV boundaries).
            // Returns: x = blood thickness (0..1), y = coagulation age (0..1), z = cut swell rim (0..1), w = unused.
            float4 EvaluateWorldBloodRivulets(float3 posWS, float3 normalWS, out float3 rivuletSlopeWS)
            {
                rivuletSlopeWS = float3(0, 0, 0);
                int count = (int)min(_FluidHeadPos.w, 6.0);
                float bloodScale = _FluidParams.y;
                if (count <= 0 || bloodScale <= 0.001) return float4(0, 0, 0, 0);

                float totalBlood = 0.0;
                float weightedCoag = 0.0;
                float maxSwell = 0.0;

                [loop]
                for (int k = 0; k < count; k++)
                {
                    float4 anc = _BleedAnchors[k];
                    float sev = anc.w * bloodScale;
                    if (sev <= 0.005) continue;

                    float4 flow = _BleedFlows[k];
                    float dripLen = max(flow.x, 0.015);
                    float coag = flow.y;
                    float baseWidth = max(flow.z, 0.006);

                    float3 d = posWS - anc.xyz;
                    float dropY = -d.y; // positive below the cut anchor

                    // 1. Localized cut wound + swollen glossy laceration rim around nose/brow/lip/cheek
                    float dist3 = length(d);
                    float cutRadius = lerp(0.010, 0.026, saturate(sev));
                    float woundCore = saturate(1.0 - dist3 / cutRadius);
                    woundCore = woundCore * woundCore;
                    float swellRing = saturate(1.0 - abs(dist3 - cutRadius * 0.85) / (cutRadius * 0.50)) * flow.w * saturate(sev);
                    maxSwell = max(maxSwell, swellRing);

                    // 2. Narrow gravity-driven meandering blood rivulets dripping from head down chin, neck, chest, torso, and legs!
                    float rivulet = 0.0;
                    if (dropY > -cutRadius && dropY < dripLen + 0.04)
                    {
                        float tDown = saturate(dropY / max(dripLen, 0.05));
                        float swayX = sin(dropY * 21.0 + k * 2.13) * 0.014 + sin(dropY * 47.0 + k * 5.7) * 0.005;
                        float swayZ = cos(dropY * 17.0 + k * 1.47) * 0.012 + cos(dropY * 39.0 + k * 3.1) * 0.004;
                        float2 horizOff = d.xz - float2(swayX, swayZ) * saturate(dropY * 5.0);

                        float radialMain = length(horizOff);
                        float widthHere = baseWidth * lerp(1.05, 0.65, tDown) * (0.75 + 0.45 * saturate(sev));
                        float frontMask = saturate(dot(normalWS, normalize(_FluidForward.xyz + float3(0, 0.15, 0))) * 0.65 + 0.55);
                        float torsoCylinder = saturate(1.0 - max(0.0, length(d.xz) - 0.22) / 0.12);

                        float headCap = smoothstep(-cutRadius, 0.008, dropY);
                        float tipTaper = 1.0 - smoothstep(dripLen - 0.05, dripLen + 0.012, dropY);
                        float teardropTip = exp(-pow((dropY - dripLen) / 0.018, 2.0)) * 0.50;
                        float effWidth = widthHere * (1.0 + teardropTip);

                        float mainCore = saturate(1.0 - radialMain / max(effWidth, 0.0035));
                        mainCore = mainCore * mainCore;

                        // Branching secondary trickle below neck (dropY > 0.16 m)
                        float2 branchOff = d.xz - float2(swayX * -1.35 + 0.032 * (k % 2 == 0 ? 1.0 : -1.0) * saturate((dropY - 0.14) * 3.0), swayZ * 1.15);
                        float branchCore = saturate(1.0 - length(branchOff) / max(effWidth * 0.65, 0.003));
                        branchCore = branchCore * branchCore * smoothstep(0.14, 0.28, dropY) * 0.78;

                        rivulet = max(mainCore, branchCore) * headCap * tipTaper * frontMask * torsoCylinder;

                        if (rivulet > 0.02)
                        {
                            float2 hDir = horizOff / max(radialMain, 0.001);
                            float edgeSlope = rivulet * (1.0 - rivulet) * 3.5;
                            rivuletSlopeWS += float3(hDir.x, -0.22 * teardropTip, hDir.y) * edgeSlope * saturate(sev);
                        }
                    }

                    float contrib = saturate(max(woundCore * 1.15, rivulet * 1.05)) * saturate(sev * 1.15);
                    if (contrib > 0.001)
                    {
                        float localCoag = saturate(coag * lerp(1.0, 0.55, saturate(dropY / max(dripLen, 0.1))));
                        weightedCoag += localCoag * contrib;
                        totalBlood = saturate(totalBlood + contrib);
                    }
                }

                float avgCoag = totalBlood > 0.001 ? saturate(weightedCoag / totalBlood) : 0.0;
                return float4(totalBlood, avgCoag, maxSwell, 0.0);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(v.normalOS);
                float3 tanWS = TransformObjectToWorldDir(v.tangentOS.xyz);

                // Deform opaque fighter body mesh + normals directly in world space from live soft-body dents.
                ApplySoftbodyRippleWS(posWS, normWS);

                o.positionWS = posWS;
                o.normalWS = normWS;
                o.tangentWS = float4(tanWS, v.tangentOS.w);
                o.positionCS = TransformWorldToHClip(posWS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // 100% original boxer albedo, normal, metallic/roughness, and occlusion maps preserved faithfully!
                half4 albedoAlpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;
                if (_Cutoff > 0.001h) clip(albedoAlpha.a - _Cutoff);

                half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _BumpScale);
                float3 nWS = normalize(i.normalWS);
                float3 tWS = normalize(i.tangentWS.xyz);
                float3 bWS = cross(nWS, tWS) * i.tangentWS.w;
                float3 normalWS = normalize(tWS * nTS.x + bWS * nTS.y + nWS * nTS.z);

                half4 mrSample = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, i.uv);
                half metallic = _IsGltfMR > 0.5h ? (mrSample.b * _Metallic) : (mrSample.r * _Metallic);
                half smoothness = _IsGltfMR > 0.5h ? saturate(1.0h - mrSample.g * (1.0h - _Smoothness)) : (mrSample.a * _Smoothness);
                half occSample = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, i.uv).g;
                half occlusion = lerp(1.0h, occSample, _OcclusionStrength);

                // --- REALISTIC SWEAT GLISTENING & ANATOMICAL BLOOD RIVULETS (PRESERVING ORIGINAL TEXTURES!) ---
                float headY = max(_FluidParams.z, 1.2);
                float footY = _FluidParams.w;
                float bodyH = saturate((i.positionWS.y - footY) / max(0.5, headY - footY));

                // #2 Anatomical sweat heatmap (strongest on forehead/face/neck/chest/shoulders; minimal on shoes/lower pants)
                float upperZone = smoothstep(0.25, 0.62, bodyH);
                float sweat01 = saturate(_FluidParams.x * upperZone);

                // #12 Sample GPU ping-pong UV fluid advection map ONLY for localized blood rivulets/smears (never muddies dry textures)
                half4 uvFluid = SAMPLE_TEXTURE2D(_FluidMap, sampler_FluidMap, i.uv);
                half uvBlood = smoothstep(0.14h, 0.55h, uvFluid.r) * (half)_FluidParams.y * 0.75h;
                half uvCoag = uvFluid.b;

                // #7, #8, #12, #15 World-space seamless anatomical head-to-toe blood rivulets
                float3 rivuletSlopeWS;
                float4 worldBleed = EvaluateWorldBloodRivulets(i.positionWS, normalWS, rivuletSlopeWS);

                half bloodThick = saturate(max(uvBlood, (half)worldBleed.x));
                half bloodCoag = saturate(lerp(uvCoag, (half)worldBleed.y, step(uvBlood, (half)worldBleed.x)));
                half cutSwell = (half)worldBleed.z;

                // Normal perturbation ONLY on crisp blood meniscus edges (original skin & cloth normals stay 100% clean!)
                float3 fluidNormalWS = normalize(normalWS + rivuletSlopeWS * 0.55);

                // #10 Subsurface arterial crimson -> deoxygenated venous maroon coagulation color shift
                half3 arterialRed = half3(0.62h, 0.018h, 0.020h);
                half3 venousMaroon = half3(0.20h, 0.010h, 0.012h);
                half3 bloodAlbedo = lerp(arterialRed, venousMaroon, bloodCoag);

                // Preserve 100% original boxer texture RGB; overlay ONLY crisp blood rivulets & localized cut rims!
                half3 albedo = albedoAlpha.rgb;
                half surfaceBloodMask = smoothstep(0.08h, 0.38h, bloodThick);
                albedo = lerp(albedo, bloodAlbedo, surfaceBloodMask * 0.90h);
                albedo = lerp(albedo, half3(0.68h, 0.05h, 0.05h), cutSwell * 0.45h);

                // Keep original material smoothness intact (prevents dark reflection-probe blackening); raise smoothness only on fresh blood
                half finalSmoothness = lerp(smoothness, lerp(0.88h, 0.42h, bloodCoag), surfaceBloodMask);

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = fluidNormalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                inputData.fogCoord = i.fogFactor;
                inputData.bakedGI = SampleSH(fluidNormalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.alpha = 1.0h;
                surfaceData.metallic = saturate(metallic * (1.0h - surfaceBloodMask));
                surfaceData.smoothness = saturate(finalSmoothness);
                surfaceData.occlusion = occlusion;
                surfaceData.emission = _EmissionColor.rgb;
                surfaceData.specular = half3(0.0, 0.0, 0.0);

                half4 col = UniversalFragmentPBR(inputData, surfaceData);

                // #1 & #3 Clean additive IOR 1.33 Wet Clearcoat Glisten + ultra-fine rolling sweat micro-glints (only catches light, NEVER darkens textures!)
                if (sweat01 > 0.02 || surfaceBloodMask > 0.02h || cutSwell > 0.02h)
                {
                    Light mainLight = GetMainLight(inputData.shadowCoord, i.positionWS, half4(1, 1, 1, 1));
                    float3 V = inputData.viewDirectionWS;
                    float3 L = mainLight.direction;
                    float3 H = normalize(L + V);
                    float NdotH = saturate(dot(fluidNormalWS, H));
                    float NdotV = saturate(dot(fluidNormalWS, V));
                    float NdotL = saturate(dot(fluidNormalWS, L));
                    half fresnel = 0.02h + 0.98h * pow(1.0h - (half)NdotV, 4.5h);

                    // Fine ~2.5 mm gravity-advected sweat micro-sparkle (only bright highlights on lit surfaces, zero blobs)
                    float3 beadGrid = floor((i.positionWS + float3(0, _Time.y * 0.035, 0)) * 340.0);
                    half microSparkle = step(0.90, Hash31(beadGrid)) * (half)sweat01;

                    // Crisp wet clearcoat lobe for sweat sheen + glossy wet blood rivulets
                    half sweatCoat = (pow(saturate((half)NdotH), 48.0h) * 0.28h + pow(saturate((half)NdotH), 140.0h) * 0.55h * microSparkle + fresnel * 0.14h)
                                   * (half)sweat01 * saturate((half)NdotL * 2.0h + 0.25h);
                    half bloodCoat = (pow(saturate((half)NdotH), 96.0h) * 0.65h + fresnel * 0.22h)
                                   * max(surfaceBloodMask * (1.0h - bloodCoag * 0.65h), cutSwell * 0.8h)
                                   * saturate((half)NdotL * 2.0h + 0.25h);

                    col.rgb += mainLight.color * (sweatCoat + bloodCoat * half3(1.0h, 0.82h, 0.82h)) * (0.45h + 0.55h * mainLight.shadowAttenuation);
                }

                col.rgb = MixFog(col.rgb, i.fogFactor);
                return col;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "../SoftbodyImpact.hlsl"

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings ShadowVert(Attributes v)
            {
                Varyings o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(v.normalOS);
                ApplySoftbodyRippleWS(posWS, normWS);
                o.positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, normWS, _LightDirection));
                #if UNITY_REVERSED_Z
                    o.positionCS.z = min(o.positionCS.z, o.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #else
                    o.positionCS.z = max(o.positionCS.z, o.positionCS.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                return o;
            }

            half4 ShadowFrag(Varyings i) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "../SoftbodyImpact.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings DepthVert(Attributes v)
            {
                Varyings o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(v.normalOS);
                ApplySoftbodyRippleWS(posWS, normWS);
                o.positionCS = TransformWorldToHClip(posWS);
                return o;
            }

            half4 DepthFrag(Varyings i) : SV_Target
            {
                return 0;
            }
            ENDHLSL
        }
    }
    Fallback "Universal Render Pipeline/Lit"
}
