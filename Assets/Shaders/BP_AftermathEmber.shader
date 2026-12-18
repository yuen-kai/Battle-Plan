// Battle Plan — spark thrown out of an aftermath, drawn as a comet rather than a dot.
// Aftermath.cs stretches the quad along the spark's screen velocity.
// Premultiplied rather than additive: additive output inherits the floor's green and blue and cannot hold saturation.
Shader "BattlePlan/AftermathEmber"
{
    Properties
    {
        [HDR] _CoreColor ("Core Color", Color) = (1.05, 0.78, 0.2, 1)
        [HDR] _TailColor ("Tail Color", Color) = (2.3, 0.52, 0.06, 1)
        _Intensity ("Intensity", Range(0, 4)) = 1
        _HeadY ("Head Position", Range(-0.5, 0.5)) = 0.3
        _TailY ("Tail Position", Range(-0.5, 0.5)) = -0.42
        _HeadWidth ("Head Width", Range(0.02, 0.5)) = 0.3
        _TailWidth ("Tail Width", Range(0.005, 0.3)) = 0.055
        _Solidity ("Spine Solidity", Range(1, 6)) = 2.6
        _TailAlpha ("Tail Coverage", Range(0, 1)) = 0.34
        _CoreCut ("Core Cut", Range(0.1, 0.95)) = 0.58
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
            "Queue" = "Transparent+70"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Forward"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CoreColor;
                half4 _TailColor;
                half _Intensity;
                half _HeadY;
                half _TailY;
                half _HeadWidth;
                half _TailWidth;
                half _Solidity;
                half _TailAlpha;
                half _CoreCut;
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
                float2 p = IN.uv - 0.5;
                float2 tailPoint = float2(0.0, _TailY);
                float2 headPoint = float2(0.0, _HeadY);
                float2 axis = headPoint - tailPoint;

                float along = saturate(dot(p - tailPoint, axis) / max(dot(axis, axis), 1e-5));
                float offAxis = length(p - (tailPoint + axis * along));
                float width = lerp(_TailWidth, _HeadWidth, along * along);

                float body = saturate(1.0 - offAxis / max(width, 1e-4));

                float coverage = saturate(body * _Solidity) * lerp(_TailAlpha, 1.0, along * along)
                    * BlastShadow(IN.positionWS);

                float heat = body * lerp(0.28, 1.0, along * along);
                float core =
                    saturate((body - _CoreCut) / max(1.0 - _CoreCut, 1e-3))
                    * smoothstep(0.55, 0.95, along);

                // Dimming has to take the coverage with it, or a spent spark leaves an opaque
                // black splinter on the board.
                half alpha = coverage * saturate(_Intensity);
                clip(alpha - 0.004);

                half3 emissive = _TailColor.rgb * heat + _CoreColor.rgb * core * core;
                return half4(emissive * (_Intensity * coverage), alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
