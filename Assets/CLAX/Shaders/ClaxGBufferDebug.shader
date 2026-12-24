Shader "CLAX/GBufferDebug"
{
    SubShader
    {
        Tags { "RenderPipeline" = "ClaxRenderPipeline" }

        Pass
        {
            Name "DisplayStored"
            Tags { "LightMode" = "ClaxGBufferDebug" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            Texture2D<float4> _ClaxG0;
            Texture2D<float4> _ClaxG1;
            Texture2D<float> _ClaxDepth;
            float4 _ClaxDisplay;
            float4 _ClaxDepthRows;
            float4x4 _ClaxClipToView;

            struct Interpolators
            {
                float4 positionCS : SV_POSITION;
                float2 topUV : TEXCOORD0;
            };

            Interpolators Vert(uint id : SV_VertexID)
            {
                float2 uv = float2((id << 1u) & 2u, id & 2u);
                float4 view = mul(_ClaxClipToView, float4(uv * 2.0 - 1.0, 0.0, 1.0));
                Interpolators output;
                // Keep Unity's presentation transform, including Android surface rotation.
                output.positionCS = mul(UNITY_MATRIX_P, view);
                output.topUV = float2(uv.x, 1.0 - uv.y);
                return output;
            }

            int2 SourcePixel(float2 topUV, out int mode)
            {
                int2 size = (int2)_ClaxDisplay.xy;
                int2 pixel = min((int2)(saturate(topUV) * size), size - 1);
                mode = (int)_ClaxDisplay.z;
                if (mode == 1)
                {
                    int2 split = (size + 1) / 2;
                    bool right = pixel.x >= split.x;
                    bool bottom = pixel.y >= split.y;
                    int2 origin = int2(right ? split.x : 0, bottom ? split.y : 0);
                    int2 extent = int2(right ? size.x : split.x, bottom ? size.y : split.y) - origin;
                    mode = 2 + (right ? 1 : 0) + (bottom ? 2 : 0);
                    pixel = ((2 * (pixel - origin) + 1) * size) / (2 * extent);
                }

                pixel = clamp(pixel, int2(0, 0), size - 1);
                if (_ClaxDisplay.w < 0.5)
                    pixel.y = size.y - 1 - pixel.y;
                return pixel;
            }

            float EyeDistance(float raw)
            {
                #if defined(SHADER_API_GLCORE) || defined(SHADER_API_GLES3)
                    raw = raw * 2.0 - 1.0;
                #endif
                float4 p = _ClaxDepthRows;
                return (p.y - raw * p.w) / (p.x - raw * p.z);
            }

            float4 Frag(Interpolators input) : SV_Target
            {
                int mode;
                int3 address = int3(SourcePixel(input.topUV, mode), 0);
                float4 surface = _ClaxG0.Load(address);
                float4 packedNormal = _ClaxG1.Load(address);
                float raw = _ClaxDepth.Load(address);
                uint code = (uint)round(saturate(surface.a) * 255.0);
                if (code == 0u)
                    return float4(0, 0, 0, 1);

                bool deck = code == 128u;
                float roughness = packedNormal.a;
                float3 n = packedNormal.xyz * 2.0 - 1.0;
                float eye = EyeDistance(raw);
                bool valid = (deck || code == 255u) &&
                    abs(roughness - (deck ? 0.8 : 0.4)) <= 0.5 / 255.0 &&
                    abs(dot(n, n) - 1.0) < 0.02 && eye > 0.0 && eye <= _ProjectionParams.z + 0.01;
                if (!valid)
                    return float4(1, 0, 1, 1);

                if (mode == 2)
                    return float4(surface.rgb, 1);
                if (mode == 3)
                    return float4(normalize(n) * 0.5 + 0.5, 1);
                if (mode == 4)
                {
                    float gray = saturate(eye / 32.0);
                    return float4(gray, gray, gray, 1);
                }

                float3 tint = deck ? float3(0, 1, 1) : float3(1, 0.5, 0);
                return float4(tint * roughness, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}