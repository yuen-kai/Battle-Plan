// Drawn on a flat Quad just above the unit's base plate; every property is driven from AbilityStatusRing.cs.
// A single premultiplied pass (One OneMinusSrcAlpha): alpha darkens the socket and rgb adds the charge.
// URP draws one pass per shader tag, so a second untagged pass would be silently dropped.
Shader "BattlePlan/AbilityRing"
{
    Properties
    {
        _QuadSize ("Quad World Size", Float) = 2
        _Radius ("Dial Radius", Float) = 0.8
        _Thickness ("Dial Thickness", Float) = 0.15
        _Slots ("Cooldown Slots", Float) = 3
        _Charge ("Charged Slots", Float) = 0
        _Gap ("Slot Gap", Float) = 0.085
        _SocketFloor ("Empty Socket Floor", Range(0, 1)) = 0.2
        [HDR] _ChargeColor ("Charged Colour", Color) = (1.93, 0.72, 0.02, 1)
        [HDR] _HeadColor ("Charging Head Colour", Color) = (3.4, 2, 0.7, 1)
        _Ready ("Ready", Range(0, 1)) = 0
        _Flash ("Charge Flash", Range(0, 1)) = 0
        _PulseSpeed ("Ready Pulse Speed", Float) = 0.75
        _PulseAmount ("Ready Pulse Amount", Range(0, 1)) = 0.28
        _CoreStrength ("Ready Core Strength", Range(0, 1)) = 0.13
        _Intensity ("Intensity", Range(0, 4)) = 1
    }

    SubShader
    {
        Tags
        {
            // After the wind-up plate (2910) and move-range highlight (3000), before the vision cone and explosion
            // effects (3020+) and smoke (3050).
            "RenderType" = "Transparent"
            "Queue" = "Transparent+5"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "ChargeDial"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #define BP_TAU 6.2831853

            CBUFFER_START(UnityPerMaterial)
                float _QuadSize;
                float _Radius;
                float _Thickness;
                float _Slots;
                float _Charge;
                float _Gap;
                float _SocketFloor;
                float4 _ChargeColor;
                float4 _HeadColor;
                float _Ready;
                float _Flash;
                float _PulseSpeed;
                float _PulseAmount;
                float _CoreStrength;
                float _Intensity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 plate : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.plate = (IN.uv - 0.5) * _QuadSize;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.plate;
                float pixel = max(max(fwidth(p.x), fwidth(p.y)), 1e-4);
                float radius = length(p);

                float track = saturate((_Thickness * 0.5 - abs(radius - _Radius)) / pixel + 0.5);

                float slots = max(_Slots, 1.0);
                // One turn clockwise from the top of the board, board-locked rather than unit-locked.
                float turn = frac(atan2(p.x, p.y) / BP_TAU + 1.0);
                float scan = turn * slots;
                float index = floor(scan);
                float local = scan - index;

                // Slot geometry is in world arc length so the gap width is independent of slot count.
                float arc = BP_TAU * _Radius / slots;
                float toGap = (0.5 - abs(local - 0.5)) * arc;
                float halfGap = _Gap * 0.5 * (1.0 - _Ready);
                float slot = lerp(saturate((toGap - halfGap) / pixel + 0.5), 1.0, _Ready);

                float fill = saturate(_Charge - index);
                float charge = max(saturate((fill - local) * arc / pixel + 0.5), _Ready);

                float filling = step(0.02, fill) * step(fill, 0.98);
                float toHead = abs(local - fill) * arc;
                float head = filling * exp(-toHead * toHead * 260.0);

                float inner = _Radius - _Thickness * 0.5;
                float core = 1.0 - smoothstep(inner * 0.3, inner, radius);

                float pulse = 1.0 + _Ready * _PulseAmount * sin(_Time.y * _PulseSpeed * BP_TAU);
                float lit = track * slot;

                float3 light = _ChargeColor.rgb * lit * charge;
                light += _HeadColor.rgb * lit * head;
                light += _ChargeColor.rgb * core * _CoreStrength * _Ready;
                light *= _Intensity * pulse;
                light += _HeadColor.rgb * _Flash * (lit + core * 0.35);

                // How much of the plate each slot removes from under itself.
                float socket = lit * lerp(1.0 - _SocketFloor, 1.0, saturate(charge));
                return half4(light, saturate(socket));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
