#ifndef MARKER_CLAMP
#define MARKER_CLAMP 1
#endif
#ifndef MARKER_OFFSET
#define MARKER_OFFSET 1
#endif

cbuffer CB1 : register(b1)
{
    float4 RefractionPower;
};

Texture2D NormalTex : register(t1);
SamplerState NormalSampler : register(s1);

float4 main(float4 position : SV_POSITION, float4 tex0 : TEXCOORD0, float4 tex1 : TEXCOORD1) : SV_Target
{
    float2 n = NormalTex.Sample(NormalSampler, tex0.xy).xy;
#if MARKER_CLAMP
    n = max(min(n, 0.1), -0.1);
#endif
#if MARKER_OFFSET
    float2 offs = (n * 0.9 + tex1.xy) / tex0.z;
#else
    float2 offs = (n * 0.9) / tex0.z;
#endif

    float strength = tex0.w * RefractionPower.x;
    bool cloaked = tex1.w > 0.24 && tex1.w < 0.26;

    float4 o;
    o.xy = offs * 0.5 + 0.5;
    o.z = cloaked ? 0.25 : strength;
    o.w = 1.0;
    return o;
}
