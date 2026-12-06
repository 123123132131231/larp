Texture2D<float4> sourceImage : register(t0);
RWTexture2D<float4> outputImage : register(u0);

cbuffer Parameters : register(b0)
{
    uint2 sourceSize;
    uint2 outputSize;
    float2 jitter;
    uint flags;
    uint padding;
};

float sinc(float x)
{
    x = abs(x);
    if (x < 0.00001) return 1.0;
    if (x >= 2.0) return 0.0;
    const float pi = 3.14159265358979323846;
    float p = pi * x;
    return (sin(p) / p) * (sin(p * 0.5) / (p * 0.5));
}

float3 srgbEncode(float3 c)
{
    c = max(c, 0.0);
    float3 low = c * 12.92;
    float3 high = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
    float3 result;
    result.x = c.x <= 0.0031308 ? low.x : high.x;
    result.y = c.y <= 0.0031308 ? low.y : high.y;
    result.z = c.z <= 0.0031308 ? low.z : high.z;
    return result;
}

[numthreads(8, 8, 1)]
void main(uint3 dispatchId : SV_DispatchThreadID)
{
    uint2 outPixel = dispatchId.xy;
    if (any(outPixel >= outputSize)) return;

    float2 scale = float2(sourceSize) / float2(outputSize);
    float2 sourcePosition = (float2(outPixel) + 0.5) * scale - 0.5 + jitter;
    int2 basePixel = int2(floor(sourcePosition));

    float4 sum = 0.0;
    float totalWeight = 0.0;
    float4 localMin = 3.402823466e+38;
    float4 localMax = -3.402823466e+38;

    [unroll]
    for (int y = -1; y <= 2; ++y)
    {
        [unroll]
        for (int x = -1; x <= 2; ++x)
        {
            int2 tap = clamp(basePixel + int2(x, y), int2(0, 0), int2(sourceSize) - 1);
            float4 value = sourceImage.Load(int3(tap, 0));
            float weight = sinc(sourcePosition.x - float(basePixel.x + x))
                         * sinc(sourcePosition.y - float(basePixel.y + y));
            sum += value * weight;
            totalWeight += weight;
            localMin = min(localMin, value);
            localMax = max(localMax, value);
        }
    }

    float4 reconstructed = clamp(sum / max(abs(totalWeight), 0.00001), localMin, localMax);
    if ((flags & 1u) != 0u) reconstructed.rgb = srgbEncode(reconstructed.rgb);
    outputImage[outPixel] = reconstructed;
}