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
            #pragma multi_compile _ CLAX_G1_OCT8
            #include "ClaxStoredInput.hlsl"

                       float4 LitFrag(Interpolators input) : SV_Target
            {
                int mode;
                int2 pixel = LogicalPixel(input.topUV, mode);
                StoredPixel data;
                if (!ReadStored(pixel, data))
                    return float4(1, 0, 1, 1);
                if (data.code == 0u)
                    return float4(0, 0, 0, 1);

                return ClaxShade(pixel, data.surface, data.eyeZ);
            }
            ENDHLSL
        }

        Pass
        {
            Name "LightNative"
            Tags { "LightMode" = "ClaxNativeLighting" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma vertex NativeVert
            #pragma fragment NativeFrag
            #include "HLSLSupport.cginc"
            #include "ClaxDeferredCommon.hlsl"

            UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT(0);
            UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT(1);
            UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT(2);

            float4 NativeVert(uint id : SV_VertexID) : SV_POSITION
            {
                float2 uv = float2((id << 1u) & 2u, id & 2u);
                return float4(uv * 2.0 - 1.0, 0.5, 1.0);
            }

            float4 NativeFrag(float4 positionCS : SV_POSITION) : SV_Target
            {
                float4 g0 = UNITY_READ_FRAMEBUFFER_INPUT(0, positionCS);
                uint code = ClaxSurfaceCode(g0.a);
                if (code == 0u)
                    return float4(0, 0, 0, 1);

                float4 g1 = UNITY_READ_FRAMEBUFFER_INPUT(1, positionCS);
                float4 depth = UNITY_READ_FRAMEBUFFER_INPUT(2, positionCS);
                ClaxSurface surface;
                if (!ClaxDecodeSurface(code, g0.rgb, g1, surface))
                    return float4(1, 0, 1, 1);

                float eyeZ;
                if (!ClaxEyeDepth(depth.x, float2(1, 0), _ClaxDepthRows, _ProjectionParams.yz, eyeZ))
                    return float4(1, 0, 1, 1);

                int2 pixel = ClaxMapRow((int2)floor(positionCS.xy));
                return ClaxShade(pixel, surface, eyeZ);
            }
            ENDHLSL
        }

        Pass
        {
            Name "PresentNative"
            Tags { "LightMode" = "ClaxNativePresent" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma vertex Vert
            #pragma fragment PresentFrag
            #include "ClaxDeferredCommon.hlsl"

            Texture2D<float4> _ClaxNativeLit;

            float4 PresentFrag(Interpolators input) : SV_Target
            {
                int2 address = ClaxMapRow(ClaxScreenPixel(input.topUV));
                return float4(_ClaxNativeLit.Load(int3(address, 0)).rgb, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "LightMatched"
            Tags { "LightMode" = "ClaxMatchedLighting" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma vertex MatchedVert
            #pragma fragment MatchedFrag
            #include "ClaxMatchedLighting.hlsl"

            float4 MatchedVert(uint id : SV_VertexID) : SV_POSITION
            {
                float2 uv = float2((id << 1u) & 2u, id & 2u);
                return float4(uv * 2.0 - 1.0, 0.5, 1.0);
            }

            float4 MatchedFrag(float4 positionCS : SV_POSITION) : SV_Target
            {
                return ClaxLightTexel((int2)floor(positionCS.xy));
            }
            ENDHLSL
        }

        Pass
        {
            Name "PresentMatched"
            Tags { "LightMode" = "ClaxMatchedPresent" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma vertex Vert
            #pragma fragment PresentMatchedFrag
            #include "ClaxDeferredCommon.hlsl"

            Texture2D<float4> _ClaxMatchedLit;

            float4 PresentMatchedFrag(Interpolators input) : SV_Target
            {
                int2 address = ClaxMapRow(ClaxScreenPixel(input.topUV));
                return float4(_ClaxMatchedLit.Load(int3(address, 0)).rgb, 1);
            }
            ENDHLSL
        }
        
        Pass
        {
            Name "LightFieldStored"
            Tags { "LightMode" = "ClaxFieldLighting" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma vertex Vert
            #pragma fragment FieldLitFrag
            #define CLAX_ARENA_FIELD 1
            #include "ClaxStoredInput.hlsl"

            float4 FieldLitFrag(Interpolators input) : SV_Target
            {
                int mode;
                int2 pixel = LogicalPixel(input.topUV, mode);
                StoredPixel data;
                if (!ReadStored(pixel, data))
                    return float4(1, 0, 1, 1);
                if (data.code == 0u)
                    return float4(0, 0, 0, 1);

                return ClaxShade(pixel, data.surface, data.eyeZ);
            }
            ENDHLSL
        }
    }
    FallBack Off
}