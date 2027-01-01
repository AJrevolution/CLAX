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
        
        Pass
        {
            Name "DrawArenaParticles"
            Tags { "LightMode" = "ClaxArenaParticles" }
            Cull Off
            ZWrite Off
            ZTest Always
            Blend One One
            ColorMask RGB

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma vertex ParticleVert
            #pragma fragment ParticleFrag
            #include "ClaxDeferredCommon.hlsl"
            #include "ClaxParticleData.hlsl"

            StructuredBuffer<ClaxParticle> _ClaxParticles;
            Texture2D<float> _ClaxDepth;
            float4x4 _ClaxParticleView;
            float4x4 _ClaxLogicalProjection;
            float4 _ClaxPlanes;

            struct ParticleVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 local : TEXCOORD0;
                float2 topUV : TEXCOORD1;
                nointerpolation float eyeZ : TEXCOORD2;
                nointerpolation float3 color : TEXCOORD3;
            };

            float2 ParticleCorner(uint corner)
            {
                bool right = corner == 1u || corner == 2u || corner == 4u;
                bool top = corner == 2u || corner == 4u || corner == 5u;
                return float2(right ? 1.0 : -1.0, top ? 1.0 : -1.0);
            }

            ParticleVaryings ParticleVert(uint vertexID : SV_VertexID)
            {
                ParticleVaryings output = (ParticleVaryings)0;
                output.positionCS = float4(2.0, 2.0, 0.5, 1.0);
                uint id = vertexID / 6u;
                if (id >= CLAX_PARTICLE_CAPACITY)
                    return output;

                ClaxParticle particle = _ClaxParticles[id];
                float halfSize = particle.positionSize.w;
                if (particle.colorLive.w != 1.0 || !ClaxFinite(particle.colorLive.rgb) ||
                    !(halfSize > 0.0) || !isfinite(halfSize))
                    return output;

                float4 view = mul(_ClaxParticleView, float4(particle.positionSize.xyz, 1.0));
                float eyeZ = -view.z;
                if (!ClaxFinite(view.xyz) || !(eyeZ > _ClaxPlanes.x && eyeZ < _ClaxPlanes.y))
                    return output;

                float2 local = ParticleCorner(vertexID % 6u);
                view.xy += local * halfSize;

                // Presentation may rotate. Depth addresses stay in logical camera space.
                float4 logical = mul(_ClaxLogicalProjection, view);
                float4 raster = mul(UNITY_MATRIX_P, view);
                if (!(logical.w > 0.0 && raster.w > 0.0) ||
                    !all(isfinite(logical)) || !all(isfinite(raster)))
                    return output;

                float2 ndc = logical.xy / logical.w;
                output.topUV = float2(0.5 + 0.5 * ndc.x, 0.5 - 0.5 * ndc.y);
                output.positionCS = raster;
                output.local = local;
                output.eyeZ = eyeZ;
                output.color = particle.colorLive.rgb;
                return output;
            }

            bool ParticleVisible(float raw, float eyeZ)
            {
            #if defined(UNITY_REVERSED_Z)
                if (raw == 0.0)
                    return true;
            #else
                if (raw == 1.0)
                    return true;
            #endif
                float sceneEyeZ;
                if (!ClaxEyeDepth(raw, float2(1.0, 0.0), _ClaxDepthRows,
                    _ClaxPlanes.xy, sceneEyeZ))
                    return false;

                return eyeZ < sceneEyeZ;
            }

            float4 ParticleFrag(ParticleVaryings input) : SV_Target
            {
                float weight = saturate(1.0 - dot(input.local, input.local));
                if (weight <= 0.0)
                    discard;

                int2 pixel = ClaxScreenPixel(input.topUV);
                int2 address = ClaxMapRow(pixel);
                float raw = _ClaxDepth.Load(int3(address, 0));
                if (!ParticleVisible(raw, input.eyeZ))
                    discard;

                return float4(input.color * (weight * weight), 0.0);
            }
            ENDHLSL
        }
        
        Pass
        {
            Name "CompareStored"
            Tags { "LightMode" = "ClaxCompareStored" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma multi_compile _ CLAX_G1_OCT8
            #pragma vertex CompareVert
            #pragma fragment CompareFrag
            #include "HLSLSupport.cginc"
            #include "ClaxComparison.hlsl"

            Texture2D<float4> _ClaxG0;
            Texture2D<float4> _ClaxG1;
            Texture2D<float> _ClaxDepth;

            float4 CompareFrag(float4 positionCS : SV_POSITION) : SV_Target
            {
                int3 p = int3((int2)floor(positionCS.xy), 0);
                return CompareShade(p.xy, _ClaxG0.Load(p), _ClaxG1.Load(p), _ClaxDepth.Load(p));
            }
            ENDHLSL
        }

        Pass
        {
            Name "CompareNative"
            Tags { "LightMode" = "ClaxCompareNative" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma only_renderers vulkan
            #pragma multi_compile _ CLAX_G1_OCT8
            #pragma vertex CompareVert
            #pragma fragment CompareFrag
            #include "HLSLSupport.cginc"
            #include "ClaxComparison.hlsl"

            UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT(0);
            UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT(1);
            UNITY_DECLARE_FRAMEBUFFER_INPUT_FLOAT(2);

            float4 CompareFrag(float4 positionCS : SV_POSITION) : SV_Target
            {
                float4 g0 = UNITY_READ_FRAMEBUFFER_INPUT(0, positionCS);
                float4 g1 = UNITY_READ_FRAMEBUFFER_INPUT(1, positionCS);
                float4 depth = UNITY_READ_FRAMEBUFFER_INPUT(2, positionCS);
                return CompareShade((int2)floor(positionCS.xy), g0, g1, depth.x);
            }
            ENDHLSL
        }
    }
    FallBack Off
}