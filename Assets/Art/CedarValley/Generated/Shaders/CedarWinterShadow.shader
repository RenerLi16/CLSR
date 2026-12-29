// Baked cast shadows for trees and props: long, soft ellipses along the low winter sun.
// The atlas holds a smooth falloff (left half) and a dappled, branch-broken falloff (right
// half) for leafless crowns. A stencil keeps overlapping shadows from stacking darker than
// one shadow, as real shadows do; faint edges are drawn last and skipped below a threshold.
// Shadows fade with the haze so distant slopes stay soft.
Shader "CLSR/Winter Cast Shadow"
{
    Properties
    {
        _MainTex ("Falloff atlas (alpha)", 2D) = "white" {}
        _Strength ("Strength", Range(0,2)) = 1
        _EdgeSkip ("Skip below", Range(0,0.5)) = 0.06
    }
    SubShader
    {
        Tags { "Queue"="Geometry+20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        CGINCLUDE
        #include "UnityCG.cginc"
        #include "Lighting.cginc"
        #include "CedarWinter.cginc"
        sampler2D _MainTex;
        float _Strength, _EdgeSkip;
        struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
        struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; float3 wpos : TEXCOORD1; };
        v2f vert (appdata v)
        {
            v2f o;
            o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
            // long shadows span several terrain cells between vertices: without this they broke up into shards
            o.pos = WinterDecalClip(o.wpos, 0.8);
            o.uv = v.uv;
            o.color = v.color;
            return o;
        }
        fixed4 shade (v2f i, half from, half to)
        {
            half s = min(tex2D(_MainTex, i.uv).a * i.color.a * _Strength, 0.92h);
            clip(min(s - from, to - s));
            s *= 1 - WinterHazeAmount(i.wpos);
            // the baked tint is a strong blue; on ivory snow a quieter one reads as shade rather than paint
            fixed3 tint = lerp(i.color.rgb, dot(i.color.rgb, fixed3(0.3, 0.5, 0.2)).xxx, 0.35);
            return fixed4(lerp(fixed3(1, 1, 1), tint, s), 1);
        }
        ENDCG
        // the solid middles first, then the soft edges where no middle lies: an edge never cuts a pale
        // rim into the darker shadow of the next tree
        Pass
        {
            Blend DstColor Zero
            ZWrite Off
            Offset -1, -1
            Stencil { Ref 64 ReadMask 64 WriteMask 64 Comp NotEqual Pass Replace }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag (v2f i) : SV_Target { return shade(i, 0.30h, 2); }
            ENDCG
        }
        Pass
        {
            Blend DstColor Zero
            ZWrite Off
            Offset -1, -1
            Stencil { Ref 64 ReadMask 64 WriteMask 64 Comp NotEqual Pass Replace }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            fixed4 frag (v2f i) : SV_Target { return shade(i, _EdgeSkip, 0.30h); }
            ENDCG
        }
    }
}
