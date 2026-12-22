// Battle Plan — attenuates blast layers where a raised shield slab blocks REACH (ground past the slab plane) or SIGHT (ground the slab hides from the camera; these layers are transparent above the shield and write no depth).
// Values arrive in WORLD metres through SetVector; feed them with BlastShadow.Apply. Slab count 0 returns early.
#ifndef BP_BLAST_SHADOW_INCLUDED
#define BP_BLAST_SHADOW_INCLUDED

// Declared by each shader inside its own UnityPerMaterial CBUFFER (SRP batcher compatibility); include this file after that block.
//   float4 _BlastShadow;     // xy blast origin (world xz), z slab count, w edge feather (m)
//   float4 _BlastSlab0;      // xy slab centre (world xz), zw slab plane normal (world xz)
//   float4 _BlastSlabEdge0;  // xy slab width axis (world xz), z half width, w top edge height (m)
//   float4 _BlastSlab1;
//   float4 _BlastSlabEdge1;

#define BP_SLAB_OPACITY 0.94

// Fraction from `from` to `ground` where the segment crosses the slab plane, or -1 outside its width; `within` is the feathered in-width factor.
float SlabCross(float2 ground, float2 from, float4 slab, float4 edge, float feather, out float within)
{
    within = 0.0;
    float2 ray = ground - from;
    float denom = dot(slab.zw, ray);
    if (abs(denom) < 1e-5)
        return -1.0;

    float travel = dot(slab.zw, slab.xy - from) / denom;
    if (travel <= 0.0 || travel >= 1.0)
        return -1.0;

    float2 crossing = from + ray * travel;
    float lateral = abs(dot(crossing - slab.xy, edge.xy));
    within = 1.0 - smoothstep(edge.z - feather, edge.z, lateral);
    return travel;
}

// 1 where the blast reaches this point, 0 behind the slab; matter above the top edge is not shadowed.
float SlabReach(float3 positionWS, float2 origin, float4 slab, float4 edge, float feather)
{
    float2 ground = positionWS.xz;
    float within;
    float travel = SlabCross(ground, origin, slab, edge, feather, within);
    if (travel < 0.0)
        return 1.0;

    float under = 1.0 - smoothstep(edge.w - feather, edge.w, positionWS.y * travel);

    // Measured from the slab so material banked against its foot still draws.
    float behind = smoothstep(0.0, feather, (1.0 - travel) * length(ground - origin));
    return 1.0 - within * behind * under;
}

// 1 where the camera sees this ground, BP_SLAB_OPACITY where the slab's body is in front of it.
float SlabSight(float3 positionWS, float4 slab, float4 edge, float feather)
{
    float3 eye = _WorldSpaceCameraPos;
    float within;
    float travel = SlabCross(positionWS.xz, eye.xz, slab, edge, feather, within);
    if (travel < 0.0)
        return 1.0;

    float height = lerp(eye.y, positionWS.y, travel);
    float under = 1.0 - smoothstep(edge.w - feather, edge.w, height);
    return 1.0 - within * under * BP_SLAB_OPACITY;
}

// How much of this pixel's layer survives every slab.
float BlastShadow(float3 positionWS)
{
    float slabs = _BlastShadow.z;
    if (slabs < 0.5)
        return 1.0;

    float2 origin = _BlastShadow.xy;
    float feather = max(_BlastShadow.w, 1e-3);

    float mask = min(
        SlabReach(positionWS, origin, _BlastSlab0, _BlastSlabEdge0, feather),
        SlabSight(positionWS, _BlastSlab0, _BlastSlabEdge0, feather)
    );
    if (slabs > 1.5)
    {
        mask = min(mask, SlabReach(positionWS, origin, _BlastSlab1, _BlastSlabEdge1, feather));
        mask = min(mask, SlabSight(positionWS, _BlastSlab1, _BlastSlabEdge1, feather));
    }
    return mask;
}

#endif
