Shader "UI/AuctionHazardTape"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _StripeColorA ("Hazard Color A", Color) = (0.98, 0.78, 0.29, 0.96)
        _StripeColorB ("Hazard Color B", Color) = (0.08, 0.08, 0.09, 0.96)
        _BorderColor ("Edge Trim Color", Color) = (0.04, 0.04, 0.05, 1.0)
        _RectSize ("Rect Size (Width, Height)", Vector) = (520, 34, 0, 0)
        _StripePeriod ("Stripe Period (px)", Float) = 32.0
        _StripeRatio ("Yellow Ratio", Range(0.1, 0.9)) = 0.50
        _EdgeTrim ("Edge Trim (px)", Float) = 2.5
        _ScrollSpeed ("Scroll Speed (px/s)", Float) = 14.0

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
            Name "AuctionHazardTape"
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
            fixed4 _StripeColorA;
            fixed4 _StripeColorB;
            fixed4 _BorderColor;
            float4 _ClipRect;
            float4 _RectSize;
            float _StripePeriod;
            float _StripeRatio;
            float _EdgeTrim;
            float _ScrollSpeed;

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
                float2 px = i.texcoord * rectSize;

                // 45° 斜向条纹坐标，并附带抗锯齿过渡避免旋转时出现锯齿
                float period = max(_StripePeriod, 4.0);
                float diag = px.x + px.y - _Time.y * _ScrollSpeed;
                float phase = frac(diag / period);
                float aa = max(fwidth(diag / period) * 1.25, 0.02);

                float edgeIn = smoothstep(0.0, aa, phase);
                float edgeOut = 1.0 - smoothstep(_StripeRatio - aa, _StripeRatio + aa, phase);
                float stripeMask = saturate(edgeIn * edgeOut);

                half4 col = lerp(_StripeColorB, _StripeColorA, stripeMask);

                // 上下边缘压暗收边，营造实体警戒封条厚度感
                float distEdge = min(px.y, rectSize.y - px.y);
                float borderMask = 1.0 - smoothstep(_EdgeTrim - 0.8, _EdgeTrim + 0.8, distEdge);
                col = lerp(col, _BorderColor, borderMask);

                col *= i.color;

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
