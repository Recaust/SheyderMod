// SheyderMod: SubSurface backlight (vertex stage). Classifies each vertex's wind mode
// into the tl_isWind code (leaves / grass / none) that the fragment backlight reads.

out float tl_isWind;

void tl_computeWind(int windMode) {
#if SHADOWQUALITY > 0
    tl_isWind = (windMode == WindModeWeakLowAlphaTest) ? 0.5
               : (windMode > 0)                        ? 1.0
               :                                         0.0;
#endif
}
