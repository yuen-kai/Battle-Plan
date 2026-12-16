// Battle Plan — cosmetic level highlight drawn over a unit's own body.
// A copy of each body renderer wears this, so the light hugs the silhouette on any model without
// touching the character's materials. Fresnel edge for the trim, an optional band that sweeps up
// the body for the shimmer. _BaseY and _Height come per unit from UnitCosmetics.
Shader "BattlePlan/CosmeticRim"
{
    Properties
    {
        [HDR] _RimColor ("Rim Colour", Color) = (0.66, 0.9, 1, 1)
        _RimPower ("Rim Power", Range(0.5, 8)) = 3
        _RimIntensity ("Rim Intensity", Range(0, 8)) = 1
        _PulseSpeed ("Pulse Speed", Float) = 0
        _PulseAmount ("Pulse Amount", Range(0, 1)) = 0
        _SweepIntensity ("Sweep Intensity", Range(0, 8)) = 0
        _SweepSpeed ("Sweep Speed", Float) = 0.5
        _SweepWidth ("Sweep Width", Range(0.01, 1)) = 0.12
        _BaseY ("Body Base Y", Float) = 0
        _Height ("Body Height", Float) = 1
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
            Blend One One
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _RimColor;
                half _RimPower;
                half _RimIntensity;
                half _PulseSpeed;
                half _PulseAmount;
                half _SweepIntensity;
                half _SweepSpeed;
                half _SweepWidth;
                float _BaseY;
                float _Height;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 normal = normalize(IN.normalWS);
                float3 view = normalize(GetWorldSpaceViewDir(IN.positionWS));
                half facing = 1.0 - saturate(dot(normal, view));
                half rim = pow(facing, _RimPower);

                half pulse = 1.0 + _PulseAmount * sin(_Time.y * _PulseSpeed);

                half height = saturate((IN.positionWS.y - _BaseY) / max(_Height, 0.001));
                half sweepCentre = frac(_Time.y * _SweepSpeed) * 1.6 - 0.3;
                half band = 1.0 - smoothstep(0.0, _SweepWidth, abs(height - sweepCentre));
                half sweep = band * _SweepIntensity * (0.3 + rim);

                half3 colour = _RimColor.rgb * (rim * _RimIntensity * pulse + sweep);
                return half4(colour, 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
