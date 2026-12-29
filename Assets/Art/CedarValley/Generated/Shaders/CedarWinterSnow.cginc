// Snow shared by the ground and the river's snow shelf, so the two meet without a seam: the same
// texture, tint, tone variation and relief at the same world position.
#ifndef CEDAR_WINTER_SNOW_INCLUDED
#define CEDAR_WINTER_SNOW_INCLUDED

sampler2D _SnowTex, _SnowNrm, _MacroTex;
float _SnowTile, _MacroTile, _MacroStrength;
half4 _SnowColor;

// broad (180 m), medium (41 m) and small (11 m) variation of one soft noise
inline half3 CedarMacro(float2 xz)
{
    return half3(tex2D(_MacroTex, xz / _MacroTile).r, tex2D(_MacroTex, xz / (_MacroTile * 0.23) + 0.37).r, tex2D(_MacroTex, xz / (_MacroTile * 0.061) + 0.71).r);
}

inline half3 CedarSnowAlbedo(float2 xz, half3 macro)
{
    half3 snow = tex2D(_SnowTex, xz / _SnowTile).rgb * _SnowColor.rgb;
    // warm and cool snow drift into each other over tens of metres; neither is ever pure white
    half warm = saturate((macro.y - 0.5) * 1.6 + (macro.x - 0.5) * 1.2 + 0.5);
    snow *= lerp(half3(0.965, 0.985, 1.012), half3(1.012, 1.0, 0.972), warm);
    return snow * (1 + ((macro.x - 0.5) * 1.3 + (macro.z - 0.5) * 0.7) * _MacroStrength);
}

// relief slopes: soft drifts everywhere, stretched into wind ripples where the wind scours
inline half2 CedarSnowSlope(float2 xz, half scour)
{
    half2 sn = tex2D(_SnowNrm, xz / _SnowTile).rg * 2 - 1;
    float2 wuv = float2(xz.x * 0.83 + xz.y * 0.55, xz.y * 0.83 - xz.x * 0.55) / _SnowTile * float2(0.45, 2.2);
    half2 r = tex2D(_SnowNrm, wuv).rg * 2 - 1;
    half2 ripple = half2(r.x * 0.83 * 0.45 - r.y * 0.55, r.x * 0.55 * 0.45 + r.y * 0.83) * 1.7;
    return lerp(sn, ripple, saturate(scour * 1.2));
}

#endif
