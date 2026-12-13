Shader "UI/AuctionRadialGlow"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 0.82, 0.32, 1)
        // 0 = 柔光光晕, 1 = 冲击光环, 2 = 水平光束（用于连线进度条辉光）, 3 = 彗星亮核（用于进度条前端）
        _ShapeMode ("Shape Mode (0=Glow, 1=Ring, 2=Beam, 3=Spark)", Float) = 0
        _RingRadius ("Ring Radius", Range(0.05, 0.49)) = 0.42
        _RingWidth ("Ring Width", Range(0.01, 0.25)) = 0.065
        _Falloff ("Falloff Power", Range(0.5, 5.0)) = 2.2
        _CoreIntensity ("Core Intensity", Range(0.0, 2.5)) = 0.85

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
            Name "AuctionRadialGlow"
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
            float _ShapeMode;
            float _RingRadius;
            float _RingWidth;
            float _Falloff;
            float _CoreIntensity;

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
                float2 centered = i.texcoord - 0.5;
                float r = length(centered);
                float alpha = 0.0;
                float coreBoost = 0.0;

                if (_ShapeMode < 0.5)
                {
                    // 柔光圆晕
                    float norm = saturate(1.0 - r * 2.0);
                    alpha = pow(norm, _Falloff);
                    coreBoost = pow(norm, _Falloff * 2.2) * _CoreIntensity;
                }
                else if (_ShapeMode < 1.5)
                {
                    // 扩散冲击光环
                    float ringDist = abs(r - _RingRadius);
                    float w = max(_RingWidth, 0.005);
                    float ring = smoothstep(w, 0.0, ringDist);
                    float outerEdge = smoothstep(0.5, 0.46, r);
                    alpha = pow(ring, 1.35) * outerEdge;
                    coreBoost = pow(ring, 3.0) * _CoreIntensity;
                }
                else if (_ShapeMode < 2.5)
                {
                    // 水平光束（连线进度条上下柔光）
                    float vy = saturate(1.0 - abs(centered.y) * 2.0);
                    float vx = smoothstep(0.0, 0.04, i.texcoord.x) * smoothstep(1.0, 0.96, i.texcoord.x);
                    alpha = pow(vy, _Falloff) * vx;
                    coreBoost = pow(vy, _Falloff * 2.0) * _CoreIntensity * vx;
                }
                else
                {
                    // 进度条前端彗星闪光（横向微拉伸星芒 + 亮白核心）
                    float radial = saturate(1.0 - r * 2.0);
                    float hFlare = saturate(1.0 - abs(centered.x) * 2.0) * pow(saturate(1.0 - abs(centered.y) * 5.2), 2.0);
                    float vFlare = saturate(1.0 - abs(centered.y) * 2.4) * pow(saturate(1.0 - abs(centered.x) * 5.2), 2.0);
                    alpha = saturate(pow(radial, _Falloff) + (hFlare * 0.85 + vFlare * 0.55));
                    coreBoost = pow(radial, 4.0) * _CoreIntensity;
                }

                half4 col = i.color;
                // 核心叠加暖白高光，增强能量感
                col.rgb = saturate(col.rgb + half3(1.0, 0.96, 0.82) * coreBoost * 0.65);
                col.a *= saturate(alpha);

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
