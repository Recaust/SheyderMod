using System;

namespace SheyderMod.Core;

public readonly record struct PostStep(PostSlot Slot, int Order, Action<RenderScope> Execute);
