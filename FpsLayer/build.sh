#!/bin/sh
# Needs: gcc, gcc-multilib, libvulkan-dev
set -e
cd "$(dirname "$0")"
out=../DivAcerManagerMax/Assets/FpsLayer
mkdir -p "$out"
for m in 64 32; do
    gcc -m$m -O2 -Wall -Wextra -fPIC -shared -fvisibility=hidden -s -Wl,-z,nodelete \
        -o "$out/battery-fps-limiter-$m.so" layer.c -lpthread
done
