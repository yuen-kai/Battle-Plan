// Drawn on camera-facing quads; drive every property per-instance from AbilityWindup.cs.
Shader "BattlePlan/WindupCharge"
{
    Properties
    {
        [HDR] _CoreColor ("Lit Face", Color) = (0.9, 3, 1.78, 1)
        [HDR] _EdgeColor ("Hot Face", Color) = (1.152, 3.84, 2.28, 1)
        [HDR] _DeepColor ("Unlit Face", Color) = (0.522, 1.74, 1.032, 1)
        [HDR] _GlintColor ("Glint Colour", Color) = (3.2, 3.5, 3.4, 1)
        _KeyColor ("Keyline Colour", Color) = (0.008, 0.017, 0.014, 1)

        _BladeMode ("Blade Mode", Range(0, 1)) = 0
        _Fill ("Fill", Range(0, 1)) = 1
        _Glint ("Glint Strength", Range(0, 2)) = 1
        _LightDir ("Key Direction", Vector) = (1, 0.3, 0, 0)
        _KeyWidth ("Keyline Width", Range(0, 0.4)) = 0.07
        _Seed ("Seed", Float) = 0
    }

    SubShader
    {
        Tags
        {
            // After the hazard plate.
            "RenderType" = "Transparent"
            "Queue" = "Transparent+50"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "Forward"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _CoreColor;
                float4 _EdgeColor;
                float4 _DeepColor;
                float4 _GlintColor;
                float4 _KeyColor;
                float _BladeMode;
                float _Fill;
                float _Glint;
                float4 _LightDir;
                float _KeyWidth;
                float _Seed;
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

            half4 frag(Varyings IN) : SV_Target
            {
                float2 q = (IN.uv - 0.5) * 2.0;
                // Blades are scaled hard along one axis, so the two directions cannot share one
                // antialiasing width. Both are taken here, outside every branch.
                float2 pixelQ = max(fwidth(q), 1e-4);
                float aa = max(pixelQ.x, pixelQ.y);
                float2 key = normalize(_LightDir.xy + float2(1e-5, 0));

                float3 col;
                float cover;

                if (_BladeMode > 0.5)
                {
                    float along = saturate((q.x + 1.0) * 0.5);
                    float taper = 2.0 * along - 1.0;
                    float spine = 0.72 * sin(_Seed) * (along - along * along);
                    float halfWidth = sqrt(saturate(1.0 - taper * taper)) * (0.42 + 0.58 * along);
                    float offset = q.y - spine;

                    cover = saturate((halfWidth - abs(offset)) / pixelQ.y + 0.5)
                        * saturate((1.0 - abs(q.x)) / pixelQ.x + 0.5);

                    float lateral = clamp(offset / max(halfWidth, 1e-3), -1.0, 1.0);
                    float3 normal = normalize(
                        float3(0.30, lateral * 0.95, sqrt(saturate(1.0 - lateral * lateral)) * 0.75)
                    );
                    float facing = saturate(dot(normal, normalize(float3(key, 0.5))));
                    float shade = saturate(0.26 + 0.82 * facing) * (0.54 + 0.46 * along);

                    col = lerp(_DeepColor.rgb, _CoreColor.rgb, smoothstep(0.20, 0.62, shade));
                    col = lerp(col, _EdgeColor.rgb, pow(saturate((along - 0.68) / 0.32), 1.6));

                    // Past the shoulders the keyline tracks local width so it never swallows a tip.
                    float keyIn = max(halfWidth - _KeyWidth, halfWidth * 0.4);
                    float rim = saturate(
                        cover - saturate((keyIn - abs(offset)) / pixelQ.y + 0.5)
                    );
                    col = lerp(col, _KeyColor.rgb, rim * saturate(0.32 + 0.9 * (1.0 - facing)));
                }
                else
                {
                    float radius = length(q);
                    float around = atan2(q.y, q.x);
                    float edge = 1.0
                        - 0.045 * sin(around * 3.0 + _Seed)
                        - 0.026 * sin(around * 5.0 - _Seed * 1.7);
                    cover = saturate((edge - radius) / aa + 0.5);

                    float3 normal = float3(q, sqrt(saturate(1.0 - min(radius * radius, 1.0))));
                    float facing = saturate(dot(normal, normalize(float3(key * 0.92, 0.42))));
                    col = lerp(_DeepColor.rgb, _CoreColor.rgb, pow(facing, 0.62));

                    float furnace = saturate(1.0 - length(q - key * 0.26) / 0.62);
                    col = lerp(col, _EdgeColor.rgb, furnace * furnace * 0.88);

                    float chordAt = dot(q, float2(-0.51, 0.86)) * 3.1 + _Seed * 0.4;
                    float chord = 0.5 - abs(frac(chordAt) - 0.5);
                    col *= 1.0 + 0.32 * saturate((0.115 - chord) / (aa * 2.4) + 0.5);

                    float glint = smoothstep(0.33, 0.145, length(q - key * 0.34));
                    col = lerp(col, _GlintColor.rgb, saturate(glint * _Glint));

                    float rim = saturate(
                        cover - saturate((edge - _KeyWidth - radius) / aa + 0.5)
                    );
                    float away = saturate(0.5 - 0.5 * dot(q / max(radius, 1e-4), key));
                    col = lerp(col, _KeyColor.rgb, rim * saturate(0.3 + 1.1 * away));
                }

                float alpha = cover * _Fill;
                return half4(col * alpha, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
