using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;


namespace CLAX.Diagnostics
{
    [DisallowMultipleComponent]
    public sealed class StartupDiagnostics : MonoBehaviour
    {
        private const string Prefix = "[CLAX][Startup]";
        private static bool s_hasReported;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetReportState()
        {
            s_hasReported = false;
        }

        private void Start()
        {
            if (s_hasReported)
                return;

            s_hasReported = true;

            bool isAndroidPlayer = Application.platform == RuntimePlatform.Android;
            GraphicsDeviceType graphicsApi = SystemInfo.graphicsDeviceType;
            Resolution display = Screen.currentResolution;
            string refreshHz = display.refreshRateRatio.value.ToString(
                "F2", CultureInfo.InvariantCulture);

            Debug.Log($"{Prefix} BEGIN v1");
            Debug.Log($"{Prefix} App={Application.identifier}; " +
                      $"AppVersion={Application.version}; Unity={Application.unityVersion}; " +
                      $"Platform={Application.platform}; DevelopmentBuild={Debug.isDebugBuild}");
            Debug.Log($"{Prefix} DeviceModel={SystemInfo.deviceModel}; " +
                      $"OS={SystemInfo.operatingSystem}; CPU={SystemInfo.processorType}; " +
                      $"CPUCount={SystemInfo.processorCount}; " +
                      $"CPUReportedMHz={SystemInfo.processorFrequency}");
            Debug.Log($"{Prefix} GPU={SystemInfo.graphicsDeviceName}; " +
                      $"Vendor={SystemInfo.graphicsDeviceVendor}; API={graphicsApi}; " +
                      $"GraphicsDeviceVersion={SystemInfo.graphicsDeviceVersion}; " +
                      $"ShaderLevel={SystemInfo.graphicsShaderLevel}");
            Debug.Log($"{Prefix} ReportedCapabilities: " +
                      $"ComputeShaders={SystemInfo.supportsComputeShaders}; " +
                      $"VertexBufferInputs={SystemInfo.maxComputeBufferInputsVertex}; " +
                      $"Instancing={SystemInfo.supportsInstancing}; " +
                      $"AsyncGPUReadback={SystemInfo.supportsAsyncGPUReadback}; " +
                      $"IndirectArguments={SystemInfo.supportsIndirectArgumentsBuffer}");
            Debug.Log($"{Prefix} ReportedRenderTextureCapabilities: " +
                      $"ARGB32={SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB32)}; " +
                      $"ARGBHalf={SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)}; " +
                      $"Depth={SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Depth)}; " +
                      $"MRTCount={SystemInfo.supportedRenderTargetCount}; " +
                      $"MaxTextureSize={SystemInfo.maxTextureSize}");
            Debug.Log($"{Prefix} Screen={Screen.width}x{Screen.height}; " +
                      $"ReportedDisplayMode={display.width}x{display.height}; " +
                      $"ReportedRefreshHz={refreshHz}; Orientation={Screen.orientation}; " +
                      $"ColorSpace={QualitySettings.activeColorSpace}; " +
                      $"QualityMSAA={QualitySettings.antiAliasing}; " +
                      $"TargetFrameRate={Application.targetFrameRate}; " +
                      $"VSyncCount={QualitySettings.vSyncCount}");

            if (!isAndroidPlayer)
            {
                Debug.Log($"{Prefix} VulkanGate=NOT_APPLICABLE (non-Android runtime)");
            }
            else if (graphicsApi != GraphicsDeviceType.Vulkan)
            {
                Debug.LogError($"{Prefix} VulkanGate=FAIL; ActiveAPI={graphicsApi}; Expected=Vulkan");
            }
            else
            {
                Debug.Log($"{Prefix} VulkanGate=PASS (active API reported by Unity only)");
            }

            Debug.Log($"{Prefix} END v1");
        }
    }
}