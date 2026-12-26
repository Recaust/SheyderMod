using System;

namespace SheyderMod.Core;

[AttributeUsage(AttributeTargets.Class)]
internal sealed class EngineBindingAttribute : Attribute
{
	internal ModFeature Feature { get; }

	internal EngineBindingAttribute(ModFeature feature)
	{
		Feature = feature;
	}
}
