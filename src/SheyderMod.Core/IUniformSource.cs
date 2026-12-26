using System;
using Vintagestory.API.Client;

namespace SheyderMod.Core;

public interface IUniformSource
{
	EnumShaderProgram[] Targets { get; }

	string[] ProgramNames => Array.Empty<string>();

	void PrepareFrame(float dt, Provider frame, float envelope)
	{
	}

	void PrepareAfterShadows(Provider frame)
	{
	}

	void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame);

	void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope);
}
