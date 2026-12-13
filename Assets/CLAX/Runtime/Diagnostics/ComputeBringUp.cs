using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace CLAX.Diagnostics
{
    [DisallowMultipleComponent]
    public sealed class ComputeBringUp : MonoBehaviour
    {
        private const string Prefix = "[CLAX][Compute]";
        private const string KernelName = "TransformValues";
        private const int LogicalCount = 67;
        private const uint Sentinel = 0xDEADBEEFu;

        [SerializeField] private ComputeShader _computeShader;

        private void Start()
        {
            GraphicsDeviceType api = SystemInfo.graphicsDeviceType;

            if (Application.platform == RuntimePlatform.Android &&
                api != GraphicsDeviceType.Vulkan)
            {
                Debug.LogError($"{Prefix} FAIL; API={api}; Expected Vulkan on Android.", this);
                return;
            }

            if (!SystemInfo.supportsComputeShaders)
            {
                Debug.LogError($"{Prefix} FAIL; API={api}; Compute shaders unsupported.", this);
                return;
            }

            if (_computeShader == null)
            {
                Debug.LogError($"{Prefix} FAIL; API={api}; Compute shader not assigned.", this);
                return;
            }

            string outcome;
            try
            {
                outcome = RunTest();
            }
            catch (Exception exception)
            {
                Debug.LogError($"{Prefix} FAIL; API={api}; " +
                               $"{exception.GetType().Name}: {exception.Message}", this);
                return;
            }

            Debug.Log($"{Prefix} PASS; API={api}; {outcome}", this);
        }

        private string RunTest()
        {
            if (!_computeShader.HasKernel(KernelName))
                throw new InvalidOperationException($"Missing kernel '{KernelName}'.");

            int kernel = _computeShader.FindKernel(KernelName);
            if (!_computeShader.IsSupported(kernel))
                throw new InvalidOperationException($"Kernel '{KernelName}' unsupported on this device.");

            _computeShader.GetKernelThreadGroupSizes(kernel,
                out uint threadsX, out uint threadsY, out uint threadsZ);

            if (threadsX != 64u || threadsY != 1u || threadsZ != 1u)
                throw new InvalidOperationException(
                    $"Unexpected kernel dimensions {threadsX}x{threadsY}x{threadsZ}; expected 64x1x1.");

            int groupWidth = (int)threadsX;
            int groupsX = (LogicalCount + groupWidth - 1) / groupWidth;
            int capacity = groupsX * groupWidth;

            var input = new uint[capacity];
            var output = new uint[capacity];

            for (int i = 0; i < capacity; i++)
                input[i] = i < LogicalCount ? (uint)i + 3u : Sentinel;

            using (var buffer = new GraphicsBuffer(
                GraphicsBuffer.Target.Structured, capacity, sizeof(uint)))
            {
                buffer.SetData(input);
                _computeShader.SetInt(Shader.PropertyToID("_LogicalCount"), LogicalCount);
                _computeShader.SetBuffer(kernel, Shader.PropertyToID("_Values"), buffer);
                _computeShader.Dispatch(kernel, groupsX, 1, 1);

                // Intentionally synchronous, one-shot diagnostic readback.
                buffer.GetData(output);

                for (int i = 0; i < capacity; i++)
                {
                    uint expected = i < LogicalCount
                        ? 3u * ((uint)i + 3u) + 7u
                        : Sentinel;

                    if (output[i] != expected)
                    {
                        string region = i < LogicalCount ? "value" : "guard";
                        throw new InvalidOperationException(
                            $"Mismatch at index {i} ({region}); " +
                            $"Expected={expected} (0x{expected:X8}); " +
                            $"Actual={output[i]} (0x{output[i]:X8}).");
                    }
                }
            }

            return $"Threads={threadsX}x{threadsY}x{threadsZ}; Groups={groupsX}x1x1; " +
                   $"Values={LogicalCount}; Guard={capacity - LogicalCount}; " +
                   "Readback=one-shot diagnostic";
        }
    }
}