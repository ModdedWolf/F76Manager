#ifndef STEALTH_R
#define STEALTH_R 1.0
#define STEALTH_G 0.0
#define STEALTH_B 0.0
#endif
#ifndef STEALTH_RIM
#define STEALTH_RIM 1.0
#endif
#ifndef STEALTH_OUTLINE
#define STEALTH_OUTLINE 1
#endif
#ifndef STEALTH_OUTLINE_PX
#define STEALTH_OUTLINE_PX 7
#endif
#ifndef STEALTH_DAMASCUS
#define STEALTH_DAMASCUS 0
#endif

cbuffer CB2 : register(b2)
{
    float4 Tint;
};

Texture2D SceneTex : register(t0);
Texture2D RefractionTex : register(t1);
SamplerState SceneSampler : register(s0);
SamplerState RefractionSampler : register(s1);

static const float3 StealthColor = float3(STEALTH_R, STEALTH_G, STEALTH_B);

bool IsCloaked(float strength)
{
    return strength > 0.24 && strength < 0.26;
}

#if STEALTH_DAMASCUS
static const float DamascusScale = 4.0;
static const float DamascusTwist = 1.2;
static const float DamascusLines = 12.0;
static const float DamascusDark = 0.10;
static const float DamascusPale = 0.55;

float DamascusField(float2 p)
{
    p *= DamascusScale;
    float2 q = p + DamascusTwist * float2(sin(p.y * 1.7 + 1.3 * sin(p.x * 0.9)),
                                          sin(p.x * 1.5 + 1.1 * sin(p.y * 1.2)));
    float2 r = q + 0.35 * float2(sin(q.y * 3.9 + 0.7), sin(q.x * 3.3 + 2.1));
    return (r.y + 0.45 * sin(r.x * 1.3 + r.y * 0.4) + 0.18 * sin(r.x * 4.1 - r.y * 1.7)) * DamascusLines;
}

float3 DamascusColor(float g, float fw)
{
    float aa = clamp(fw * 1.5, 0.02, 0.5);
    float light = smoothstep(0.5 - aa, 0.5 + aa, abs(frac(g) - 0.5) * 2.0);
    float3 lightCol = frac(floor(g) * 0.5) > 0.25 ? lerp(StealthColor, float3(1.0, 1.0, 1.0), DamascusPale) : StealthColor;
    return lerp(StealthColor * DamascusDark, lightCol, light);
}
#endif

#define CLOAK_AT(dx, dy) IsCloaked(RefractionTex.Sample(RefractionSampler, uv, int2(dx, dy)).z)
#define RING_AXES(i) || CLOAK_AT(-i, 0) || CLOAK_AT(i, 0) || CLOAK_AT(0, -i) || CLOAK_AT(0, i)
#define RING_DIAG(i) || CLOAK_AT(i, i) || CLOAK_AT(i, -i) || CLOAK_AT(-i, i) || CLOAK_AT(-i, -i)

float4 main(float4 position : SV_POSITION, float2 uv : TEXCOORD0) : SV_Target
{
    float4 refr = RefractionTex.Sample(RefractionSampler, uv);

#if STEALTH_DAMASCUS
    float aspect = abs(ddy(uv.y)) / max(abs(ddx(uv.x)), 1e-6);
    float damascusG = DamascusField(float2(uv.x * aspect, uv.y));
    float damascusFw = fwidth(damascusG);
#endif

    float k = refr.z * 0.125;
    float2 offs = 2.0 * k * (refr.xy - 0.5);
    float2 base = float2(uv.x - offs.x, uv.y + offs.y);

    float2 hi = (base - 0.85) * 0.78 + 0.85;
    float2 clamped = (0.85 < base) ? hi : base;
    float2 lo = 0.15 - (0.15 - base) * 0.78;
    clamped = (base < 0.15) ? lo : clamped;
    float2 refrUv = (clamped - base) * refr.z + base;

    float4 refracted = SceneTex.Sample(SceneSampler, refrUv);
    bool masked = RefractionTex.Sample(RefractionSampler, refrUv).w != 0.0;
    float4 sel = masked ? refracted : SceneTex.Sample(SceneSampler, uv);

    if (IsCloaked(refr.z))
    {
#if STEALTH_DAMASCUS
        return float4(0.545 * sel.rgb + 0.455 * DamascusColor(damascusG, damascusFw), sel.a);
#else
        return float4(0.545 * sel.rgb + 0.455 * StealthColor, sel.a);
#endif
    }

#if STEALTH_OUTLINE
    bool edge = false
        RING_AXES(1)
#if STEALTH_OUTLINE_PX >= 2
        RING_AXES(2)
#endif
#if STEALTH_OUTLINE_PX >= 3
        RING_AXES(3)
#endif
#if STEALTH_OUTLINE_PX >= 4
        RING_AXES(4)
#endif
#if STEALTH_OUTLINE_PX >= 5
        RING_AXES(5)
#endif
#if STEALTH_OUTLINE_PX >= 6
        RING_AXES(6)
#endif
#if STEALTH_OUTLINE_PX >= 7
        RING_AXES(7)
#endif
        RING_DIAG(1)
#if STEALTH_OUTLINE_PX >= 2
        RING_DIAG(2)
#endif
#if STEALTH_OUTLINE_PX >= 3
        RING_DIAG(3)
#endif
#if STEALTH_OUTLINE_PX >= 4
        RING_DIAG(4)
#endif
#if STEALTH_OUTLINE_PX >= 5
        RING_DIAG(5)
#endif
#if STEALTH_OUTLINE_PX >= 6
        RING_DIAG(6)
#endif
#if STEALTH_OUTLINE_PX >= 7
        RING_DIAG(7)
#endif
        ;
    if (edge)
        return float4(StealthColor * STEALTH_RIM, sel.a);
#endif

    return sel;
}
