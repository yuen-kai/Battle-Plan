// Battle Plan — burn multiplied into the ground under an impact. A per-channel multiply, not an alpha blend, so it lands as scorch colour; depth is Beer-Lambert (multiplier raised to density).
// _Seed decorrelates hits on one board.
Shader "BattlePlan/AftermathScorch"
{
    Properties
    {
        _MarkColor ("Char Multiplier", Color) = (0.44, 0.255, 0.115, 1)
        _EdgeColor ("Rim Multiplier", Color) = (0.74, 0.6, 0.445, 1)
        _AshColor ("Cooled Ash Multiplier", Color) = (0.78, 0.66, 0.54, 1)
        _Opacity ("Density", Range(0, 1)) = 1
        _Ash ("Ash Creep", Range(0, 1)) = 0
        _AshScale ("Ash Scale", Float) = 4.4
        _Drift ("Smoulder Drift", Float) = 0
        _RimAlpha ("Rim Density", Range(0, 1)) = 0.34
        _EdgeCut ("Edge Cut", Range(0, 0.3)) = 0.05
        _EdgePixels ("Edge Width (pixels)", Range(0.5, 6)) = 2.2
        _CoreDepth ("Core Depth", Range(0.05, 1)) = 0.42
        _LobeCount ("Lobe Count", Range(1, 5)) = 4
        _Spread ("Lobe Spread", Range(0, 0.4)) = 0.28
        _MinLobe ("Min Lobe Radius", Range(0.05, 0.4)) = 0.15
        _MaxLobe ("Max Lobe Radius", Range(0.1, 0.5)) = 0.27
        _Knit ("Knit", Range(0.01, 0.5)) = 0.14
        _Warp ("Domain Warp", Range(0, 0.4)) = 0.145
        _WarpScale ("Warp Scale", Float) = 3.6
        _Bays ("Bay Depth", Range(0, 1.2)) = 0.48
        _BayScale ("Bay Frequency", Float) = 0.36
        _Grit ("Rim Grit", Range(0, 0.5)) = 0.14
        _GritScale ("Grit Frequency", Float) = 1.3
        _NoiseScale ("Mottle Scale", Float) = 7.5
        _Mottle ("Mottle", Range(0, 0.8)) = 0.3
        _Soot ("Lip Soot Density", Range(0, 1)) = 0.78
        _SootBand ("Lip Soot Band", Range(0.01, 0.4)) = 0.06
        _SootCut ("Lip Soot Cut", Range(0.3, 0.95)) = 0.68
        _SootScale ("Lip Soot Scale", Float) = 17
        _SpatterAmount ("Spatter Amount", Range(0, 1)) = 0.55
        _RayFrequency ("Ejecta Frequency", Float) = 3.4
        _FringeCut ("Ejecta Cut", Range(0.3, 0.9)) = 0.605
        _Seed ("Seed", Float) = 0
        _BlastShadow ("Blast Shadow (originX, originZ, slabs, feather)", Vector) = (0, 0, 0, 0.3)
        _BlastSlab0 ("Slab 0 (centreX, centreZ, normalX, normalZ)", Vector) = (0, 0, 0, 0)
        _BlastSlabEdge0 ("Slab 0 Edge (rightX, rightZ, halfWidth, top)", Vector) = (0, 0, 0, 0)
        _BlastSlab1 ("Slab 1 (centreX, centreZ, normalX, normalZ)", Vector) = (0, 0, 0, 0)
        _BlastSlabEdge1 ("Slab 1 Edge (rightX, rightZ, halfWidth, top)", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+10"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Forward"
            Blend DstColor Zero, Zero One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _MarkColor;
                half4 _EdgeColor;
                half4 _AshColor;
                half _Opacity;
                half _Ash;
                float _AshScale;
                float _Drift;
                half _RimAlpha;
                half _EdgeCut;
                half _EdgePixels;
                half _CoreDepth;
                float _LobeCount;
                half _Spread;
                half _MinLobe;
                half _MaxLobe;
                half _Knit;
                half _Warp;
                float _WarpScale;
                half _Bays;
                float _BayScale;
                half _Grit;
                float _GritScale;
                float _NoiseScale;
                half _Mottle;
                half _Soot;
                half _SootBand;
                half _SootCut;
                float _SootScale;
                half _SpatterAmount;
                float _RayFrequency;
                half _FringeCut;
                float _Seed;
                float4 _BlastShadow;
                float4 _BlastSlab0;
                float4 _BlastSlabEdge0;
                float4 _BlastSlab1;
                float4 _BlastSlabEdge1;
            CBUFFER_END

            #include "BP_BlastShadow.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            float ScorchHash1(float n)
            {
                return frac(sin(n * 12.9898) * 43758.5453123);
            }

            float3 ScorchHash3(float n)
            {
                float3 s = float3(n * 12.9898, n * 78.233 + 2.7, n * 39.425 + 6.1);
                return frac(sin(s) * float3(43758.5453, 22578.1459, 19642.3491));
            }

            float ScorchValue(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = ScorchHash1(cell.x + cell.y * 57.0);
                float b = ScorchHash1(cell.x + 1.0 + cell.y * 57.0);
                float c = ScorchHash1(cell.x + (cell.y + 1.0) * 57.0);
                float d = ScorchHash1(cell.x + 1.0 + (cell.y + 1.0) * 57.0);
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float ScorchFbm(float2 p)
            {
                float sum = 0.0;
                float amplitude = 0.5;
                for (int i = 0; i < 3; i++)
                {
                    sum += ScorchValue(p) * amplitude;
                    p *= 2.09;
                    amplitude *= 0.5;
                }
                return sum / 0.875;
            }

            float ScorchSmoothMax(float a, float b, float k)
            {
                float h = saturate(0.5 + 0.5 * (a - b) / max(k, 1e-4));
                return lerp(b, a, h) + k * h * (1.0 - h);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 raw = IN.uv - 0.5;
                float2 warp = float2(
                    ScorchFbm(raw * _WarpScale + _Seed * 0.61),
                    ScorchFbm(raw * _WarpScale + _Seed * 0.61 + 7.9)
                ) - 0.5;
                float2 p = raw + warp * _Warp;

                int count = (int)max(1.0, _LobeCount);
                float unioned = -8.0;
                for (int i = 0; i < 5; i++)
                {
                    if (i >= count)
                        break;

                    float3 h = ScorchHash3(_Seed * 2.7 + i * 5.13 + 0.9);
                    float2 center = i == 0
                        ? (h.xy - 0.5) * (_Spread * 0.3)
                        : (h.xy - 0.5) * _Spread;
                    float radius = i == 0 ? _MaxLobe : lerp(_MinLobe, _MaxLobe * 0.82, h.z);
                    unioned = ScorchSmoothMax(
                        unioned,
                        1.0 - length(p - center) / max(radius, 1e-4),
                        _Knit
                    );
                }

                float angle = atan2(raw.y, raw.x);
                float radial = length(raw);

                // Cut on the outline's direction rather than position; faded toward the centre, where direction is undefined.
                float2 heading = radial > 1e-5 ? raw / radial : float2(1.0, 0.0);
                float shaped =
                    unioned
                    + (
                        (ScorchFbm(heading * _BayScale + _Seed * 1.13) - 0.5) * _Bays
                        + (ScorchFbm(heading * _GritScale + _Seed * 2.71 + 4.3) - 0.5) * _Grit
                    ) * saturate(radial * 12.0);

                float2 drift = float2(_Drift, _Drift * 0.63);
                float mottle = ScorchFbm(p * _NoiseScale + _Seed * 4.3 + drift);
                // Normalised by the boundary's screen-space gradient to hold a two-pixel edge at any scale.
                float boundary =
                    saturate((shaped - _EdgeCut) / max(fwidth(shaped) * _EdgePixels, 1e-5));
                float core = saturate(shaped / max(_CoreDepth, 1e-3));

                half density =
                    _Opacity * boundary * lerp(_RimAlpha, 1.0, core)
                    * lerp(1.0 - _Mottle, 1.0, mottle);

                float sootField = ScorchFbm(p * _SootScale + _Seed * 6.7 + drift * 0.4);
                float soot =
                    saturate((sootField - _SootCut) / max(fwidth(sootField) * _EdgePixels, 1e-5))
                    * (1.0 - saturate(abs(shaped - _EdgeCut) / max(_SootBand, 1e-3)));

                float rays = ScorchFbm(float2(angle * _RayFrequency, radial * 11.0) + _Seed * 1.7);
                float band =
                    smoothstep(-0.30, -0.16, shaped) * (1.0 - smoothstep(-0.06, 0.05, shaped));
                float fringe =
                    saturate((rays - _FringeCut) / max(fwidth(rays) * _EdgePixels, 1e-5))
                    * band
                    * (1.0 - smoothstep(0.36, 0.5, radial));
                density = max(density, fringe * _Opacity * _SpatterAmount);
                density = max(density, soot * _Opacity * _Soot);

                density *= BlastShadow(IN.positionWS);
                clip(density - 0.004);

                half3 burn = lerp(_EdgeColor.rgb, _MarkColor.rgb, core);
                burn = lerp(burn, _MarkColor.rgb, soot * 0.7 * (1.0 - core));
                float ash =
                    saturate(
                        (ScorchFbm(p * _AshScale + _Seed * 8.9 + drift * 0.7) - (0.82 - _Ash * 0.46))
                        / 0.20
                    ) * 0.72;
                burn = lerp(burn, _AshColor.rgb, ash);

                return half4(pow(max(burn, 1e-4), density), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
