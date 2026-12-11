Shader "UI/AuctionSheenSweep"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Sheen Color", Color) = (1, 0.97, 0.85, 0.48)
        _RectSize ("Rect Size (Width, Height)", Vector) = (256, 43, 0, 0)
        _CornerRadius ("Corner Radius (px)", Float) = 4.0
        _SheenWidth ("Sheen Width", Range(0.04, 0.5)) = 0.20
        _SheenSlope ("Sheen Slope", Range(-1.0, 1.0)) = 0.25
        _CycleDuration ("Cycle Duration (s)", Float) = 3.2
        _SweepDuration ("Sweep Duration (s)", Float) = 0.72
        _PhaseOffset ("Phase Offset", Float) = 0.0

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
        Blend SrcAlpha One
        ColorMask [_ColorMask]

        Pass
        {
            Name "AuctionSheenSweep"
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
            float4 _ClipRect;
            float4 _RectSize;
            float _CornerRadius;
            float _SheenWidth;
            float _SheenSlope;
            float _CycleDuration;
            float _SweepDuration;
            float _PhaseOffset;

            // 圆角矩形有向距离场，用于将流光裁切在按钮圆角内
            float RoundedBoxSDF(float2 p, float2 halfSize, float radius)
            {
                float2 q = abs(p) - halfSize + radius;
                return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
            }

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

            fixed4 frag(v2f i) : SV_Target
            {
                float2 rectSize = max(_RectSize.xy, float2(1.0, 1.0));
                float2 p = (i.texcoord - 0.5) * rectSize;
                float2 halfSize = rectSize * 0.5;
                float radius = min(_CornerRadius, min(halfSize.x, halfSize.y));
                float boxMask = smoothstep(1.0, -0.5, RoundedBoxSDF(p, halfSize, radius));

                float cycle = max(_CycleDuration, 0.2);
                float sweep = max(_SweepDuration, 0.1);
                float t = fmod(_Time.y + _PhaseOffset, cycle);
                float progress = saturate(t / sweep);
                // 仅在扫光时间窗口内激活
                float activeWindow = step(t, sweep);

                // 斜向扫描带从左侧外部平滑掠过至右侧外部
                float diag = i.texcoord.x - (i.texcoord.y - 0.5) * _SheenSlope;
                float bandCenter = lerp(-_SheenWidth - 0.25, 1.0 + _SheenWidth + 0.25, progress);
                float dist = abs(diag - bandCenter);

                // 主高光带 + 伴随细光带，形成利落的金属反光层次
                float primary = smoothstep(_SheenWidth, 0.0, dist);
                float secondary = smoothstep(_SheenWidth * 0.42, 0.0, abs(diag - (bandCenter - _SheenWidth * 0.75))) * 0.45;
                float sheen = saturate(primary * primary + secondary) * activeWindow * boxMask;

                half4 col = i.color;
                col.a *= sheen;

                #ifdef UNITY_UI_CLIP_RECT
                col.a *= UnityGet2DClipping(i.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(col.a - 0.001);
                #endif

                return col;
            }
            ENDCG
        }
    }
}
