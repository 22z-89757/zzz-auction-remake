Shader "UI/StartCoverStage"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _BaseColorDark ("Base Dark", Color) = (0.045, 0.040, 0.052, 1)
        _BaseColorWarm ("Base Warm Center", Color) = (0.145, 0.105, 0.068, 1)
        _BeamColor ("Spotlight Beam Color", Color) = (0.985, 0.780, 0.295, 1)
        _AccentRed ("Graphic Red Accent", Color) = (0.860, 0.210, 0.175, 1)
        _HalftoneStrength ("Halftone Strength", Range(0, 0.35)) = 0.11
        _BeamIntensity ("Beam Intensity", Range(0, 1.2)) = 0.42
        _TimeSpeed ("Animation Speed", Float) = 0.35

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
            "CanUseSpriteAtlas"="True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "StartCoverStage"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex        : SV_POSITION;
                fixed4 color         : COLOR;
                float2 texcoord      : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            fixed4 _Color;
            fixed4 _BaseColorDark;
            fixed4 _BaseColorWarm;
            fixed4 _BeamColor;
            fixed4 _AccentRed;
            float _HalftoneStrength;
            float _BeamIntensity;
            float _TimeSpeed;
            float4 _ClipRect;

            v2f vert(appdata_t v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.worldPosition = v.vertex;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.texcoord = v.texcoord;
                o.color = v.color * _Color;
                return o;
            }

            // 计算一束从上方斜射入舞台的暖金聚光灯带
            float SpotlightBeam(float2 uv, float2 origin, float angleRad, float width, float soft)
            {
                float2 d = uv - origin;
                float s = sin(angleRad);
                float c = cos(angleRad);
                float along = d.x * c + d.y * s;
                float perp = abs(-d.x * s + d.y * c);
                float spread = width + max(along, 0.0) * 0.24;
                float mask = 1.0 - smoothstep(spread * (1.0 - soft), spread, perp);
                float forward = smoothstep(-0.05, 0.15, along) * (1.0 - smoothstep(0.65, 1.45, along));
                return mask * forward;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = i.texcoord;
                float2 aspectUv = float2(uv.x * 1.77778, uv.y);
                float t = _Time.y * _TimeSpeed;

                // 1. 舞台径向基调（中左展区偏暖金暗木，右侧保持沉稳炭黑便于标题与浮层按钮阅读）
                float2 heroCenter = float2(0.36 * 1.77778, 0.54);
                float heroDist = length((aspectUv - heroCenter) * float2(0.75, 1.05));
                float warmGrad = 1.0 - smoothstep(0.05, 1.08, heroDist);
                float3 col = lerp(_BaseColorDark.rgb, _BaseColorWarm.rgb, warmGrad);

                // 2. 绝区零海报风格斜向大色块切割（增强构图动势）
                float diag = uv.x * 0.72 + uv.y * 0.42;
                float bandA = smoothstep(0.46, 0.466, diag) * (1.0 - smoothstep(0.635, 0.641, diag));
                float bandB = smoothstep(0.658, 0.662, diag) * (1.0 - smoothstep(0.678, 0.682, diag));
                col += float3(0.06, 0.048, 0.025) * bandA;
                col = lerp(col, _AccentRed.rgb * 0.45, bandB * 0.65);

                // 3. 漫画网点半调质感（集中在舞台暖光过渡区）
                float2 dotGrid = frac(aspectUv * 36.0) - 0.5;
                float dotMask = 1.0 - smoothstep(0.16, 0.25, length(dotGrid));
                col += _BeamColor.rgb * dotMask * warmGrad * _HalftoneStrength * 0.45;

                // 4. 三道缓慢摆动的暖金拍卖大厅聚光灯光束
                float sway1 = sin(t * 0.75) * 0.045;
                float sway2 = cos(t * 0.62 + 1.4) * 0.038;
                float b1 = SpotlightBeam(aspectUv, float2(0.18 * 1.77778, 1.12), -1.16 + sway1, 0.11, 0.68);
                float b2 = SpotlightBeam(aspectUv, float2(0.48 * 1.77778, 1.15), -1.32 + sway2, 0.14, 0.72);
                float b3 = SpotlightBeam(aspectUv, float2(0.66 * 1.77778, 1.10), -1.48 - sway1 * 0.7, 0.09, 0.70);
                float beams = saturate(b1 * 0.85 + b2 * 1.0 + b3 * 0.55);
                col += _BeamColor.rgb * beams * _BeamIntensity;

                // 5. 柔和底部与右上压暗暗角，确保按钮与大标题高对比度
                float bottomScrim = smoothstep(0.28, 0.0, uv.y);
                col *= (1.0 - bottomScrim * 0.56);

                float edge = length((uv - 0.5) * float2(1.15, 1.25));
                float vignette = smoothstep(0.45, 1.05, edge);
                col *= (1.0 - vignette * 0.45);

                fixed4 outColor = fixed4(col, 1.0) * i.color;

                #ifdef UNITY_UI_CLIP_RECT
                outColor.a *= UnityGet2DClipping(i.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(outColor.a - 0.001);
                #endif

                return outColor;
            }
            ENDCG
        }
    }
}
