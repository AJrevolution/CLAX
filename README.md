# CLAX — Adaptive Mobile GPU Rendering Showcase

An Android Vulkan graphics-engineering portfolio project targeting Google Pixel 4.


## Build prerequisites

- Unity 6000.5.6f1 with Android Build Support, Android SDK & NDK Tools and OpenJDK.
- A Windows development PC and a physical Android ARM64 device supporting Vulkan.
- Unity-managed Android tools; exact installed versions in ProjectState.md.

## Build and run

1. Open the repository root using the pinned Unity version.
2. In File > Build Profiles, activate Android and verify the build configuration
   against ProjectState.md and the Packet 1A implementation guide.
3. Use `Assets/CLAX/Scenes/VulkanBringUp.unity` as the enabled startup scene.
4. Build an ARM64 IL2CPP, Linear, Vulkan-only development APK into `Builds/Android/`.
5. Install on the Pixel 4 and verify visible rendering and `[CLAX][Startup]` logs.


## Repository layout

- `Assets/CLAX/`: project-owned scenes and runtime source.
- `Packages/`, `ProjectSettings/`: Unity dependencies and configuration.
- `Docs/`: specification, packets, implementations and actual project state.
- `Builds/`, `Evidence/`: local generated outputs, excluded from Git.

No external art assets or third-party runtime packages have been intentionally
added for Packet 1A; Unity template dependencies are recorded in Packages/.