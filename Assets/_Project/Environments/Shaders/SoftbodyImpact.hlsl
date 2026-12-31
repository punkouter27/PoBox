#ifndef POBOX_SOFTBODY_IMPACT_INCLUDED
#define POBOX_SOFTBODY_IMPACT_INCLUDED

// Real-time viscoelastic + viscoplastic softbody denting for URP fighter & bag shaders.
// Driven by SoftbodyImpactDeformer without modifying MuJoCo's deterministic rigid bodies.
//   _PoBoxSoftPos[12] : xyz = impact world position, w = dent footprint radius (m)
//   _PoBoxSoftDir[12] : xyz = inward punch direction (unit), w = current inward dent depth (m, >= 0)
//   _PoBoxSoftWave[12]: x = wave phase (rad), y = propagating ripple amp, z = bruise/heat (0..1), w = age (s)
float4 _PoBoxSoftPos[12];
float4 _PoBoxSoftDir[12];
float4 _PoBoxSoftWave[12];
float _PoBoxSoftCount;

void ApplySoftbodyRippleWS(inout float3 positionWS, inout float3 normalWS)
{
    int count = (int)min(_PoBoxSoftCount, 12.0);
    if (count <= 0) return;

    float3 totalDisp = 0.0;
    float3 totalNormalDelta = 0.0;

    [loop]
    for (int i = 0; i < count; i++)
    {
        float3 impactPos = _PoBoxSoftPos[i].xyz;
        float radius = max(_PoBoxSoftPos[i].w, 0.025);
        float depth = _PoBoxSoftDir[i].w;
        if (abs(depth) < 1e-5) continue;

        float3 dir = _PoBoxSoftDir[i].xyz;
        float3 delta = positionWS - impactPos;
        float d2 = dot(delta, delta);
        float maxR2 = radius * radius * 5.2;
        if (d2 > maxR2) continue;

        float u2 = d2 / (radius * radius);
        float u = sqrt(u2);

        // Concave crater core caves inward (+dir); volume-preserving outer rim bulges outward (-dir).
        float crater = exp(-u2 * 1.15);
        float rim = 0.24 * u2 * exp(-u2 * 0.90);
        // Propagating damped skin-ripple ring (cheek/jaw/rib harmonic recoil).
        float wavePhase = _PoBoxSoftWave[i].x;
        float waveAmp = _PoBoxSoftWave[i].y;
        float shockRing = sin(u * 6.5 - wavePhase) * exp(-u2 * 0.72) * waveAmp * 0.28;
        float profile = crater - rim + shockRing;

        // Only dent vertices roughly on the struck side (prevents punch-through on thin limbs/head back).
        float facing = saturate(dot(normalWS, -dir) * 0.65 + 0.55);
        float disp = depth * profile * facing;
        totalDisp += dir * disp;

        // Analytical radial slope tilts the surface normal inward into the crater so lights cast crisp dent shadows.
        float dProfileDu = exp(-u2 * 1.15) * (-2.3 * u)
                         - 0.24 * exp(-u2 * 0.90) * (2.0 * u - 1.8 * u * u2)
                         + (6.5 * cos(u * 6.5 - wavePhase) - 1.44 * u * sin(u * 6.5 - wavePhase)) * exp(-u2 * 0.72) * waveAmp * 0.28;
        float3 radial = delta / max(u * radius, 0.002);
        // Project radial onto tangent plane perpendicular to impact dir for crisp crater rim shading.
        float3 tangentRadial = radial - dir * dot(radial, dir);
        totalNormalDelta += tangentRadial * (dProfileDu * (depth / radius) * facing * 2.2);
    }

    positionWS += totalDisp;
    normalWS = normalize(normalWS + totalNormalDelta);
}

#endif
