// Compile as ps_2_0 with fxc /T ps_2_0 /E main /Fo PanelTone.ps PanelTone.hlsl
sampler2D source : register(s0);
float3 gain : register(c0);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 pixel = tex2D(source, uv);
    return float4(pixel.rgb * gain, pixel.a);
}
