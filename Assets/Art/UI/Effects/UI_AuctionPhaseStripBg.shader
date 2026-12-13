Shader "UI/AuctionPhaseStripBg"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _BaseColor ("Base Charcoal Color", Color) = (0.09, 0.082, 0.078, 0.96)
        _EdgeColor ("Edge Dark Color", Color) = (0.045, 0.042, 0.040, 0.94)
        _SpotlightColor ("Center Spotlight Color", Color) = (0.98, 0.78, 0.29, 0.20)
        _HatchColor ("Diagonal Hatch Color", Color) = (0.98, 0.78, 0.29, 0.045)
        _RectSize ("Rect Size (Width, Height)", Vector) = (1600, 236, 0, 0)
        _HatchPeriod ("Hatch Period (px)", Float) = 24.0
        _HatchScroll ("Hatch Scroll (px/s)", Float) = 18.0
        _ScanlineStrength ("Scanline Strength", Range(0.0, 0.25)) = 0.06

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
            Name "AuctionPhaseStripBg"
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
            fixed4 _BaseColor;
            fixed4 _EdgeColor;
            fixed4 _SpotlightColor;
            fixed4 _HatchColor;
            float4 _ClipRect;
            float4 _RectSize;
            float _HatchPeriod;
            float _HatchScroll;
            float _ScanlineStrength;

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
                float2 uv = i.texcoord;
                float2 rectSize = max(_RectSize.xy, float2(1.0, 1.0));
                float2 px = uv * rectSize;

                // 左右收暗聚光，让视觉焦点汇聚在中央三个阶段节点
                float dx = (uv.x - 0.5) * 2.0;
                float dy = (uv.y - 0.5) * 2.0;
                float sideVignette = saturate(dx * dx);
                half4 col = lerp(_BaseColor, _EdgeColor, sideVignette * 0.85);

                // 中央暖金舞台背光
                float radialDist = length(float2(dx * 1.35, dy * 0.95));
                float spotlight = exp(-radialDist * radialDist * 2.1);
                col.rgb += _SpotlightColor.rgb * (_SpotlightColor.a * spotlight);

                // 轻薄工业斜向网格线 + 微弱电视扫描线，强化绝区零播报条质感
                float period = max(_HatchPeriod, 4.0);
                float hatchPhase = frac((px.x - px.y + _Time.y * _HatchScroll) / period);
                float hatchLine = smoothstep(0.08, 0.0, abs(hatchPhase - 0.5));
                float hatchFade = (1.0 - sideVignette * 0.45);
                col.rgb += _HatchColor.rgb * (_HatchColor.a * hatchLine * hatchFade);

                float scan = 0.5 + 0.5 * sin(px.y * 1.5707963);
                col.rgb *= (1.0 - _ScanlineStrength * scan);

                // 顶部与底部微弱内侧光边
                float innerRim = exp(-min(px.y, rectSize.y - px.y) * 0.16) * 0.09;
                col.rgb += _SpotlightColor.rgb * innerRim;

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
