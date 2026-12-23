Shader "EmoKTV/UI/Sidebar Backdrop"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Radius ("Blur radius in pixels", Range(1, 6)) = 4
        _Dim ("Background dim", Range(0, 1)) = 0.22
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        GrabPass { "_EmoKtvSidebarBackground" }

        Pass
        {
            CGPROGRAM
            #pragma only_renderers d3d11
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            UNITY_DECLARE_SCREENSPACE_TEXTURE(_EmoKtvSidebarBackground);
            float4 _EmoKtvSidebarBackground_TexelSize;
            float4 _ClipRect;
            half4 _Color;
            half _Radius;
            half _Dim;

            struct Input
            {
                float4 vertex : POSITION;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Interpolators
            {
                float4 vertex : SV_POSITION;
                float4 grab : TEXCOORD0;
                float2 localPosition : TEXCOORD1;
                half alpha : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Interpolators vert(Input v)
            {
                Interpolators o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Interpolators, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.grab = ComputeGrabScreenPos(o.vertex);
                o.localPosition = v.vertex.xy;
                o.alpha = v.color.a * _Color.a;
                return o;
            }

            half3 SampleBackground(float2 uv)
            {
                #if defined(UNITY_SINGLE_PASS_STEREO)
                    uv = UnityStereoClamp(uv, unity_StereoScaleOffset[unity_StereoEyeIndex]);
                #endif
                return UNITY_SAMPLE_SCREENSPACE_TEXTURE(_EmoKtvSidebarBackground, saturate(uv)).rgb;
            }

            half4 frag(Interpolators i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // The same vertex alpha is a 32% black dimmer on the UI/Default fallback.
                half opacity = saturate(i.alpha / 0.32h);
                #ifdef UNITY_UI_CLIP_RECT
                    opacity *= UnityGet2DClipping(i.localPosition, _ClipRect);
                #endif
                clip(opacity - 0.001h);

                float2 uv = i.grab.xy / i.grab.w;
                float2 texel = abs(_EmoKtvSidebarBackground_TexelSize.xy) * (_Radius / 4.0);
                // Bilinear pairs approximate a nine-tap Gaussian with five fetches per axis.
                const float offsets[5] = { -3.294, -1.407, 0, 1.407, 3.294 };
                const half weights[5] = { 0.093913h, 0.304005h, 0.204164h, 0.304005h, 0.093913h };
                half3 color = 0;
                [unroll] for (int y = 0; y < 5; y++)
                {
                    [unroll] for (int x = 0; x < 5; x++)
                        color += SampleBackground(uv + texel * float2(offsets[x], offsets[y])) * weights[x] * weights[y];
                }
                return half4(color * (1.0h - _Dim), opacity);
            }
            ENDCG
        }
    }
    Fallback "UI/Default"
}
