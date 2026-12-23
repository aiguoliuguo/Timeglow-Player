Shader "EmoKTV/Star Lyrics"
{
    Properties
    {
        [PerRendererData] _MainTex ("Font atlas", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _HighlightColor ("Sung stars", Color) = (1,.7,.86,1)
        _Sweep ("Edge X, row bottom, row top, enabled", Vector) = (0,0,0,0)
        _BodyOpacity ("Readable letter body", Range(0,1)) = .42
        _StarSpacing ("Star spacing", Float) = 5
        _StarStrength ("Star brightness", Range(0,2)) = .9
        [HideInInspector] _PreviewTime ("Preview time", Float) = -1
        _StencilComp ("Stencil comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil operation", Float) = 0
        _StencilWriteMask ("Stencil write mask", Float) = 255
        _StencilReadMask ("Stencil read mask", Float) = 255
        _ColorMask ("Color mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Alpha clip", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" }
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off Lighting Off ZWrite Off
        ZTest [unity_GUIZTestMode]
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
            struct appdata { float4 vertex:POSITION; fixed4 color:COLOR; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 vertex:SV_POSITION; fixed4 color:COLOR; float2 uv:TEXCOORD0; float2 clipPosition:TEXCOORD1; float2 labelPosition:TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            sampler2D _MainTex;
            fixed4 _Color, _HighlightColor, _TextureSampleAdd;
            float4 _ClipRect, _Sweep;
            float _BodyOpacity, _StarSpacing, _StarStrength, _PreviewTime;
            float4x4 _WorldToLabel;
            float starHash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.color=v.color*_Color;
                o.clipPosition=v.vertex.xy;
                o.labelPosition=mul(_WorldToLabel,mul(unity_ObjectToWorld,v.vertex)).xy;
                return o;
            }
            fixed4 frag(v2f i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float glyph=(tex2D(_MainTex,i.uv)+_TextureSampleAdd).a;
                float spacing=max(2,_StarSpacing);
                float2 cell=floor(i.labelPosition/spacing);
                float seed=starHash(cell);
                float2 center=.25+.5*float2(seed,starHash(cell+37.4));
                float distanceToStar=length((frac(i.labelPosition/spacing)-center)*spacing);
                float radius=spacing*lerp(.13,.23,starHash(cell+73.2));
                float aa=max(fwidth(distanceToStar),.2);
                float pin=1-smoothstep(max(0,radius-aa),radius+aa,distanceToStar);
                float halo=exp2(-distanceToStar*distanceToStar/max(.01,radius*radius*5))*.16;
                float time=_PreviewTime>=0?_PreviewTime:_Time.y;
                float twinkle=.90+.10*sin(time*.65+seed*6.283185);
                float sparkle=(pin+halo)*twinkle*_StarStrength;
                float edge=saturate((_Sweep.x-i.labelPosition.x)/max(fwidth(i.labelPosition.x),.001)+.5);
                float filled=i.labelPosition.y>_Sweep.z+.01?1:i.labelPosition.y<_Sweep.y-.01?0:edge;
                float3 ink=lerp(i.color.rgb,_HighlightColor.rgb,filled*_Sweep.w);
                fixed4 color=fixed4(ink*(1+sparkle*.22),glyph*i.color.a*saturate(_BodyOpacity+sparkle));
                #ifdef UNITY_UI_CLIP_RECT
                color.a*=UnityGet2DClipping(i.clipPosition,_ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a-.001);
                #endif
                return color;
            }
            ENDCG
        }
    }
}
