using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Features.DynamicShadows.Casting;
using SheyderMod.Features.DynamicShadows.Scheduling;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Shading;

internal sealed class LightTable : IDisposable
{
	private static readonly string[] FaceSamplers = new string[3] { "dl_faces0", "dl_faces1", "dl_faces2" };

	private const int TierMask = 3;

	private const int FlagFoliage = 4;

	private const int FlagFakeSway = 8;

	private const int FlagEntities = 16;

	private const int FlagFade = 32;

	private const int FlagOwn = 64;

	internal const int MaxPacked = 384;

	internal const int FloatsPerLight = 8;

	private const int FadeTexelBase = 768;

	private const int FadeFloats = 4;

	private const string LightDataSampler = "dl_lightData";

	private readonly float[] _table = new float[3072];

	private readonly float[] _uploaded = new float[3072];

	private int _uploadedCount = -1;

	private readonly float[] _fade = new float[1536];

	private int _fading;

	private int _tableBuf;

	private int _tableTex;

	private readonly int[] _packedSlot = new int[384];

	private float _boundsX;

	private float _boundsY;

	private float _boundsZ;

	private float _boundsRadiusSq;

	internal int Count { get; private set; }

	internal float[] Table => _table;

	internal void Clear()
	{
		Count = 0;
	}

	internal void Pack(ShadowSlots slots, ShadowLight[] lights, int lightCount, Vec3d camPos, CubeTextures targets)
	{
		Count = 0;
		_fading = 0;
		double num = double.MaxValue;
		double num2 = double.MaxValue;
		double num3 = double.MaxValue;
		double num4 = double.MinValue;
		double num5 = double.MinValue;
		double num6 = double.MinValue;
		for (int i = 0; i < lightCount; i++)
		{
			int num7 = slots.LightSlot[i];
			if (num7 < 0 || !slots.Ready(num7) || !slots.IsVisible(i))
			{
				continue;
			}
			if (Count >= 384)
			{
				break;
			}
			ref Slot reference = ref slots[num7];
			int num8 = 8 * Count;
			_table[num8] = (float)(reference.X - camPos.X);
			_table[num8 + 1] = (float)(reference.Y - camPos.Y);
			_table[num8 + 2] = (float)(reference.Z - camPos.Z);
			_table[num8 + 3] = reference.Range * reference.Range;
			_table[num8 + 4] = reference.Range;
			_table[num8 + 5] = (reference.Placed ? (0f - reference.Bright) : reference.Bright);
			int num9 = slots.TierOf(num7);
			_table[num8 + 6] = slots.LocalLayer(num7) * targets.LayersPerSlot(num9);
			int num10 = num9;
			if (targets.HasFoliageLayers(num9) && !slots.FoliageStoreEmpty(num7))
			{
				num10 |= 4;
			}
			if (!slots.IsFluid(i))
			{
				num10 |= 8;
			}
			if (targets.HasEntityLayers(num9) && reference.HasEntities)
			{
				num10 |= 0x10;
			}
			if (lights[i].IsOwn)
			{
				num10 |= 0x40;
			}
			int num11 = slots.FadeSourceOf(num7, out var weight);
			if (num11 >= 0)
			{
				int num12 = slots.TierOf(num11);
				int num13 = num12;
				if (targets.HasFoliageLayers(num12) && !slots.FoliageStoreEmpty(num11))
				{
					num13 |= 4;
				}
				int num14 = 4 * Count;
				_fade[num14] = slots.LocalLayer(num11) * targets.LayersPerSlot(num12);
				_fade[num14 + 1] = num13;
				_fade[num14 + 2] = weight;
				_fade[num14 + 3] = 0f;
				num10 |= 0x20;
				_fading++;
			}
			_table[num8 + 7] = num10;
			double num15 = reference.Range;
			if (reference.X - num15 < num)
			{
				num = reference.X - num15;
			}
			if (reference.Y - num15 < num2)
			{
				num2 = reference.Y - num15;
			}
			if (reference.Z - num15 < num3)
			{
				num3 = reference.Z - num15;
			}
			if (reference.X + num15 > num4)
			{
				num4 = reference.X + num15;
			}
			if (reference.Y + num15 > num5)
			{
				num5 = reference.Y + num15;
			}
			if (reference.Z + num15 > num6)
			{
				num6 = reference.Z + num15;
			}
			_packedSlot[Count] = num7;
			Count++;
		}
		if (Count == 0)
		{
			return;
		}
		double num16 = (num + num4) * 0.5;
		double num17 = (num2 + num5) * 0.5;
		double num18 = (num3 + num6) * 0.5;
		double num19 = 0.0;
		for (int j = 0; j < Count; j++)
		{
			ref Slot reference2 = ref slots[_packedSlot[j]];
			double num20 = reference2.X - num16;
			double num21 = reference2.Y - num17;
			double num22 = reference2.Z - num18;
			double num23 = Math.Sqrt(num20 * num20 + num21 * num21 + num22 * num22) + (double)reference2.Range;
			if (num23 > num19)
			{
				num19 = num23;
			}
		}
		_boundsX = (float)(num16 - camPos.X);
		_boundsY = (float)(num17 - camPos.Y);
		_boundsZ = (float)(num18 - camPos.Z);
		_boundsRadiusSq = (float)(num19 * num19);
	}

	internal void VerifyPacked(ShadowSlots slots, CubeTextures targets, Vec3d camPos, List<string> problems, int max)
	{
		for (int i = 0; i < Count; i++)
		{
			if (problems.Count >= max)
			{
				break;
			}
			int num = _packedSlot[i];
			if (!slots.Ready(num))
			{
				problems.Add($"packed {i}: slot {num} is not a finished cube");
				continue;
			}
			int num2 = 8 * i;
			int num3 = num2 + 4;
			int num4 = (int)_table[num3 + 2];
			int num5 = (int)_table[num3 + 3];
			int num6 = num5 & 3;
			bool flag = (num5 & 4) != 0;
			bool flag2 = (num5 & 0x10) != 0;
			int num7 = slots.TierOf(num);
			int num8 = targets.LayersPerSlot(num7);
			if (num6 != num7)
			{
				problems.Add($"packed {i}: decodes to tier {num6}, slot {num} is in tier {num7}");
			}
			else if (num4 != slots.LocalLayer(num) * num8)
			{
				problems.Add($"packed {i}: first layer {num4}, slot {num} starts at {slots.LocalLayer(num) * num8}");
			}
			else if (num4 + num8 > targets.SlotCount(num7) * num8)
			{
				problems.Add($"packed {i}: layers {num4}..{num4 + num8 - 1} run past tier {num7}'s array");
			}
			if (flag && !targets.HasFoliageLayers(num7))
			{
				problems.Add($"packed {i}: foliage tap into tier {num7}, which has no foliage store");
			}
			if (flag2 && !targets.HasEntityLayers(num7))
			{
				problems.Add($"packed {i}: entity tap into tier {num7}, which has no entity store");
			}
			if ((num5 & 0x20) != 0)
			{
				int num9 = slots.FadeSourceOf(num, out var _);
				int num10 = 4 * i;
				int num11 = (int)_fade[num10];
				int num12 = (int)_fade[num10 + 1];
				int num13 = num12 & 3;
				float num14 = _fade[num10 + 2];
				if (num9 < 0)
				{
					problems.Add($"packed {i}: flagged fading, but slot {num} fades from nothing");
				}
				else if (num13 != slots.TierOf(num9) || num11 != slots.LocalLayer(num9) * targets.LayersPerSlot(num13))
				{
					problems.Add($"packed {i}: fades from tier {num13} layer {num11}, not slot {num9}'s");
				}
				if ((num12 & 4) != 0 && !targets.HasFoliageLayers(num13))
				{
					problems.Add($"packed {i}: fading foliage tap into tier {num13}, which has no foliage store");
				}
				if (!(num14 >= 0f) || !(num14 < 1f))
				{
					problems.Add($"packed {i}: fade weight {num14} outside [0,1)");
				}
			}
			ref Slot reference = ref slots[num];
			double num15 = reference.X - camPos.X;
			double num16 = reference.Y - camPos.Y;
			double num17 = reference.Z - camPos.Z;
			if (Math.Abs((double)_table[num2] - num15) > 0.01 || Math.Abs((double)_table[num2 + 1] - num16) > 0.01 || Math.Abs((double)_table[num2 + 2] - num17) > 0.01)
			{
				problems.Add($"packed {i}: position is not slot {num}'s");
			}
			if (Math.Abs(_table[num3] - reference.Range) > 0.001f || Math.Abs(_table[num2 + 3] - reference.Range * reference.Range) > 0.01f)
			{
				problems.Add($"packed {i}: reach is not slot {num}'s");
			}
		}
	}

	internal void Upload()
	{
		if (_tableBuf == 0)
		{
			_tableBuf = GL.GenBuffer();
			GL.BindBuffer(BufferTarget.TextureBuffer, _tableBuf);
			GL.BufferData(BufferTarget.TextureBuffer, (_table.Length + _fade.Length) * 4, IntPtr.Zero, BufferUsageHint.StreamDraw);
			_tableTex = GL.GenTexture();
			GL.BindTexture(TextureTarget.TextureBuffer, _tableTex);
			GL.TexBuffer(TextureBufferTarget.TextureBuffer, SizedInternalFormat.Rgba32f, _tableBuf);
			GL.BindTexture(TextureTarget.TextureBuffer, 0);
			GL.BindBuffer(BufferTarget.TextureBuffer, 0);
			_uploadedCount = -1;
		}
		int count = Count;
		if (count == 0)
		{
			return;
		}
		int num = count * 8;
		bool flag = count != _uploadedCount || !((ReadOnlySpan<float>)_table.AsSpan(0, num)).SequenceEqual((ReadOnlySpan<float>)_uploaded.AsSpan(0, num));
		if (flag || _fading != 0)
		{
			GL.BindBuffer(BufferTarget.TextureBuffer, _tableBuf);
			if (flag)
			{
				GL.BufferSubData(BufferTarget.TextureBuffer, IntPtr.Zero, num * 4, _table);
				Array.Copy(_table, _uploaded, num);
				_uploadedCount = count;
			}
			if (_fading > 0)
			{
				GL.BufferSubData(BufferTarget.TextureBuffer, 12288, count * 4 * 4, _fade);
			}
			GL.BindBuffer(BufferTarget.TextureBuffer, 0);
		}
	}

	internal int Push(ShaderProgram s, CubeTextures targets, DynamicShadowsConfig cfg, ShadowStrength strength, float extra, int minUnit)
	{
		int num = Math.Max(s.textureLocations.Count, minUnit);
		for (int i = 0; i < 3; i++)
		{
			BindSampler(s, FaceSamplers[i], num + i, TextureTarget.Texture2DArray, targets.ArrayTexture(i));
		}
		BindSampler(s, "dl_lightData", num + 3, TextureTarget.TextureBuffer, _tableTex);
		int result = num + 3 + 1;
		if (Count <= 0 || !targets.Allocated || _tableTex == 0)
		{
			s.Uniform("dl_count", 0);
			return result;
		}
		s.Uniform("dl_bounds", _boundsX, _boundsY, _boundsZ, _boundsRadiusSq);
		s.Uniform("dl_extra", extra);
		s.Uniform("dl_strength", strength.Dynamic);
		s.Uniform("dl_strengthPlaced", strength.Placed);
		s.Uniform("dl_texelScale0", 2f / (float)Math.Max(1, targets.FaceSize(0)));
		s.Uniform("dl_texelScale1", 2f / (float)Math.Max(1, targets.FaceSize(1)));
		s.Uniform("dl_texelScale2", 2f / (float)Math.Max(1, targets.FaceSize(2)));
		s.Uniform("dl_nearPlaced", (float)CubeGeometry.NearPlaneFor(placed: true));
		s.Uniform("dl_nearCarried", (float)CubeGeometry.NearPlaneFor(placed: false));
		s.Uniform("dl_foliageShadows", cfg.GrassShadows ? 1f : 0f);
		s.Uniform("dl_fadeBase", 768);
		s.Uniform("dl_count", Count);
		return result;
	}

	internal static void BindSampler(ShaderProgram s, string name, int unit, TextureTarget target, int texture)
	{
		if (!s.uniformLocations.TryGetValue(name, out var value))
		{
			value = GL.GetUniformLocation(s.ProgramId, name);
			s.uniformLocations[name] = value;
		}
		GL.Uniform1(value, unit);
		GL.ActiveTexture((TextureUnit)(33984 + unit));
		GL.BindTexture(target, texture);
	}

	public void Dispose()
	{
		if (_tableTex != 0)
		{
			GL.DeleteTexture(_tableTex);
			_tableTex = 0;
		}
		if (_tableBuf != 0)
		{
			GL.DeleteBuffer(_tableBuf);
			_tableBuf = 0;
		}
		_uploadedCount = -1;
	}
}
