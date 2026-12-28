# CLAX

CLAX is a Unity 6 project for experimenting with GPU-driven rendering on Android Vulkan. It uses a custom Scriptable Render Pipeline (SRP) to render an arena of animated mechanical agents with interactive lighting and particle effects.

## Getting started

1. Open the repository root in Unity **6000.5.8f1**.
2. Open [VulkanBringUp.unity](Assets/CLAX/Scenes/VulkanBringUp.unity) and enter Play mode. The project defaults to forward rendering.
3. To run the VFX demo, exit Play mode, select [ClaxRenderPipeline.asset](Assets/CLAX/Runtime/Rendering/ClaxRenderPipeline.asset) and set **Stored View** to **Particle Lit**. Enter Play mode again and press **R** in the Game view.

Set **Stored View** back to **Off** to return to the default renderer.

## Arena controls

| Action | Keyboard | Touch |
| --- | --- | --- |
| Trigger warm or cool burst | Q / E | Bottom left / right |
| Replay the six-second sequence | R | Bottom centre |
| Switch camera | Space | Upper half |
| Open scenario controls | F8 | Upper-left corner |

The scenario panel is available in **Particle Lit** in the Editor and Development Builds. Use it to switch between **Quiet** (no effects), **Field** (lighting) and **Burst** (lighting and sparks).

## Android build

Install Android Build Support, Android SDK & NDK Tools and OpenJDK through Unity Hub. In **File > Build Profiles**, switch to Android and use the project's Vulkan, ARM64, IL2CPP and Linear colour settings. Enable **Development Build** for the scenario panel, then select **Build And Run**.

## Source layout

Start with [ClaxRenderPipeline.cs](Assets/CLAX/Runtime/Rendering/ClaxRenderPipeline.cs) for camera rendering and pass order.

| Directory | Contents |
| --- | --- |
| [Runtime/Rendering](Assets/CLAX/Runtime/Rendering) | Render paths, GPU buffers, instancing and arena effects |
| [Shaders](Assets/CLAX/Shaders) | Graphics shaders, compute kernels and shared HLSL |
| [Editor](Assets/CLAX/Editor) | Mesh generation and animation baking |
| [Runtime/Diagnostics](Assets/CLAX/Runtime/Diagnostics) | Scenario controls and profiling tools |
