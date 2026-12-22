Shader "BattlePlan/Range"
{
    Properties
    {
        _BaseColor ("Tint", Color) = (0.1, 0.8, 1, 0.16)
        _Edges ("West East South North", Vector) = (1,1,1,1)
        _Corners ("SW SE NW NE", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseColor;
                float4 _Edges;
                float4 _Corners;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 cell : TEXCOORD0;
            };

            Varyings vert(float3 positionOS : POSITION)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(positionOS);
                output.cell = positionOS.xz * 0.1;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 p = input.cell;
                float2 d = 0.5 - abs(p);
                float2 side = step(0, p);
                float2 edge = lerp(_Edges.xz, _Edges.yw, side);
                float2 rows = lerp(_Corners.xz, _Corners.yw, side.x);
                float corner = lerp(rows.x, rows.y, side.y);

                // Round exposed turns and bridge the inside of a step across the diagonal tile.
                float2 inset = d + 1 - edge;
                float radius = 0.11;
                float2 q = radius - inset;
                float dist = radius - length(max(q, 0)) - min(max(q.x, q.y), 0);
                dist = min(dist, length(d) + 1 - corner + edge.x + edge.y);

                float pixel = max(length(fwidth(p)), 0.001);
                float width = max(0.038, pixel * 0.92);
                float stroke = 1 - smoothstep(width * 0.5 - pixel * 0.4, width * 0.5 + pixel * 0.4, abs(dist - width * 0.5));
                float glow = exp2(-14 * abs(dist - width * 0.5));
                float grid = 1 - smoothstep(0, pixel, min(d.x, d.y));
                float fill = _BaseColor.a * smoothstep(0, pixel, dist) * (1 - grid * 0.65);
                half3 color = lerp(_BaseColor.rgb, 1, stroke * 0.56);
                return half4(color, saturate(fill + glow * 0.38 + stroke));
            }
            ENDHLSL
        }
    }
}
