#ifndef POBOX_SOFTBODY_IMPACT_INCLUDED
#define POBOX_SOFTBODY_IMPACT_INCLUDED

// Visual viscoelastic flesh-ripple & glove-compression helper for URP fighter shaders.
// Driven by SoftbodyImpactDeformer without touching MuJoCo's deterministic rigid bodies.
//   _PoBoxSoftPos[4] : xyz = impact world position, w = Gaussian radius (m)
//   _PoBoxSoftDir[4] : xyz = inward impact normal/velocity, w = current signed amplitude (m)
float4 _PoBoxSoftPos[4];
float4 _PoBoxSoftDir[4];
float _PoBoxSoftCount;

void ApplySoftbodyRippleWS(inout float3 positionWS, inout float3 normalWS)
{
    int count = (int)min(_PoBoxSoftCount, 4.0);
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        if (i >= count) break;
        float3 delta = positionWS - _PoBoxSoftPos[i].xyz;
        float radius = max(_PoBoxSoftPos[i].w, 0.02);
        float d2 = dot(delta, delta);
        float w = exp(-d2 / (radius * radius));
        float amp = _PoBoxSoftDir[i].w;
        float3 dir = _PoBoxSoftDir[i].xyz;
        // Compress inward at impact core and ripple outward around the perimeter ring.
        float ring = cos(sqrt(d2) / radius * 3.14159) * w;
        positionWS += dir * (amp * ring);
        normalWS = normalize(normalWS + (delta / (radius + 0.001)) * (amp * 3.0 * w));
    }
}

#endif
