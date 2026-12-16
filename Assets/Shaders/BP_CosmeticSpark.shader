// Battle Plan — four-point glint for cosmetic level sparkles.
// Additive light rather than matter, so it never reads as debris from a hit. Hue comes from the
// material so it stays HDR; particle vertex colour carries the fade.
Shader "BattlePlan/CosmeticSpark"
{
    Properties
    {
        [HDR] _Color ("Colour", Color) = (1, 0.8, 0.4, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+45"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "Forward"
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 d = (IN.uv - 0.5) * 2.0;
                float2 a = abs(d);
                half core = exp(-dot(d, d) * 10.0);
                half rays = saturate(1.0 - a.x * 7.0) * saturate(1.0 - a.y)
                    + saturate(1.0 - a.y * 7.0) * saturate(1.0 - a.x);
                half glint = saturate(core + rays * 0.7) * (1.0 - smoothstep(0.85, 1.0, length(d)));
                return half4(_Color.rgb * IN.color.rgb * glint * IN.color.a, 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
