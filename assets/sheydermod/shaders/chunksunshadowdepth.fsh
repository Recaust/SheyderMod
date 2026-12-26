#version 330 core

// SheyderMod: sun/moon shadow caster for the SOLID passes, depth only. Empty on purpose: no texture fetch and
// no discard, so the GPU keeps its early depth test and the fragment stage costs nothing. The engine's own
// caster alpha-tests every pass, stone included.

void main()
{
}
