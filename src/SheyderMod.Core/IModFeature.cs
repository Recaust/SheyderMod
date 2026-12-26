using System;
using SheyderMod.Gui;

namespace SheyderMod.Core;

public interface IModFeature : IDisposable
{
	string Id { get; }

	GuiInterface? Page { get; }

	bool IsEnabled(ConfigLoader c);

	void Register(ModContext ctx);

	void OnConfigChanged(ConfigLoader c)
	{
	}
}
