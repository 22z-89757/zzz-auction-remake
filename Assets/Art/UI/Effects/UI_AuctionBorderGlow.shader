Shader "UI/AuctionBorderGlow"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 0.82, 0.32, 1)
        _RectSize ("Rect Size (Width, Height)", Vector) = (386, 544, 0, 0)
        _GlowSpread ("Glow Spread (px)", Float) = 18.0
        _CornerRadius ("Corner Radius (px)", Float) = 10.0
        _Falloff ("Glow Falloff", Range(0.5, 4.0)) = 2.0
        _CoreBoost ("Border Core Boost", Range(0.0, 2.0)) = 0.45
        _FlowStrength ("Flow Shimmer Strength", Range(0.0, 1.5)) = 0.35
        _FlowSpeed ("Flow Speed", Float) = 0.85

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
            Name "AuctionBorderGlow"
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
            float _GlowSpread;
            float _CornerRadius;
            float _Falloff;
            float _CoreBoost;
            float _FlowStrength;
            float _FlowSpeed;

            // 圆角矩形有向距离场（负值在内部，0 在边缘，正值向外衰减）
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
                float spread = max(_GlowSpread, 1.0);
                // 以控件中心为原点的像素坐标
                float2 p = (i.texcoord - 0.5) * rectSize;
                float2 innerHalf = max(rectSize * 0.5 - spread, float2(1.0, 1.0));
                float radius = min(_CornerRadius, min(innerHalf.x, innerHalf.y));

                float dist = RoundedBoxSDF(p, innerHalf, radius);

                // 外发光按距离平滑指数衰减，边缘内侧保留轻微核心高亮增强边框光泽
                float outerNorm = saturate(1.0 - max(dist, 0.0) / spread);
                float outerGlow = pow(outerNorm, _Falloff);
                float edgeBand = exp(-abs(dist) * 0.35) * _CoreBoost;

                // 沿边框缓慢流转的暖金流光波
                float angle = atan2(p.y, p.x);
                float flowWave = 0.5 + 0.5 * sin(angle * 2.0 - _Time.y * _FlowSpeed * 3.1415926);
                float flow = 1.0 + flowWave * _FlowStrength;

                // 外部边界归零，避免贴图矩形边出现硬切线
                float edgeFade = smoothstep(spread, spread * 0.72, dist);
                float intensity = saturate((outerGlow + edgeBand) * flow) * edgeFade;

                half4 col = i.color;
                col.a *= intensity;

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
