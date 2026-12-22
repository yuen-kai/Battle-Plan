// Battle Plan — the hole a dead unit leaves, on a quad laid flat over the cell it stood on.
// The quad is yawed so that +v points away from the viewer along the ground.
// The pit floor is the rim ellipse slid down the screen: between the outlines is inner wall, inside the lower one is floor.
// Colours arrive as LINEAR rgb through SetVector.
Shader "BattlePlan/DeathMark"
{
    Properties
    {
        _FloorColor ("Throat Floor (linear rgb)", Vector) = (0.0062, 0.0082, 0.0104, 1)
        _RubbleColor ("Lit Rubble (linear rgb)", Vector) = (0.0195, 0.0375, 0.0530, 1)
        _WallColor ("Inner Wall Rock (linear rgb)", Vector) = (0.0062, 0.0105, 0.0148, 1)
        _LipColor ("Broken Lip (linear rgb)", Vector) = (0.0290, 0.0385, 0.0455, 1)
        _GlowColor ("Void Light (linear rgb)", Vector) = (0.46, 3.80, 4.95, 1)
        _CoreColor ("Throat Light (linear rgb)", Vector) = (0.020, 0.135, 0.95, 1)
        _GlintColor ("Glint (linear rgb)", Vector) = (3.20, 4.60, 4.40, 1)
        _Glow ("Glow", Range(0, 1)) = 0
        _Fill ("Throat Fill", Range(0, 1.4)) = 0
        _CrackGlow ("Crack Glow", Range(0, 1)) = 0
        _Crack ("Crack Reach", Range(0, 1)) = 0
        _CrackLength ("Crack Length", Range(0, 1.2)) = 0.9
        _Radius ("Radius", Range(0, 1)) = 0.465
        _Rag ("Raggedness", Range(0, 0.6)) = 0.36
        _RagCount ("Rag Count", Float) = 3
        _Throat ("Throat Depth", Range(0.2, 1.6)) = 0.88
        _WallSoft ("Wall Base Softness", Range(0.01, 0.4)) = 0.09
        _CrestAt ("Crest Start", Range(0, 0.9)) = 0.30
        _LipWidth ("Near Lip Width", Range(0.02, 0.5)) = 0.16
        _Close ("Close", Range(0, 1.4)) = 0
        _CloseAxis ("Close Axis", Vector) = (0.6, -0.8, 0, 0)
        _Erode ("Erode", Range(-0.8, 1.3)) = -0.7
        _Grain ("Relief", Range(0, 1)) = 1
        _GrainScale ("Relief Scale", Float) = 168
        _CreviceScale ("Crevice Scale", Float) = 74
        _VeinScale ("Vein Scale", Float) = 41
        _Vein ("Vein", Range(0, 1.5)) = 0.7
        _Opacity ("Opacity", Range(0, 1)) = 1
        _Seed ("Seed", Float) = 0
        _Phase ("Phase", Float) = 0
        _EdgePixels ("Edge Pixels", Range(0.5, 4)) = 1.2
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
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _FloorColor;
                half4 _RubbleColor;
                half4 _WallColor;
                half4 _LipColor;
                half4 _GlowColor;
                half4 _CoreColor;
                half4 _GlintColor;
                half _Glow;
                half _Fill;
                half _CrackGlow;
                half _Crack;
                half _CrackLength;
                half _Radius;
                half _Rag;
                float _RagCount;
                half _Throat;
                half _WallSoft;
                half _CrestAt;
                half _LipWidth;
                half _Close;
                float4 _CloseAxis;
                half _Erode;
                half _Grain;
                float _GrainScale;
                float _CreviceScale;
                float _VeinScale;
                half _Vein;
                half _Opacity;
                float _Seed;
                float _Phase;
                half _EdgePixels;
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

            float DeathHash(float n)
            {
                return frac(sin(n) * 43758.5453);
            }

            // Distance to the nearest of three warped sine fronts: 0 on a crack, 1 well clear of one.
            float DeathCrackle(float2 p, float scale, float seed)
            {
                float2 f = p * scale;
                float a = sin(f.x * 1.13 + 1.2 * sin(f.y * 0.61 + seed) + seed);
                float b = sin(f.y * 0.97 - 1.1 * sin(f.x * 0.73 + seed * 1.7) + seed * 2.1);
                float c = sin((f.x * 0.62 + f.y * 0.79) * 1.31
                    + sin((f.x * 0.79 - f.y * 0.62) * 0.55 + seed) + seed * 0.7);
                return min(min(abs(a), abs(b)), abs(c));
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.uv - 0.5;
                float span = length(p);
                float radius = span * 2.0;
                float angle = atan2(p.y, p.x);
                float aa = max(fwidth(radius), 1e-6) * _EdgePixels;

                float rag =
                    sin(angle * _RagCount + _Phase) * 0.52 +
                    sin(angle * (_RagCount * 1.9 + 1.0) - _Phase * 0.6 + _Seed) * 0.31 +
                    sin(angle * (_RagCount * 3.3 + 2.0) + _Phase * 0.35 + _Seed * 1.7) * 0.17;

                float2 outward = p / max(span, 1e-5);
                float2 closing = normalize(_CloseAxis.xy + float2(1e-5, 1e-5));
                float lean = 0.55 + 0.45 * dot(outward, closing);
                float edge = max(_Radius * (1.0 + _Rag * rag) * saturate(1.0 - _Close * lean), 1e-5);

                half bore = saturate((edge - radius) / aa);

                float drift = _Phase * 0.25;
                float bite =
                    sin(p.x * 13.0 * 0.85 + drift + _Seed * 1.4) *
                    sin(p.y * 13.0 * 1.1 - drift * 0.76 + _Seed * 2.6) +
                    0.55 * sin((p.x + p.y) * 13.0 * 1.9 + drift * 0.52);
                float intact = 0.5 + 0.32 * bite;
                half inside = bore * saturate(
                    (intact - _Erode) / max(fwidth(intact) * _EdgePixels, 1e-5)
                );

                float fracture = 0.0;
                [unroll]
                for (int i = 0; i < 5; i++)
                {
                    float index = (float)i;
                    float aim = _Seed * 0.83 + index * 1.2566 + sin(_Seed + index * 2.7) * 0.66;
                    float delta = angle - aim + 0.14 * sin(radius * 7.0 + _Seed * 1.9 + index * 2.2);
                    delta = atan2(sin(delta), cos(delta));
                    float run =
                        _CrackLength
                        * (0.68 + 0.32 * DeathHash(_Seed * 1.7 + index * 5.3))
                        * saturate(_Crack * (1.35 - 0.6 * DeathHash(_Seed * 2.3 + index * 3.9)));
                    // Tapers from the torn boundary, not the nominal radius.
                    float along = saturate((run - radius) / max(run - edge, 1e-3));
                    float width = (0.100 + 0.092 * DeathHash(_Seed * 2.9 + index * 7.1)) * along;
                    fracture = max(fracture, saturate(1.0 - abs(delta) / max(width, 1e-5)));
                }
                fracture *= 1.0 - bore;
                half crackMask = saturate(
                    (fracture - 0.18) / max(fwidth(fracture) * _EdgePixels, 1e-5)
                );

                half alpha = max(inside, crackMask);
                clip(alpha - 0.004);

                // ---- pit ----
                float2 q = p * 2.0 / max(_Radius, 1e-4);
                float rim = length(q);
                float2 sunk = q + float2(0.0, _Throat);
                float below = length(sunk);

                // Wall features are indexed by angle around the sunk floor so they run down the shaft together.
                float around = atan2(sunk.y, sunk.x + 1e-5);
                float facet =
                    0.55 * sin(around * 6.0 + _Seed * 1.3) +
                    0.30 * sin(around * 11.0 - _Seed * 1.9) +
                    0.15 * sin(around * 3.0 + _Seed * 0.5);

                float wallBand = saturate((below - 1.0 - 0.075 * facet) / max(_WallSoft, 1e-4));
                float floorIn = 1.0 - wallBand;
                float sink = pow(saturate(1.0 - below), 0.85);
                float nearLip =
                    saturate((rim - (1.0 - _LipWidth)) / max(_LipWidth, 1e-4))
                    * saturate(-q.y - 0.15);

                float2 f = p * _GrainScale;
                float4 ax = float4(1.00, 0.63, 1.71, 2.90);
                float4 ay = float4(0.31, 1.44, -1.13, 2.30);
                float4 amp = float4(0.62, 0.44, 0.29, 0.24);
                float4 phase = float4(
                    _Seed * 3.1, _Seed * 1.7 + 1.9, _Seed * 0.9 + 3.6, _Seed * 2.4 + 5.1
                );
                float4 arg = f.x * ax + f.y * ay + phase;
                float4 ca = cos(arg);
                float slopeX = dot(amp * ax, ca);
                float slopeY = dot(amp * ay, ca);

                // One key light, flipped between the wall and floor surfaces.
                float2 key = float2(-0.26 + 0.50 * floorIn, -0.97 + 1.94 * floorIn);
                float facing = dot(float2(slopeX, slopeY), key) / (length(key) * 1.6);
                float shade = saturate(0.5 + 0.5 * tanh(facing * 1.5 * _Grain));

                float crevice = pow(
                    saturate(1.0 - DeathCrackle(p, _CreviceScale, _Seed) / 0.30), 1.5
                );
                float vein = pow(
                    saturate(1.0 - DeathCrackle(p, _VeinScale, _Seed * 2.3 + 4.0) / 0.07), 2.0
                );
                vein *= _Vein * pow(sink, 1.6) * (0.4 + 0.6 * shade);

                float2 r = p * _GrainScale * float2(0.62, 0.16);
                float runnel =
                    0.6 * sin(r.x * 1.07 + 0.8 * sin(r.y * 1.3 + _Seed) + _Seed * 2.6) +
                    0.4 * sin(r.x * 2.13 - 0.5 * sin(r.y * 0.9 - _Seed) + _Seed);

                // ---- matter ----
                float boulder = 0.5 + 0.5
                    * sin(p.x * _GrainScale * 0.27 + _Seed * 2.0)
                    * sin(p.y * _GrainScale * 0.21 - _Seed * 1.1);
                float rockAmount = shade * (0.72 + 0.28 * boulder)
                    * (1.0 - 0.85 * crevice) * (1.0 - 0.30 * sink);
                half3 rock = lerp(_FloorColor.rgb, _RubbleColor.rgb, rockAmount);
                rock = lerp(rock, _WallColor.rgb, wallBand * 0.85);
                rock = lerp(rock, _LipColor.rgb, nearLip);

                // ---- light ----
                // 1 against the rim, 0 at the base where the wall meets the floor.
                float upWall = saturate((rim - _CrestAt) / max(1.0 - _CrestAt, 1e-4));
                float fall = 0.18 + 0.82 * pow(upWall, 0.8);

                float plane = 0.5 + 0.5 * facet;
                float groove = pow(saturate(1.0 - abs(facet) / 0.13), 1.4);
                float wallLight = wallBand * fall
                    * (0.56 + 0.44 * plane)
                    * (0.82 + 0.18 * shade)
                    * (1.0 - 0.85 * groove) * (1.0 - 0.40 * crevice)
                    * (0.90 + 0.10 * saturate(0.5 + 0.5 * runnel));

                // _Fill holds the throat full while the body is still sinking.
                float throatLight = min(
                    floorIn * saturate(1.0 - sink * 2.6) * (0.05 + 0.16 * shade)
                    + _Fill * floorIn * saturate(1.0 - 0.35 * sink),
                    1.35
                );

                float glint = pow(saturate((rim - 0.90) / 0.10), 2.0) * wallBand
                    * saturate((DeathCrackle(p, _CreviceScale * 0.6, _Seed + 9.0) - 0.72) / 0.24);

                half3 light = (
                    _GlowColor.rgb * wallLight
                    + _CoreColor.rgb * (throatLight + vein * 2.4)
                    + _GlintColor.rgb * glint
                ) * _Glow;

                // ---- fissures ----
                half3 fissure = lerp(
                    _LipColor.rgb, _FloorColor.rgb, saturate((fracture - 0.18) / 0.34)
                );
                fissure += _CoreColor.rgb
                    * (_CrackGlow * 1.5 * pow(saturate((fracture - 0.46) / 0.22), 1.3));
                fissure += _GlowColor.rgb
                    * (_CrackGlow * (0.30 + 0.54 * saturate(0.5 + 0.5 * runnel))
                        * pow(saturate((fracture - 0.62) / 0.20), 1.2));

                half3 color = lerp(fissure, rock + light, inside);
                return half4(color, alpha * _Opacity);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
