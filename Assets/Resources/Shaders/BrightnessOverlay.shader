// Ekranın tamamını kaplayan UI katmanı için parlaklık shader'ı (ScreenBrightness kullanır).
// Arkadaki görüntüyü çarpar:
//   Karartma  : Blend DstColor Zero -> sonuç = ekran * _Factor          (_Factor = parlaklık, < 1)
//   Aydınlatma: Blend DstColor One  -> sonuç = ekran * (1 + _Factor)    (_Factor = parlaklık - 1)
Shader "Hidden/RTS/BrightnessOverlay"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Factor ("Factor", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 2
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Overlay"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        ColorMask RGB
        Blend [_SrcBlend] [_DstBlend]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float _Factor;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                return fixed4(_Factor, _Factor, _Factor, 1);
            }
            ENDCG
        }
    }

    Fallback Off
}
