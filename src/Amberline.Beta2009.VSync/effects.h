/* See effects.c. */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>

void smooth_effects(BOOL (*is_readable)(const void *, SIZE_T));
void quiet_corner(BOOL (*is_readable)(const void *, SIZE_T));
