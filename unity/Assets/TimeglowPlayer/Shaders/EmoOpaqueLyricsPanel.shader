Shader "EmoKTV/Opaque Lyrics Panel"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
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
        // Establish panel depth before transparent text and additive light curtains.
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" "CanUseSpriteAtlas"="True" }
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
        ZTest LEqual

        CGINCLUDE
        #include "UnityCG.cginc"
        #include "UnityUI.cginc"
        struct appdata
        {
            float4 vertex : POSITION;
            float4 color : COLOR;
            float2 texcoord : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct v2f
        {
            float4 vertex : SV_POSITION;
            fixed4 color : COLOR;
            float2 texcoord : TEXCOORD0;
            float4 localPosition : TEXCOORD1;
            UNITY_VERTEX_OUTPUT_STEREO
        };
        sampler2D _MainTex;
        fixed4 _Color, _TextureSampleAdd;
        float4 _ClipRect;

        v2f vert(appdata v)
        {
            v2f o;
            UNITY_SETUP_INSTANCE_ID(v);
            UNITY_INITIALIZE_OUTPUT(v2f, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.localPosition = v.vertex;
            o.vertex = UnityObjectToClipPos(v.vertex);
            o.texcoord = v.texcoord;
            o.color = v.color * _Color;
            return o;
        }
        fixed4 SamplePanel(v2f i)
        {
            fixed4 color = (tex2D(_MainTex, i.texcoord) + _TextureSampleAdd) * i.color;
            #ifdef UNITY_UI_CLIP_RECT
            color.a *= UnityGet2DClipping(i.localPosition.xy, _ClipRect);
            #endif
            return color;
        }
        fixed4 fragDepth(v2f i) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            // Transparent corners and the antialiased fringe must not occlude the room.
            clip(SamplePanel(i).a - .5);
            return 0;
        }
        fixed4 fragColor(v2f i) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            fixed4 color = SamplePanel(i);
            #ifdef UNITY_UI_ALPHACLIP
            clip(color.a - .001);
            #endif
            return color;
        }
        ENDCG

        Pass
        {
            Name "PanelDepth"
            ZWrite On
            // Leave coplanar UI text in front of the occlusion depth at oblique angles.
            Offset 1, 1
            ColorMask 0
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragDepth
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            ENDCG
        }
        Pass
        {
            Name "PanelColor"
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask [_ColorMask]
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragColor
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            ENDCG
        }
    }
}
