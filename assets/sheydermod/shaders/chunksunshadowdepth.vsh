#version 330 core
// code will change the version to 430 if USESSBO > 0
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: sun/moon shadow caster for the SOLID passes (opaque + top soil), depth only. The file name
// must start with "chunk" (SSBO version raise).
#include sunshadowcaster.vsh
