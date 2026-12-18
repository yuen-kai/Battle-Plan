// Tones are Vectors so no gamma conversion sits between the values authored in DebrisBurst.cs and the frame.
// Colour is premultiplied because the same alpha both carries it and cuts the floor underneath.
Shader "BattlePlan/DebrisBed"
{
    Properties
    {
        _MainTex ("Scorch", 2D) = "white" {}
        _BedTone ("Bed Tone (linear)", Vector) = (0.150, 0.030, 0.010, 0)
        _BedSeam ("Bed Seam Tone (linear)", Vector) = (0.245, 0.052, 0.014, 0)
        _Lay ("Bed Clock", Float) = 0
        _Cover ("Bed Cover", Range(0, 1)) = 0.62
        _Density ("Density", Range(0, 1)) = 1
        _Cut ("Cut", Range(0, 1)) = 0.1
        _Edge ("Edge", Range(1, 40)) = 12
        _Cool ("Cool", Float) = 0
        _Bite ("Ash Bite", Range(0, 0.5)) = 0.26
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
            "Queue" = "Transparent+2"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _BedTone;
                float4 _BedSeam;
                float _Lay;
                float _Cover;
                float _Density;
                float _Cut;
                float _Edge;
                float _Cool;
                float _Bite;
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
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 mark = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);

                // Shares the char's silhouette and per-patch heat rank so both cards flake away together.
                float cooled = saturate((_Cool - mark.b) * 2.2);
                clip(mark.a - _Cut - cooled * _Bite);

                float density = saturate((mark.a - _Cut) * _Edge) * _Density;
                float body = saturate(density * (0.30 + mark.g * 1.15));

                float arrive = saturate((_Lay - mark.b * 0.5) * 6.0);
                float cover = saturate(_Cover * arrive * body * (1.0 - 0.72 * cooled));
                cover *= BlastShadow(IN.positionWS);
                clip(cover - 0.004);

                float3 bed = lerp(_BedTone.xyz, _BedSeam.xyz, saturate(mark.r * 1.1));
                return half4(bed * cover, cover);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
