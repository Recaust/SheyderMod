#version 330 core
// code will change the version to 430 if USESSBO > 0
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: the colored glass pass (ColoredGlassMap): the transparent render pass drawn into a shadow level's region
// of the colour map. The casters' vertex stage, with the texture coordinate (the colour comes from the texture) and only
// the faces with a glass texture (SS_GLASS_ONLY, see sunshadowcaster.vsh). ss_frontPush is never set, so it stays 0:
// glass is drawn where it is. The file name must start with "chunk" (SSBO version raise).
#define SS_WITH_UV 1
#define SS_GLASS_ONLY 1
// Must match chunksunshadowtint.fsh and GlassTextureRects.MaxRects.
#define SS_MAX_GLASS_RECTS 96
#include sunshadowcaster.vsh
