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
                        #include "ClaxStoredInput.hlsl"

            float4 Frag(Interpolators input) : SV_Target
            {
                int mode;
                int2 pixel = LogicalPixel(input.topUV, mode);
                StoredPixel data;
                if (!ReadStored(pixel, data))
                    return float4(1, 0, 1, 1);
                if (data.code == 0u)
                    return float4(0, 0, 0, 1);

                if (mode == 2)
                    return float4(data.surface.albedo, 1);
                if (mode == 3)
                    return float4(data.surface.normalWS * 0.5 + 0.5, 1);
                if (mode == 4)
                {
                    float gray = saturate(data.eyeZ / 32.0);
                    return float4(gray, gray, gray, 1);
                }
                if (mode == 5)
                {
                    float3 tint = data.code == 128u ? float3(0, 1, 1) : float3(1, 0.5, 0);
                    return float4(tint * data.surface.roughness, 1);
                }
                return float4(1, 0, 1, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "LightStored"
            Tags { "LightMode" = "ClaxStoredLighting" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment LitFrag
            #include "ClaxStoredInput.hlsl"

            float4x4 _ClaxViewToWorld;
            float4 _ClaxCameraWS;
            float4 _ClaxSunDirection;
            float4 _ClaxSunRGB;
            float4 _ClaxPointPositionRadius;
            float4 _ClaxPointRGB;

            float4 LitFrag(Interpolators input) : SV_Target
            {
                int mode;
                int2 pixel = LogicalPixel(input.topUV, mode);
                StoredPixel data;
                if (!ReadStored(pixel, data))
                    return float4(1, 0, 1, 1);
                if (data.code == 0u)
                    return float4(0, 0, 0, 1);

                float3 positionWS, viewWS;
                if (!ClaxReconstruct(pixel, _ClaxDisplay.xy, data.eyeZ, _ClaxClipToView,
                    _ClaxViewToWorld, _ClaxCameraWS.xyz, positionWS, viewWS))
                    return float4(1, 0, 1, 1);

                float3 color;
                if (!ClaxEvaluateLighting(data.surface, positionWS, viewWS,
                    _ClaxSunDirection.xyz, _ClaxSunRGB.xyz, _ClaxPointPositionRadius,
                    _ClaxPointRGB.xyz, color))
                    return float4(1, 0, 1, 1);
                return float4(color, 1);
            }
            ENDHLSL
        }
    }
    FallBack Off
}