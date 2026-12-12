# CLAX — Adaptive Mobile GPU Rendering Showcase

An Android Vulkan graphics-engineering portfolio project targeting Google Pixel 4.

## Build and run

- Unity 6000.5.6f1 with Android Build Support, Android SDK & NDK Tools and OpenJDK.
- Open the repository root. In File > Build Profiles, activate Android.
- Use `Assets/CLAX/Scenes/VulkanBringUp.unity` as the enabled startup scene.
- Build a Vulkan-only, ARM64 IL2CPP, Linear development APK (minimum API 26,
  target API 36) into `Builds/Android/` and install on the Pixel 4.
- Check `[CLAX][Startup]` and `[CLAX][SRP]` in the Unity player log.

## Current renderer

Manual CLAX Scriptable Render Pipeline (clear/present only). The pipeline asset
is `Assets/CLAX/Runtime/Rendering/ClaxRenderPipeline.asset`, assigned in Graphics
settings. The expected output is the camera's solid background colour; scene
geometry is intentionally not drawn yet. No Render Graph, URP or HDRP.

## Repository layout

- `Assets/CLAX/`: project-owned scenes, runtime source and rendering assets.
- `Packages/`, `ProjectSettings/`: Unity dependencies and configuration.
- `Builds/`, `Evidence/`: local generated outputs, excluded from Git.