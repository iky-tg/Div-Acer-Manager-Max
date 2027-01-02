# Frame rate layer

A small Vulkan layer that limits the frame rate of games. Copied from
[Battery FPS Limiter](https://github.com/iky-tg/battery-fps-limiter), under the MIT license in this folder.

`build.sh` compiles it for 64-bit and 32-bit games into `DivAcerManagerMax/Assets/FpsLayer/`, which DAMX embeds.
It needs gcc, gcc-multilib and libvulkan-dev. Without these files DAMX still builds, without the frame rate limit.

DAMX and Battery FPS Limiter share the same files and settings in the home folder, so a game is only limited once.
When the layer changes, raise `LayerVersion` in `DivAcerManagerMax/FpsLimiter.cs` and `LAYER_VERSION` in Battery FPS Limiter.
