Shader "BattlePlan/AbilityActivationAura"
{
    Properties
    {
        _TeamColor ("Team", Color) = (1, 0.2, 0.1, 1)
        _Progress ("Progress", Range(0, 1)) = 0
        _Intensity ("Intensity", Range(0, 1)) = 1
        _Flow ("Flow", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent+50" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Blend One OneMinusSrcAlpha
            Cull Off
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TeamColor;
                float _Progress;
                float _Intensity;
                float _Flow;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 mantle : TEXCOORD0;
                half facing : TEXCOORD1;
            };

            Varyings vert(float3 p : POSITION)
            {
                float h = p.y;
                float a = atan2(p.z, p.x);
                float lift = h - _Flow * 1.45;
                float bend = sin(5 * a + lift * 6) * 0.04 + sin(9 * a - lift * 8) * 0.025;
                float radius = 0.41 + 0.105 * sin(h * PI) - 0.14 * h * h + bend * h;
                float rise = 0.42 + 0.58 * smoothstep(0, 0.34, _Progress);
                float3 local = float3(p.x * radius, h * 1.24 * rise, p.z * radius);
                float3 world = TransformObjectToWorld(local);
                Varyings o;
                o.positionCS = TransformWorldToHClip(world);
                o.mantle = p;
                o.facing = dot(p.xz, GetWorldSpaceNormalizeViewDir(world).xz);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float h = i.mantle.y;
                float a = atan2(i.mantle.z, i.mantle.x);
                float lift = h - 1.45 * _Flow;
                float curl = a + 0.075 * sin(4 * a + 6 * lift) + 0.04 * sin(7 * a - 10 * lift);
                float tongues = 0.5 + 0.26 * sin(8 * curl + 3 * _Flow)
                    + 0.16 * sin(13 * curl - 5 * _Flow) + 0.08 * sin(19 * curl + 7 * lift);
                float field = 0.24 + 0.73 * tongues - h;
                half rim = 1 - smoothstep(0.005, 0.052, abs(field));
                half veil = smoothstep(-0.12, 0.12, field) * (1 - h);
                half streak = pow(saturate(0.5 + 0.5 * sin(17 * curl + 9 * lift)), 6);
                half base = 1 - smoothstep(0.01, 0.13, h);
                half strength = smoothstep(0, 0.14, _Progress) * (1 - smoothstep(0.71, 1, _Progress));
                half side = 1 - smoothstep(0.0, 0.58, i.facing) * 0.72;
                half light = (rim * 0.85 + veil * (0.42 + 0.85 * streak) + base) * strength * side * _Intensity;
                half3 hue = _TeamColor.rgb * 1.65 + half3(0.05, 0.15, 0.06);
                half3 glow = hue * light + (rim + base) * light * half3(1.45, 1.32, 0.98);
                return half4(glow, saturate(light * 0.72));
            }
            ENDHLSL
        }
    }
}
