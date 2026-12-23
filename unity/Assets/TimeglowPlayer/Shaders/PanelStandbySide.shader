Shader "EmoKTV/Panel Standby Side Light"
{
    Properties
    {
        [PerRendererData] _MainTex ("UI Texture", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                half alpha : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.alpha = v.color.a;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float x = i.uv.x;
                float y = 1.0 - i.uv.y;
                float edge = 0.54 - 0.178 * y;
                float curtain = 1.0 - smoothstep(edge - 0.001, edge + 0.001, x);
                float plane = 1.0 - smoothstep(0.0, 0.31, abs(x - (0.39 - 0.08 * y)));
                half3 color = lerp(half3(16, 17, 20), lerp(half3(18, 19, 22), half3(36, 38, 43), plane), curtain) / 255.0;

                float sweep = 0.5 - 0.5 * cos(_Time.y * (2.0 * UNITY_PI / 13.0));
                float lightX = 0.467 - 0.15 * y + 0.028 * sweep;
                float distance = abs(x - lightX);
                float glint = 1.0 - smoothstep(0.001, 0.006, distance);
                float spill = 1.0 - smoothstep(0.002, 0.052, distance);
                color += half3(0.20, 0.16, 0.091) * (0.65 * glint + 0.35 * spill) * curtain * lerp(0.45, 0.77, sweep);

                #ifndef UNITY_COLORSPACE_GAMMA
                color = GammaToLinearSpace(color);
                #endif
                return half4(color, i.alpha);
            }
            ENDCG
        }
    }
}
