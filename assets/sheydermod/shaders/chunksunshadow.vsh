#version 330 core
// code will change the version to 430 if USESSBO > 0
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: sun/moon shadow caster for the CUTOUT passes (leaves, grass, plants, fences): passes the
// texture coordinate on for the alpha test. The file name must start with "chunk" (SSBO version raise).
#define SS_WITH_UV 1
#include sunshadowcaster.vsh
