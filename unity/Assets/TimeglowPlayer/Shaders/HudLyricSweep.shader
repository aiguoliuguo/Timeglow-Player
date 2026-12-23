Shader "EmoKTV/HUD Lyric Sweep"
{
    Properties
    {
        [PerRendererData] _MainTex ("Font Atlas", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _HighlightColor ("Highlight", Color) = (1,1,1,1)
        _Sweep ("Edge X, Row Bottom, Row Top, Enabled", Vector) = (0,0,0,0)
        _Softness ("Distant lyric softness", Range(0,2)) = 0
        _ViewportFade ("Viewport bottom, top, feather, enabled", Vector) = (0,0,0,0)
        _RestOpacity ("Unsung opacity", Range(0,1)) = 1
        _FilledOpacity ("Sung opacity", Range(0,1)) = 1
        _SweepFeather ("Sweep edge softness", Float) = 0
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 localPosition : TEXCOORD1;
                float2 sweepPosition : TEXCOORD2;
                float viewportY : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            sampler2D _MainTex;
            fixed4 _Color, _TextureSampleAdd, _HighlightColor;
            float4 _ClipRect, _Sweep, _ViewportFade, _MainTex_TexelSize;
            float _Softness, _RestOpacity, _FilledOpacity, _SweepFeather;
            float4x4 _WorldToLabel;
            float4x4 _WorldToViewport;
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.localPosition = v.vertex.xy;
                // Canvas batching can move vertices into canvas space. Restore text-local
                // coordinates before comparing against the cached glyph bounds.
                o.sweepPosition = mul(_WorldToLabel, mul(unity_ObjectToWorld, v.vertex)).xy;
                o.viewportY = mul(_WorldToViewport, mul(unity_ObjectToWorld, v.vertex)).y;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color * _Color;
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                fixed4 color = (tex2D(_MainTex, i.uv) + _TextureSampleAdd) * i.color;
                if (_Softness > .01)
                {
                    float2 d = _MainTex_TexelSize.xy * _Softness;
                    float blurred = tex2D(_MainTex, i.uv + float2(d.x, 0)).a
                        + tex2D(_MainTex, i.uv - float2(d.x, 0)).a
                        + tex2D(_MainTex, i.uv + float2(0, d.y)).a
                        + tex2D(_MainTex, i.uv - float2(0, d.y)).a;
                    color.a = (color.a * .4 + blurred * .15 * i.color.a);
                }
                float edge = saturate((_Sweep.x - i.sweepPosition.x) / max(max(fwidth(i.sweepPosition.x), .001), _SweepFeather) + .5);
                float filled = i.sweepPosition.y > _Sweep.z + .01 ? 1 : i.sweepPosition.y < _Sweep.y - .01 ? 0 : edge;
                color.rgb = lerp(color.rgb, _HighlightColor.rgb, filled * _Sweep.w);
                color.a *= lerp(_RestOpacity, _FilledOpacity, filled * _Sweep.w);
                float fade = saturate((i.viewportY - _ViewportFade.x) / max(1, _ViewportFade.z))
                    * saturate((_ViewportFade.y - i.viewportY) / max(1, _ViewportFade.z));
                color.a *= lerp(1, fade, _ViewportFade.w);
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(i.localPosition, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - .001);
                #endif
                return color;
            }
            ENDCG
        }
    }
}


