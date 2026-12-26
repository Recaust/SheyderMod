using System;
using Vintagestory.API.Client;

namespace SheyderMod.Core;

public readonly record struct RenderStep(EnumRenderStage Stage, double Order, Action<float, RenderScope> Render);
