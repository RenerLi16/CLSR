// Cedar Valley winter ground. Inside the board, paint and shading come from two land maps baked by
// CedarLandMaps (0.45 m texels, uncompressed), so neither follows the terrain triangles and the
// overview and detailed meshes shade alike. Outside it the vertex data takes over:
//   colour R packed snow (camp), G exposed rock, B woodland shade, A occlusion; UV0 x thin snow, y scour.
// Paths are cut from the stored distance to the trail: a trodden bed, an antialiased edge that
// wanders a little, and a low bank of pushed-up snow. The river edge is a distance too, shared with
// the ice shader. All detail is world-space (from the side on steep faces), so nothing stretches.
Shader "CLSR/Winter Ground"
{
    Properties
    {
        _LandMasks ("Land masks: trail distance, rock, thin snow, river edge", 2D) = "black" {}
        _LandSlope ("Land slope (rg), scour, occlusion", 2D) = "gray" {}
        _LandRect ("Board origin and inverse size", Vector) = (0,0,0,0)
        _SnowTex ("Fresh snow", 2D) = "white" {}
        _SnowNrm ("Snow slope map (rg)", 2D) = "gray" {}
        _SnowTile ("Snow tile (m)", Float) = 8
        _SnowColor ("Snow tint", Color) = (0.955,0.94,0.91,1)
        _ShadeSnow ("Woodland snow tint", Color) = (0.86,0.875,0.89,1)
        _ScourColor ("Wind-scoured snow tint", Color) = (0.93,0.935,0.94,1)
        _PackedTex ("Packed snow", 2D) = "white" {}
        _PackedTile ("Packed snow tile (m)", Float) = 4
        _PathColor ("Trodden path tint", Color) = (0.80,0.765,0.71,1)
        _PathHalfWidth ("Path half width (m)", Float) = 1.42
        _SoilTex ("Frozen soil and grass", 2D) = "gray" {}
        _SoilTile ("Soil tile (m)", Float) = 5
        _RockTex ("Rock", 2D) = "gray" {}
        _RockNrm ("Rock slope map (rg)", 2D) = "gray" {}
        _RockTile ("Rock tile (m)", Float) = 7
        _RockTint ("Rock tint", Color) = (0.80,0.785,0.765,1)
        _MacroTex ("Macro variation", 2D) = "gray" {}
        _MacroTile ("Macro tile (m)", Float) = 180
        _MacroStrength ("Macro strength", Range(0,0.3)) = 0.10
        _NormalStrength ("Snow relief", Range(0,1.5)) = 0.4
        _AOStrength ("Occlusion strength", Range(0,1)) = 0.55
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 200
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

            sampler2D _LandMasks, _LandSlope, _PackedTex, _SoilTex, _RockTex, _RockNrm;
            float4 _LandRect;
            float _PackedTile, _SoilTile, _RockTile, _NormalStrength, _AOStrength, _PathHalfWidth;
            half4 _ShadeSnow, _ScourColor, _RockTint, _PathColor;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 color : COLOR; float2 texcoord : TEXCOORD0; };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wpos : TEXCOORD0;
                half3 wn : TEXCOORD1;
                half4 col : TEXCOORD2;
                half2 extra : TEXCOORD3;
                SHADOW_COORDS(4)
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.wn = UnityObjectToWorldNormal(v.normal);
                o.col = v.color;
                o.extra = v.texcoord;
                TRANSFER_SHADOW(o);
                return o;
            }

            half4 frag (v2f i) : SV_Target
            {
                float3 wp = i.wpos;
                half3 macro = CedarMacro(wp.xz);
                half3 n0 = normalize(i.wn);
                half packedM = i.col.r, rockM = i.col.g, shadeM = i.col.b, ao = i.col.a;
                half thin = i.extra.x, scour = i.extra.y;

                // ---- land maps, fading to the vertex data over the last metres before the board's edge
                float2 luv = (wp.xz - _LandRect.xy) * _LandRect.zw;
                float2 inset = min(luv, 1 - luv) / max(_LandRect.zw, 1e-6);
                half on = saturate(min(inset.x, inset.y) / 6) * step(1e-6, _LandRect.z);
                float4 masks = tex2D(_LandMasks, luv);
                half4 land = tex2D(_LandSlope, luv);
                half2 v = land.rg * 2 - 1;
                half2 slope = v * abs(v) * 2.5;
                n0 = normalize(lerp(n0, normalize(half3(-slope.x, 1, -slope.y)), on));
                rockM = lerp(rockM, masks.g, on);
                thin = lerp(thin, masks.b, on);
                scour = lerp(scour, land.b, on);
                ao *= lerp(1, land.a, on);
                float trail = lerp(6, masks.r * 6, on);
                float river = lerp(5, masks.a * 10 - 5, on);

                // ---- fresh snow
                half3 c = CedarSnowAlbedo(wp.xz, macro);
                half2 sn = CedarSnowSlope(wp.xz, scour);
                c *= lerp(half3(1, 1, 1), _ScourColor.rgb, scour);
                c *= lerp(half3(1, 1, 1), _ShadeSnow.rgb, shadeM * 0.85);

                // ---- thin snow: frozen soil and dead grass through patchy cover, never a hard speckle
                float2 gx = ddx(wp.xz), gz = ddy(wp.xz);
                UNITY_BRANCH if (thin > 0.12) // below this no patch can open
                {
                    half4 soil = tex2Dgrad(_SoilTex, wp.xz / _SoilTile, gx / _SoilTile, gz / _SoilTile);
                    half patch = smoothstep(0.60, 1.02, thin * (0.62 + 0.8 * macro.z) + soil.a * 0.42) * (1 - saturate(rockM * 1.5));
                    c = lerp(c, soil.rgb * half3(0.97, 0.95, 0.93), patch * 0.72);
                }

                // ---- trodden snow: around camp, and the paths
                half3 packed = tex2D(_PackedTex, wp.xz / _PackedTile).rgb * (0.94 + 0.12 * macro.z);
                c = lerp(c, packed * half3(0.93, 0.905, 0.87), packedM);
                half wander = (macro.z - 0.5) * 0.55 + (tex2D(_MacroTex, wp.xz / 3.1).r - 0.5) * 0.34;
                half edge = _PathHalfWidth + wander;
                half soft = 0.13 + 0.6 * fwidth(trail);
                half path = 1 - smoothstep(edge - soft, edge + soft, trail);
                half bank = smoothstep(edge, edge + 0.4, trail) * (1 - smoothstep(edge + 0.5, edge + 1.3, trail));
                c = lerp(c, packed * _PathColor.rgb, path * 0.96);
                c *= 1 + bank * 0.035;
                // the foot of the bank lies in its own shade
                ao *= 1 - 0.22 * saturate(1 - abs(trail - edge + 0.12) / (0.2 + soft)) * on;
                sn *= 1 - max(packedM * 0.6, path * 0.55);

                // ---- river bank: a shaded recess at the ice, then a rounded lip of snow
                half recess = saturate(1 - abs(river - 0.15) / 0.75);
                c *= lerp(half3(1, 1, 1), half3(0.93, 0.955, 0.97), recess);
                ao *= 1 - 0.10 * recess;

                // ---- exposed rock, projected from the side so its beds follow the contours of the slope.
                // Snow stays wherever the baked crags turn level, and in broad patches between outcrops.
                float2 side = pow(abs(n0.xz), 3) + 1e-4;
                side /= side.x + side.y;
                float strata = (wp.y + wp.x * 0.10 - wp.z * 0.13 + macro.x * 5.0) * 1.5;
                float2 ux = float2(wp.z, strata) / _RockTile, uz = float2(wp.x, strata) / _RockTile;
                float2 um = float2(wp.x + wp.z * 0.4, wp.z * 1.3 - wp.x * 0.3) / 58;
                float2 uxx = ddx(ux), uxy = ddy(ux), uzx = ddx(uz), uzy = ddy(uz), umx = ddx(um), umy = ddy(um);
                half grain = 0.10 + 0.6 * fwidth(rockM);
                half exposure = 0;
                half3 rockN = n0;
                UNITY_BRANCH if (rockM > 0.04) // most of the board has no rock: none of this is read there
                {
                    half3 rock = tex2Dgrad(_RockTex, ux, uxx, uxy).rgb * side.x + tex2Dgrad(_RockTex, uz, uzx, uzy).rgb * side.y;
                    half2 rnx = tex2Dgrad(_RockNrm, ux, uxx, uxy).rg * 2 - 1, rnz = tex2Dgrad(_RockNrm, uz, uzx, uzy).rg * 2 - 1;
                    rockN = normalize(n0 + (half3(0, rnx.y, rnx.x) * side.x + half3(rnz.x, rnz.y, 0) * side.y) * 1.1);
                    half rockLum = dot(rock, half3(0.33, 0.34, 0.33));
                    half wide = tex2Dgrad(_MacroTex, wp.xz / 67 + 0.13, gx / 67, gz / 67).r;
                    // the same creases again at four times the size, so faces hold together from afar
                    half mass = tex2Dgrad(_RockTex, um, umx, umy).g;
                    rock *= _RockTint.rgb * (0.62 + 0.75 * mass);
                    half level = (n0.y - 0.80) * 1.7 + (rockN.y - n0.y) * 0.8 + (0.44 - rockLum) * 1.5 + (0.42 - mass) * 1.1;
                    half broken = tex2Dgrad(_MacroTex, wp.xz / 4.7, gx / 4.7, gz / 4.7).r;
                    half need = 0.50 + (wide - 0.5) * 1.0 + (macro.z - 0.5) * 1.3 + (broken - 0.5) * 1.2 + level * (1 - scour * 0.25);
                    exposure = smoothstep(need - grain, need + grain, rockM) * smoothstep(0.04, 0.22, rockM);
                    exposure *= smoothstep(0.985, 0.93, n0.y);
                    // a dusting stays on the rock itself
                    exposure *= 1 - 0.35 * smoothstep(0.45, 0.75, broken * 0.6 + rockN.y * 0.3);
                    // distant hills beyond the board keep their form but lose the fine rock grain with the haze
                    exposure *= 1 - 0.85 * saturate(WinterHazeAmount(wp) * 1.6);
                    c = lerp(c, rock, exposure);
                }

                // ---- light
                half3 n = WinterPerturbUp(n0, sn, _NormalStrength * (1 - exposure));
                n = normalize(lerp(n, rockN, exposure));
                half atten = SHADOW_ATTENUATION(i);
                half occ = lerp(1, ao, _AOStrength);
                half3 lit = WinterLit(c, n, occ, atten, 0.05h) * lerp(1, occ, 0.35);
                return half4(WinterFinish(lit, wp), 1);
            }
            ENDCG
        }
    }
    FallBack "Legacy Shaders/VertexLit"
}
