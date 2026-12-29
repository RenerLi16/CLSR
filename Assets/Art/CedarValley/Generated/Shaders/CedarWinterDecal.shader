// Ground decals under the winter light: trampled camp snow, and the wear on the trails.
// Camp snow takes its alpha from vertex colour, broken up by a world-space noise. Trail wear
// (_Wear = 1) has its coverage in the texture and UVs in metres; it fades out well inside the path,
// whose edges the ground shader draws, so no decal border is ever visible.
Shader "CLSR/Winter Decal"
{
    Properties
    {
        _Color ("Tint", Color) = (1,1,1,1)
        _MainTex ("Detail", 2D) = "white" {}
        _MainWorld ("Detail uses world XZ (0/1)", Range(0,1)) = 0
        _MainTile ("World detail tile (m)", Float) = 4
        _NoiseTex ("Edge noise", 2D) = "gray" {}
        _NoiseTile ("Edge noise tile (m)", Float) = 9
        _EdgeBreak ("Edge break-up", Range(0,2)) = 1
        _Wear ("Trail wear: UV in metres, coverage in alpha (0/1)", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry+15" "RenderType"="Transparent" "IgnoreProjector"="True" }
        ZWrite Off
        Offset -1, -2
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap novertexlight
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"
            #include "CedarWinter.cginc"

            sampler2D _MainTex, _NoiseTex;
            float4 _MainTex_ST;
            half4 _Color;
            float _MainWorld, _MainTile, _NoiseTile, _EdgeBreak, _Wear;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; float2 texcoord : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; half3 wn : TEXCOORD1; half4 col : TEXCOORD2; float2 uv : TEXCOORD3; SHADOW_COORDS(4) };

            v2f vert (appdata v)
            {
                v2f o;
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = WinterDecalClip(o.wpos, 0.25);
                o.wn = UnityObjectToWorldNormal(v.normal);
                o.col = v.color;
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                TRANSFER_SHADOW(o);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                float2 uv = lerp(lerp(i.uv, i.wpos.xz / _MainTile, _MainWorld), float2(i.uv.x / 2.6 + 0.5, i.uv.y / 5.2), _Wear);
                half4 t = tex2D(_MainTex, uv);
                half noise = tex2D(_NoiseTex, i.wpos.xz / _NoiseTile).r * 0.65 + tex2D(_NoiseTex, i.wpos.xz / (_NoiseTile * 0.29)).r * 0.35;
                half a = saturate(i.col.a + (noise - 0.5) * _EdgeBreak * (1 - i.col.a) * 2.2) * _Color.a;
                half worn = t.a * i.col.a * _Color.a * (1 - smoothstep(0.65, 1.25, abs(i.uv.x)));
                a = lerp(a, worn, _Wear);
                half3 albedo = t.rgb * i.col.rgb * _Color.rgb;
                half3 lit = WinterLit(albedo, normalize(i.wn), 1, SHADOW_ATTENUATION(i), 0.05h);
                return half4(WinterFinish(lit, i.wpos), a);
            }
            ENDCG
        }
    }
    FallBack Off
}
