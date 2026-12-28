#!/bin/sh
# Builds d3d9.dll, the 32-bit one the launcher puts beside the game. Needs gcc-mingw-w64-i686. The same source gives the same file.
set -e
cd "$(dirname "$0")"
i686-w64-mingw32-windres d3d9.rc -O coff -o d3d9.res.o
i686-w64-mingw32-gcc -Os -Wall -Wextra -Wno-cast-function-type -shared -nostdlib -e _DllMain@12 -s \
    -Wl,--enable-stdcall-fixup,--no-insert-timestamp,--dynamicbase,--nxcompat -o d3d9.dll d3d9.c effects.c d3d9.res.o d3d9.def -lkernel32
rm d3d9.res.o
