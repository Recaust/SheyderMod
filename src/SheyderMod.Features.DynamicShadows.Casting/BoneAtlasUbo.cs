using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;

namespace SheyderMod.Features.DynamicShadows.Casting;

internal sealed class BoneAtlasUbo : UBORef
{
	internal const int BindingPoint = 12;

	private readonly int _blockSize;

	private readonly int _stride;

	private int _capacity;

	private int _used;

	private readonly Dictionary<object, int> _rangeOf = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);

	internal int Uploads { get; private set; }

	internal BoneAtlasUbo(int programId, string blockName, int fallbackBlockSize)
	{
		int uniformBlockIndex = GL.GetUniformBlockIndex(programId, blockName);
		int num = fallbackBlockSize;
		if (uniformBlockIndex >= 0)
		{
			GL.GetActiveUniformBlock(programId, uniformBlockIndex, ActiveUniformBlockParameter.UniformBlockDataSize, out var @params);
			if (@params > 0)
			{
				num = @params;
			}
			GL.UniformBlockBinding(programId, uniformBlockIndex, 12);
		}
		int num2 = Math.Max(1, GL.GetInteger(GetPName.UniformBufferOffsetAlignment));
		_blockSize = num;
		_stride = (num + num2 - 1) / num2 * num2;
		Size = num;
		Handle = GL.GenBuffer();
		BeginFrame(16);
	}

	internal void BeginFrame(int expectedCasters)
	{
		_rangeOf.Clear();
		_used = 0;
		Uploads = 0;
		int num = Math.Max(expectedCasters, 1) + 1;
		if (num > _capacity)
		{
			_capacity = Math.Max(num, _capacity * 2);
		}
		GL.BindBuffer(BufferTarget.UniformBuffer, Handle);
		GL.BufferData(BufferTarget.UniformBuffer, _capacity * _stride, IntPtr.Zero, BufferUsageHint.StreamDraw);
		GL.BindBuffer(BufferTarget.UniformBuffer, 0);
	}

	public override void Update(object data, int offset, int size)
	{
		size = Math.Min(size, _blockSize - offset);
		if (size <= 0)
		{
			return;
		}
		if (!_rangeOf.TryGetValue(data, out var value))
		{
			int num = _capacity - 1;
			if (_used < num)
			{
				value = _used++;
				_rangeOf[data] = value;
			}
			else
			{
				value = num;
			}
			Upload(data, value * _stride + offset, size);
		}
		GL.BindBufferRange(BufferRangeTarget.UniformBuffer, 12, Handle, value * _stride, _blockSize);
	}

	private void Upload(object data, int byteOffset, int size)
	{
		Uploads++;
		GL.BindBuffer(BufferTarget.UniformBuffer, Handle);
		if (data is float[] data2)
		{
			GL.BufferSubData(BufferTarget.UniformBuffer, byteOffset, size, data2);
		}
		else
		{
			GCHandle gCHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
			try
			{
				GL.BufferSubData(BufferTarget.UniformBuffer, byteOffset, size, gCHandle.AddrOfPinnedObject());
			}
			finally
			{
				gCHandle.Free();
			}
		}
		GL.BindBuffer(BufferTarget.UniformBuffer, 0);
	}

	public override void Update<T>(T data)
	{
		Update(data, 0, Size);
	}

	public override void Update<T>(T data, int offset, int size)
	{
		Update((object)data, offset, size);
	}

	public override void Bind()
	{
		GL.BindBufferBase(BufferRangeTarget.UniformBuffer, 12, Handle);
	}

	public override void Unbind()
	{
		GL.BindBuffer(BufferTarget.UniformBuffer, 0);
	}

	public override void Dispose()
	{
		if (!Disposed)
		{
			base.Dispose();
			if (Handle != 0)
			{
				GL.DeleteBuffer(Handle);
				Handle = 0;
			}
		}
	}
}
