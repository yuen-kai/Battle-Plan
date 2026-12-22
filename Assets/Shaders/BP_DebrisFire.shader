// Tones are Vector properties so no gamma conversion sits between the values authored in DebrisBurst.cs and the frame.
Shader "BattlePlan/DebrisFire"
{
    Properties
    {
        _MainTex ("Fire", 2D) = "white" {}
        _Tone ("Body Tone (linear)", Vector) = (0.62, 0.085, 0.015, 0)
        _CoreTone ("Core Tone (linear)", Vector) = (6.4, 5.0, 4.3, 0)
        _ToneFloor ("Tone Floor", Range(0, 2)) = 0.46
        _ToneSpread ("Tone Spread", Range(0, 2)) = 1.2
        _Cut ("Cut", Range(0, 2)) = 0.3
        _CoreCut ("Core Cut", Range(0, 2)) = 0.52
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
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest+40"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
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
                float4 _Tone;
                float4 _CoreTone;
                float _ToneFloor;
                float _ToneSpread;
                float _Cut;
                float _CoreCut;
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
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float3 positionWS : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 fire = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                clip(fire.a * IN.color.a * BlastShadow(IN.positionWS) - _Cut);

                // Green is the body's hot-to-cool structure.
                float3 body = _Tone.xyz * (_ToneFloor + fire.g * _ToneSpread);
                float core = saturate((fire.r - _CoreCut) * 22.0);
                return half4(body + _CoreTone.xyz * core, 1);
            }
            ENDHLSL
        }

        // Needed when the renderer primes depth: without it the forward pass fails ZTest Equal and the card vanishes.
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _Tone;
                float4 _CoreTone;
                float _ToneFloor;
                float _ToneSpread;
                float _Cut;
                float _CoreCut;
                float4 _BlastShadow;
                float4 _BlastSlab0;
                float4 _BlastSlabEdge0;
                float4 _BlastSlab1;
                float4 _BlastSlabEdge1;
            CBUFFER_END

            #include "BP_BlastShadow.hlsl"

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float3 positionWS : TEXCOORD1;
            };

            DepthVaryings DepthVert(DepthAttributes IN)
            {
                DepthVaryings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.color = IN.color;
                return OUT;
            }

            half4 DepthFrag(DepthVaryings IN) : SV_Target
            {
                half4 fire = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
                clip(fire.a * IN.color.a * BlastShadow(IN.positionWS) - _Cut);
                return 0;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
