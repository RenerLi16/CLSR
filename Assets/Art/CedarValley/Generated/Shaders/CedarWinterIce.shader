// Frozen Cedar River: muted blue-grey ice, clearer and deeper along the middle, frosting over toward
// the banks, under a snow shelf that is the same snow as the ground beside it. Vertex colour:
// R distance to the bank line (-10..10 m, ice below 0), G near a crossing, B shelf width, A 0 where the
// ice is buried; normal x = woodland shade; UV = metres across and along the channel. The shelf
// beyond the bank line lies on the ground and takes its slope, scour and occlusion from the land map. Structure texture: R frost clouds, G hairline fractures, B flow streaks.
Shader "CLSR/Winter River Ice"
{
    Properties
    {
        _MainTex ("Ice structure (data)", 2D) = "gray" {}
        _MacroTex ("Macro variation", 2D) = "gray" {}
        _MacroTile ("Macro tile (m)", Float) = 180
        _MacroStrength ("Macro strength", Range(0,0.3)) = 0.10
        _SnowTex ("Bank snow", 2D) = "white" {}
        _SnowNrm ("Snow slope map (rg)", 2D) = "gray" {}
        _SnowTile ("Snow tile (m)", Float) = 8
        _SnowColor ("Snow tint", Color) = (0.955,0.94,0.91,1)
        _LandSlope ("Land slope (rg), scour, occlusion", 2D) = "gray" {}
        _LandRect ("Board origin and inverse size", Vector) = (0,0,0,0)
        _ShadeSnow ("Woodland snow tint", Color) = (0.86,0.885,0.92,1)
        _ScourColor ("Wind-scoured snow tint", Color) = (0.93,0.935,0.94,1)
        _NormalStrength ("Snow relief", Range(0,1.5)) = 0.4
        _AOStrength ("Occlusion strength", Range(0,1)) = 0.55
        _IceDeep ("Clear ice", Color) = (0.36,0.455,0.49,1)
        _IcePale ("Frosted ice", Color) = (0.70,0.755,0.775,1)
        _Gloss ("Sun glint", Range(0,1)) = 0.25
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fwdbase
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "Lighting.cginc"
            #include "AutoLight.cginc"
            #include "CedarWinter.cginc"
            #include "CedarWinterSnow.cginc"

            sampler2D _MainTex, _LandSlope;
            float4 _LandRect;
            half4 _ShadeSnow, _ScourColor;
            float _Gloss, _NormalStrength, _AOStrength;
            half4 _IceDeep, _IcePale;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; float2 texcoord : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; half4 col : TEXCOORD1; float2 uv : TEXCOORD2; half shade : TEXCOORD3; SHADOW_COORDS(4) };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.col = v.color;
                o.uv = v.texcoord;
                o.shade = v.normal.x;
                TRANSFER_SHADOW(o);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                half3 macro = CedarMacro(i.wpos.xz);
                float2 ch = i.uv;
                half3 fine = tex2D(_MainTex, float2(ch.x, ch.y) / 13).rgb;          // 13 m: fractures and frost
                half3 wide = tex2D(_MainTex, float2(ch.x, ch.y * 0.42) / 37 + 0.31).rgb; // drawn out along the flow
                half reach = tex2D(_MacroTex, float2(0.17, ch.y / 230)).r;              // slow change along the river
                float e = (i.col.r - 0.5) * 20;                                          // metres from the bank line

                // depth of colour: clear and deep mid-channel, frosted toward the banks and in drifting patches
                half deep = saturate((-e - 1.2) / 5.5);
                half frost = saturate(0.92 - deep * 0.78 + (wide.r - 0.5) * 2.3 + (reach - 0.5) * 0.9 + (fine.r - 0.5) * 0.7 - i.col.g * 0.25);
                half3 ice = lerp(_IceDeep.rgb, _IcePale.rgb, frost);
                ice *= 0.95 + 0.14 * (tex2D(_MainTex, float2(ch.x, ch.y * 0.16) / 9).b - 0.35);
                ice = lerp(ice, half3(0.80, 0.84, 0.85), fine.g * (0.46 - 0.25 * frost));

                // blown snow lies on the ice in thin drifts, then closes into the shelf at the bank
                half blown = smoothstep(0.58, 0.86, wide.r * 0.75 + macro.z * 0.45 - deep * 0.16 - i.col.g * 0.2) * 0.62;
                half shelfAt = -(0.7 + 2.1 * i.col.b) + (macro.z - 0.5) * 1.5 + (fine.r - 0.5) * 1.1;
                half soft = 0.32 + 0.6 * fwidth(e);
                half shelf = smoothstep(shelfAt - soft, shelfAt + soft, e);
                shelf = max(shelf, 1 - i.col.a);
                half cover = max(blown, shelf);

                half3 snow = CedarSnowAlbedo(i.wpos.xz, macro);
                half recess = saturate(1 - abs(e - 0.15) / 0.75);
                float2 luv = (i.wpos.xz - _LandRect.xy) * _LandRect.zw;
                float2 inset = min(luv, 1 - luv) / max(_LandRect.zw, 1e-6);
                half ground = saturate(min(inset.x, inset.y) / 6) * step(1e-6, _LandRect.z) * smoothstep(-0.7, 0.4, e);
                half4 land = tex2D(_LandSlope, luv);
                half2 v = land.rg * 2 - 1;
                half2 slope = v * abs(v) * 2.5 * ground;
                half scour = land.b * ground;
                snow *= lerp(half3(1, 1, 1), half3(0.93, 0.955, 0.97), recess) * lerp(half3(1, 1, 1), _ScourColor.rgb, scour) * lerp(half3(1, 1, 1), _ShadeSnow.rgb, i.shade * 0.85 * ground);
                half3 albedo = lerp(ice, snow, cover);
                // the rounded lip of the shelf throws a thin shade onto the ice below it
                half lip = saturate(1 - abs(e - shelfAt + soft * 1.4) / (soft * 1.3)) * (1 - blown);
                albedo *= 1 - 0.17 * lip;

                half3 n = WinterPerturbUp(normalize(half3(-slope.x, 1, -slope.y)), CedarSnowSlope(i.wpos.xz, scour), 0.05 + (_NormalStrength - 0.05) * cover);
                half atten = SHADOW_ATTENUATION(i);
                half occ = lerp(1, lerp(1, land.a, ground) * (1 - 0.10 * recess), _AOStrength);
                half3 lit = WinterLit(albedo, n, occ, atten, 0.05h) * lerp(1, occ, 0.35);
                // a soft sheen on bare ice toward the low sun, and a little sky at grazing angles
                half3 view = normalize(UnityWorldSpaceViewDir(i.wpos));
                half3 h = normalize(view + _WorldSpaceLightPos0.xyz);
                half bare = 1 - cover;
                lit += WinterSun() * pow(saturate(dot(n, h)), 28) * _Gloss * bare * (1 - frost * 0.5) * atten;
                lit = lerp(lit, half3(0.74, 0.78, 0.82), bare * pow(1 - saturate(view.y), 4) * 0.5);
                return half4(WinterFinish(lit, i.wpos), 1);
            }
            ENDCG
        }
    }
    FallBack "Legacy Shaders/VertexLit"
}
