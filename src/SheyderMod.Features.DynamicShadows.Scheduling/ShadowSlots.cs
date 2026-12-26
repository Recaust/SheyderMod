using System;
using System.Collections.Generic;
using SheyderMod.Features.DynamicShadows.Casting;

namespace SheyderMod.Features.DynamicShadows.Scheduling;

internal sealed class ShadowSlots
{
	internal const int UnconfirmedRedrawFrames = 12;

	private const double MatchDistSq = 1.0;

	private const double SamePointSq = 1E-06;

	private readonly Slot[] _slots = new Slot[384];

	private int _frame;

	private readonly bool[] _visible = new bool[384];

	private readonly bool[] _fluid = new bool[384];

	private readonly int[] _lightTier = new int[384];

	private readonly int[] _renderSlot = new int[384];

	private readonly bool[] _switched = new bool[384];

	private readonly int[] _tierStart = new int[4];

	private readonly byte[] _slotTier = new byte[384];

	private readonly Dictionary<long, int> _placedHead = new Dictionary<long, int>();

	private int _carriedHead = -1;

	private readonly int[] _nextCube = new int[384];

	private readonly List<int>[] _freeByTier = NewLists<int>();

	private readonly List<long>[] _staleByTier = NewLists<long>();

	private readonly List<long>[] _offScreenByTier = NewLists<long>();

	private readonly int[] _freeCursor = new int[3];

	private readonly int[] _staleCursor = new int[3];

	private readonly int[] _offScreenCursor = new int[3];

	private bool _candidatesBuilt;

	private const int WindQueryGiveUpFrames = 120;

	private const double RefreshMoveDist = 0.003;

	private const double RefreshMoveDistSq = 9E-06;

	private const int FarTier = 2;

	private const int DistantDirtyBurst = 2;

	private readonly double[] _score = new double[384];

	private readonly int[] _renderList = new int[384];

	private readonly byte[] _reason = new byte[384];

	private const byte ReasonFresh = 1;

	private const byte ReasonMove = 2;

	private const byte ReasonDirty = 3;

	private int _dirtyInterval = 1;

	internal int RdFresh;

	internal int RdFluid;

	internal int RdMove;

	internal int RdDirty;

	internal int[] LightSlot { get; } = new int[384];

	internal int Capacity { get; private set; }

	internal ref Slot this[int slot] => ref _slots[slot];

	internal int[] RenderList => _renderList;

	internal int RenderSlot(int lightIndex)
	{
		return _renderSlot[lightIndex];
	}

	internal int TierOf(int slot)
	{
		return _slotTier[slot];
	}

	internal int LocalLayer(int slot)
	{
		return slot - _tierStart[_slotTier[slot]];
	}

	internal bool Ready(int slot)
	{
		return _slots[slot].Ready;
	}

	internal void SetVisible(int lightIndex, bool visible)
	{
		_visible[lightIndex] = visible;
	}

	internal void SetFluid(int lightIndex, bool fluid)
	{
		_fluid[lightIndex] = fluid;
	}

	internal bool IsVisible(int lightIndex)
	{
		return _visible[lightIndex];
	}

	internal bool IsFluid(int lightIndex)
	{
		return _fluid[lightIndex];
	}

	internal void SetTier(int lightIndex, int tier)
	{
		_lightTier[lightIndex] = tier;
	}

	internal void Reset(int[] tierSlots)
	{
		_tierStart[0] = 0;
		for (int i = 0; i < 3; i++)
		{
			_tierStart[i + 1] = _tierStart[i] + tierSlots[i];
		}
		Capacity = _tierStart[3];
		int j = 0;
		for (int k = 0; k < _slotTier.Length; k++)
		{
			for (; j < 2 && k >= _tierStart[j + 1]; j++)
			{
			}
			_slotTier[k] = (byte)j;
		}
		Array.Clear(_slots);
	}

	internal void Advance()
	{
		for (int i = 0; i < Capacity; i++)
		{
			if (_slots[i].FacesDone > 0 && _slots[i].Age < int.MaxValue)
			{
				_slots[i].Age++;
			}
		}
	}

	private static List<T>[] NewLists<T>()
	{
		List<T>[] array = new List<T>[3];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = new List<T>();
		}
		return array;
	}

	private static long BlockKey(double x, double y, double z)
	{
		return CellKey.Pack((int)Math.Floor(x), (int)Math.Floor(y), (int)Math.Floor(z));
	}

	internal void BeginAssign(int count)
	{
		for (int i = 0; i < Capacity; i++)
		{
			_slots[i].Owner = -1;
		}
		for (int j = 0; j < count; j++)
		{
			LightSlot[j] = -1;
			_renderSlot[j] = -1;
		}
		_placedHead.Clear();
		_carriedHead = -1;
		for (int num = Capacity - 1; num >= 0; num--)
		{
			ref Slot reference = ref _slots[num];
			if (reference.FacesDone != 0)
			{
				if (reference.Placed)
				{
					long key = BlockKey(reference.X, reference.Y, reference.Z);
					_nextCube[num] = (_placedHead.TryGetValue(key, out var value) ? value : (-1));
					_placedHead[key] = num;
				}
				else
				{
					_nextCube[num] = _carriedHead;
					_carriedHead = num;
				}
			}
		}
		_candidatesBuilt = false;
	}

	private int FirstCube(in ShadowLight light)
	{
		if (!light.Placed)
		{
			return _carriedHead;
		}
		if (!_placedHead.TryGetValue(BlockKey(light.WorldX, light.WorldY, light.WorldZ), out var value))
		{
			return -1;
		}
		return value;
	}

	internal int CurrentTier(in ShadowLight light)
	{
		int num = -1;
		int num2 = -1;
		for (int num3 = FirstCube(in light); num3 >= 0; num3 = _nextCube[num3])
		{
			if (_slots[num3].SampledFrame > num2 && IsCubeOf(num3, in light, out var _))
			{
				num = num3;
				num2 = _slots[num3].SampledFrame;
			}
		}
		if (num >= 0)
		{
			return _slotTier[num];
		}
		return -1;
	}

	internal void Assign(ShadowLight[] lights, int count, float fadeStep)
	{
		for (int i = 0; i < count; i++)
		{
			int num = _lightTier[i];
			if (num >= 0)
			{
				int num2 = Match(in lights[i], _tierStart[num], _tierStart[num + 1]);
				if (num2 >= 0)
				{
					SampleFrom(num2, i, lights[i].Bright);
				}
			}
		}
		for (int j = 0; j < count; j++)
		{
			if (LightSlot[j] < 0 && _visible[j] && _lightTier[j] >= 0)
			{
				int num3 = SampledLastFrame(in lights[j], -1);
				if (num3 < 0 || _slots[num3].Owner >= 0)
				{
					num3 = Match(in lights[j], 0, Capacity);
				}
				if (num3 >= 0)
				{
					SampleFrom(num3, j, lights[j].Bright);
				}
			}
		}
		for (int k = 0; k < count; k++)
		{
			if (LightSlot[k] >= 0)
			{
				TrackFade(LightSlot[k], k, in lights[k], fadeStep);
			}
		}
		for (int l = 0; l < count; l++)
		{
			int num4 = LightSlot[l];
			int num5 = _lightTier[l];
			if (!_visible[l] || num5 < 0)
			{
				_renderSlot[l] = num4;
			}
			else if (num4 < 0)
			{
				int num6 = TakeFreeOrStale(num5, 3);
				if (num6 >= 0)
				{
					_slots[num6].Owner = l;
					LightSlot[l] = num6;
					_renderSlot[l] = num6;
				}
			}
			else if (_slotTier[num4] == num5)
			{
				_renderSlot[l] = num4;
			}
			else
			{
				int num7 = TakeFreeOrStale(num5, num5 + 1);
				if (num7 >= 0)
				{
					_slots[num7].Owner = l;
					_renderSlot[l] = num7;
				}
				else
				{
					_renderSlot[l] = num4;
				}
			}
		}
	}

	private void SampleFrom(int slot, int light, float bright)
	{
		_switched[light] = _slots[slot].SampledFrame != _frame;
		_slots[slot].Owner = light;
		_slots[slot].SampledFrame = _frame + 1;
		LightSlot[light] = slot;
		_slots[slot].Bright = bright;
	}

	private void TrackFade(int s, int light, in ShadowLight l, float fadeStep)
	{
		ref Slot reference = ref _slots[s];
		if (_switched[light])
		{
			reference.FadeSource = 0;
			int num = SampledLastFrame(in l, s);
			if (num >= 0 && SameOrigin(in _slots[num], in reference))
			{
				ref Slot reference2 = ref _slots[num];
				reference.FadeIn = ((reference2.FadeSource == s + 1) ? (1f - reference2.FadeIn) : 0f);
				reference.FadeSource = num + 1;
				reference2.FadeSource = 0;
			}
		}
		if (reference.FadeSource == 0)
		{
			return;
		}
		int num2 = reference.FadeSource - 1;
		ref Slot reference3 = ref _slots[num2];
		if (num2 == s || reference3.Owner >= 0 || !reference3.Ready || !SameOrigin(in reference3, in reference))
		{
			reference.FadeSource = 0;
			return;
		}
		reference.FadeIn += fadeStep;
		if (reference.FadeIn >= 1f)
		{
			reference.FadeSource = 0;
		}
		else
		{
			reference3.Owner = light;
		}
	}

	private int SampledLastFrame(in ShadowLight light, int except)
	{
		for (int num = FirstCube(in light); num >= 0; num = _nextCube[num])
		{
			if (num != except && _slots[num].SampledFrame == _frame && IsCubeOf(num, in light, out var _))
			{
				return num;
			}
		}
		return -1;
	}

	private static bool SameOrigin(in Slot a, in Slot b)
	{
		if (a.Placed != b.Placed || Math.Abs(a.Range - b.Range) > 0.001f * Math.Max(1f, b.Range))
		{
			return false;
		}
		double num = a.X - b.X;
		double num2 = a.Y - b.Y;
		double num3 = a.Z - b.Z;
		return num * num + num2 * num2 + num3 * num3 < 1E-06;
	}

	internal int FadeSourceOf(int s, out float weight)
	{
		ref Slot reference = ref _slots[s];
		weight = 1f;
		if (reference.FadeSource == 0)
		{
			return -1;
		}
		int num = reference.FadeSource - 1;
		if (!_slots[num].Ready || !SameOrigin(in _slots[num], in reference))
		{
			return -1;
		}
		float num2 = Math.Clamp(reference.FadeIn, 0f, 1f);
		weight = num2 * num2 * (3f - 2f * num2);
		if (!(weight < 1f))
		{
			return -1;
		}
		return num;
	}

	private static bool SameLight(in Slot slot, in ShadowLight light, out double distSq)
	{
		distSq = double.MaxValue;
		if (slot.Placed != light.Placed)
		{
			return false;
		}
		if (Math.Abs(slot.Range - light.Range) > 0.05f * light.Range)
		{
			return false;
		}
		distSq = slot.DriftSq(in light);
		return distSq < 1.0;
	}

	private bool IsCubeOf(int s, in ShadowLight light, out double distSq)
	{
		ref Slot reference = ref _slots[s];
		if (reference.FacesDone == 0)
		{
			distSq = double.MaxValue;
			return false;
		}
		return SameLight(in reference, in light, out distSq);
	}

	private int Match(in ShadowLight light, int lo, int hi)
	{
		int result = -1;
		double num = 1.0;
		for (int num2 = FirstCube(in light); num2 >= 0; num2 = _nextCube[num2])
		{
			if (num2 >= lo && num2 < hi && _slots[num2].Owner < 0 && IsCubeOf(num2, in light, out var distSq) && !(distSq >= num))
			{
				num = distSq;
				result = num2;
			}
		}
		return result;
	}

	private int TakeFreeOrStale(int firstTier, int endTier)
	{
		if (!_candidatesBuilt)
		{
			BuildCandidates();
		}
		for (int i = firstTier; i < endTier; i++)
		{
			List<int> list = _freeByTier[i];
			if (_freeCursor[i] < list.Count)
			{
				return list[_freeCursor[i]++];
			}
			List<long> list2 = _staleByTier[i];
			if (_staleCursor[i] < list2.Count)
			{
				int num = (int)(list2[_staleCursor[i]++] & 0xFFFFFFFFu);
				_slots[num].FacesDone = 0;
				return num;
			}
			List<long> list3 = _offScreenByTier[i];
			while (_offScreenCursor[i] < list3.Count)
			{
				int num2 = (int)(list3[_offScreenCursor[i]++] & 0xFFFFFFFFu);
				int owner = _slots[num2].Owner;
				if (owner >= 0 && !_visible[owner])
				{
					ReleaseOffScreen(num2, owner);
					return num2;
				}
			}
		}
		return -1;
	}

	private void ReleaseOffScreen(int s, int owner)
	{
		if (LightSlot[owner] == s)
		{
			LightSlot[owner] = -1;
			if (_renderSlot[owner] == s)
			{
				_renderSlot[owner] = -1;
			}
		}
		else
		{
			int num = LightSlot[owner];
			if (num >= 0 && _slots[num].FadeSource == s + 1)
			{
				_slots[num].FadeSource = 0;
			}
		}
		_slots[s].Owner = -1;
		_slots[s].FacesDone = 0;
	}

	private void BuildCandidates()
	{
		for (int i = 0; i < 3; i++)
		{
			List<int> list = _freeByTier[i];
			List<long> list2 = _staleByTier[i];
			List<long> list3 = _offScreenByTier[i];
			list.Clear();
			list2.Clear();
			list3.Clear();
			_freeCursor[i] = 0;
			_staleCursor[i] = 0;
			_offScreenCursor[i] = 0;
			for (int j = _tierStart[i]; j < _tierStart[i + 1]; j++)
			{
				ref Slot reference = ref _slots[j];
				if (reference.Owner >= 0)
				{
					if (!_visible[reference.Owner])
					{
						list3.Add(((long)(int.MaxValue - reference.Owner) << 32) | (uint)j);
					}
				}
				else if (reference.FacesDone == 0)
				{
					list.Add(j);
				}
				else
				{
					list2.Add(((long)(int.MaxValue - reference.Age) << 32) | (uint)j);
				}
			}
			list2.Sort();
			list3.Sort();
		}
		_candidatesBuilt = true;
	}

	internal void WindQueryIssued(int s)
	{
		_slots[s].Wind = WindState.Pending;
		_slots[s].WindQueryFrame = _frame;
	}

	internal bool WindQueryDue(int s)
	{
		if (_slots[s].Wind == WindState.Pending)
		{
			return _frame - _slots[s].WindQueryFrame >= 2;
		}
		return false;
	}

	internal void AbandonStaleWindQuery(int s)
	{
		if (_frame - _slots[s].WindQueryFrame >= 120)
		{
			_slots[s].Wind = WindState.Unknown;
		}
	}

	internal void SetWind(int s, bool present)
	{
		_slots[s].Wind = (present ? WindState.Present : WindState.None);
	}

	internal bool WindNone(int s)
	{
		return _slots[s].Wind == WindState.None;
	}

	internal bool FoliageStoreEmpty(int s)
	{
		if (_slots[s].Foliage)
		{
			return _slots[s].Wind == WindState.None;
		}
		return true;
	}

	internal void CountWind(out int none, out int present, out int pending)
	{
		none = (present = (pending = 0));
		for (int i = 0; i < Capacity; i++)
		{
			ref Slot reference = ref _slots[i];
			if (reference.Ready && reference.Foliage)
			{
				switch (reference.Wind)
				{
				case WindState.None:
					none++;
					break;
				case WindState.Present:
					present++;
					break;
				default:
					pending++;
					break;
				}
			}
		}
	}

	internal bool EntityLayersFresh(int s, int maxAgeFrames)
	{
		ref Slot reference = ref _slots[s];
		if (_frame - reference.EntityFrame <= maxAgeFrames)
		{
			return reference.EntityLayersMatchCube;
		}
		return false;
	}

	internal bool EntityRefreshDue(int s, int interval)
	{
		if (interval > 1 && EntityLayersFresh(s, interval - 1))
		{
			return (_frame + s + 1) % interval == 0;
		}
		return true;
	}

	internal void EntityLayersDrawn(int s, bool any, int faces, bool isStatic, ulong signature)
	{
		ref Slot reference = ref _slots[s];
		reference.HasEntities = any;
		reference.EntityFaces = faces;
		reference.EntityFrame = _frame;
		reference.EntityX = reference.X;
		reference.EntityY = reference.Y;
		reference.EntityZ = reference.Z;
		reference.EntityStatic = isStatic;
		reference.EntitySignature = signature;
	}

	internal bool EntityStaticValid(int s, ulong signature)
	{
		ref Slot reference = ref _slots[s];
		if (reference.EntityStatic && reference.EntitySignature == signature)
		{
			return reference.EntityLayersMatchCube;
		}
		return false;
	}

	internal void EntityStaticKept(int s)
	{
		ref Slot reference = ref _slots[s];
		reference.EntityFrame = _frame;
		reference.HasEntities = true;
	}

	internal bool EntityFacesMissing(int s, int neededFaces)
	{
		return (neededFaces & ~_slots[s].EntityFaces) != 0;
	}

	internal void HideAllEntityLayers()
	{
		for (int i = 0; i < Capacity; i++)
		{
			_slots[i].HasEntities = false;
		}
	}

	internal void HideStaleEntityLayers(int maxAgeFrames)
	{
		for (int i = 0; i < Capacity; i++)
		{
			if (!EntityLayersFresh(i, maxAgeFrames))
			{
				_slots[i].HasEntities = false;
			}
		}
	}

	internal int ChooseRefreshes(ShadowLight[] lights, int count, int budget, int fluidInterval, int worldCap, int distantDirtyInterval, int farFreshPerFrame)
	{
		budget = Math.Clamp(budget, 1, Math.Max(1, Capacity));
		fluidInterval = Math.Max(1, fluidInterval);
		worldCap = Math.Max(1, worldCap);
		_dirtyInterval = Math.Max(1, distantDirtyInterval);
		farFreshPerFrame = Math.Max(1, farFreshPerFrame);
		_frame++;
		int result = 0;
		int num = 0;
		int num2 = 0;
		RdFresh = (RdFluid = (RdMove = (RdDirty = 0)));
		for (int i = 0; i < count; i++)
		{
			_score[i] = -1.0;
			_reason[i] = 0;
			int num3 = _renderSlot[i];
			if (num3 < 0 || !_visible[i])
			{
				continue;
			}
			ref Slot reference = ref _slots[num3];
			if (!reference.Ready)
			{
				_score[i] = double.MaxValue;
				_reason[i] = 1;
				continue;
			}
			ref ShadowLight reference2 = ref lights[i];
			double num4 = reference.DriftSq(in reference2);
			bool flag = reference2.IsMovable && num4 > 9E-06;
			if (_fluid[i] && reference.Foliage && reference.Wind != WindState.None)
			{
				if (reference.DirtyFrames > 0 && !flag)
				{
					if (num < worldCap)
					{
						num++;
						_renderList[result++] = i;
						RdFluid++;
					}
				}
				else if (flag || fluidInterval <= 1 || (_frame + num3) % fluidInterval == 0)
				{
					_renderList[result++] = i;
					RdFluid++;
				}
			}
			else if ((reference.DirtyFrames > 0 || flag) && (flag || _slotTier[num3] <= 0 || reference.DirtyWindowStart <= 0 || _frame + 1 - reference.DirtyWindowStart >= _dirtyInterval || reference.DirtyWindowDraws < 2))
			{
				_score[i] = Math.Sqrt(num4) * 1000.0 + ((reference.DirtyFrames > 0) ? 500.0 : 0.0) + (double)Math.Min(reference.Age, 10000) * 0.1;
				_reason[i] = (byte)(flag ? 2 : 3);
			}
		}
		for (int j = 0; j < budget; j++)
		{
			int num5 = -1;
			double num6 = 0.0;
			for (int k = 0; k < count; k++)
			{
				if (!(_score[k] < 0.0) && (_reason[k] != 3 || num < worldCap) && (_reason[k] != 1 || num2 < farFreshPerFrame || _slotTier[_renderSlot[k]] != 2) && (num5 < 0 || !(_score[k] <= num6)))
				{
					num5 = k;
					num6 = _score[k];
				}
			}
			if (num5 < 0)
			{
				break;
			}
			_renderList[result++] = num5;
			_score[num5] = -1.0;
			switch (_reason[num5])
			{
			case 1:
				RdFresh++;
				if (_slotTier[_renderSlot[num5]] == 2)
				{
					num2++;
				}
				break;
			case 2:
				RdMove++;
				break;
			case 3:
				num++;
				RdDirty++;
				break;
			}
		}
		return result;
	}

	internal bool GeometryUnchanged(int s, in ShadowLight light)
	{
		ref Slot reference = ref _slots[s];
		if (reference.Ready && reference.DirtyFrames <= 0)
		{
			return reference.DriftSq(in light) < 1E-06;
		}
		return false;
	}

	internal int SolidFacesToDraw(int s, in ShadowLight light)
	{
		ref Slot reference = ref _slots[s];
		if (!reference.Ready || reference.DriftSq(in light) >= 1E-06)
		{
			return 63;
		}
		if (reference.DirtyFrames <= 0 || reference.DirtyFaces == 0)
		{
			return 63;
		}
		return reference.DirtyFaces;
	}

	internal void BeginDraw(int s, in ShadowLight light)
	{
		ref Slot reference = ref _slots[s];
		if (!reference.Ready || reference.DriftSq(in light) >= 1E-06)
		{
			reference.FadeSource = 0;
		}
		if (!reference.Ready)
		{
			reference.DirtyFrames = 0;
			reference.DirtyFaces = 0;
			reference.DirtyWindowStart = 0;
			reference.DirtyWindowDraws = 0;
		}
		else if (reference.DirtyFrames > 0)
		{
			reference.DirtyFrames--;
			if (reference.DirtyFrames == 0)
			{
				reference.DirtyFaces = 0;
			}
			if (reference.DirtyWindowStart == 0 || _frame + 1 - reference.DirtyWindowStart >= _dirtyInterval)
			{
				reference.DirtyWindowStart = _frame + 1;
				reference.DirtyWindowDraws = 0;
			}
			reference.DirtyWindowDraws++;
		}
		reference.FacesDone = 0;
		reference.X = light.WorldX;
		reference.Y = light.WorldY;
		reference.Z = light.WorldZ;
		reference.Range = light.Range;
		reference.Bright = light.Bright;
		reference.Placed = light.Placed;
	}

	internal void EndDraw(int s, bool foliage)
	{
		_slots[s].FacesDone = 6;
		_slots[s].Age = 0;
		_slots[s].Foliage = foliage;
	}

	internal int MarkGeometryChanged(in ChangeBox box, int redraws)
	{
		int num = 0;
		for (int i = 0; i < Capacity; i++)
		{
			ref Slot reference = ref _slots[i];
			if (reference.Ready && !(box.DistanceSq(reference.X, reference.Y, reference.Z) > (double)reference.Range * (double)reference.Range))
			{
				if (reference.DirtyFrames < redraws)
				{
					reference.DirtyFrames = redraws;
				}
				int num2 = CubeGeometry.FacesTouchedByBox(box.MinX - reference.X, box.MaxX - reference.X, box.MinY - reference.Y, box.MaxY - reference.Y, box.MinZ - reference.Z, box.MaxZ - reference.Z);
				reference.DirtyFaces |= ((num2 != 0) ? num2 : 63);
				num++;
			}
		}
		return num;
	}

	internal void Verify(ShadowLight[] lights, int count, CubeTextures targets, List<string> problems, int max)
	{
		for (int i = 0; i < 3; i++)
		{
			int num = _tierStart[i + 1] - _tierStart[i];
			if (num != targets.SlotCount(i) && problems.Count < max)
			{
				problems.Add($"tier {i}: {num} slots in the table, {targets.SlotCount(i)} in its array");
			}
		}
		for (int j = 0; j < count; j++)
		{
			if (problems.Count >= max)
			{
				break;
			}
			int num2 = LightSlot[j];
			int num3 = _renderSlot[j];
			if (num2 >= Capacity || num3 >= Capacity)
			{
				problems.Add($"light {j}: slot {num2} / render {num3} past capacity {Capacity}");
				continue;
			}
			if (num2 < 0)
			{
				if (num3 >= 0)
				{
					problems.Add($"light {j}: renders into slot {num3} but samples nothing");
				}
				continue;
			}
			ref Slot reference = ref _slots[num2];
			if (reference.Owner != j)
			{
				problems.Add($"light {j}: samples slot {num2}, which is owned by light {reference.Owner}");
			}
			if (num3 >= 0 && num3 != num2)
			{
				if (_slots[num3].Owner != j)
				{
					problems.Add($"light {j}: renders into slot {num3}, which is owned by light {_slots[num3].Owner}");
				}
				if (!reference.Ready)
				{
					problems.Add($"light {j}: migrates into slot {num3} while sampling the unfinished slot {num2}");
				}
			}
			if (!reference.Ready)
			{
				continue;
			}
			if (reference.FadeSource > 0)
			{
				int num4 = reference.FadeSource - 1;
				if (num4 >= Capacity || num4 == num2)
				{
					problems.Add($"light {j}: slot {num2} fades from slot {num4}");
				}
				else if (_slots[num4].Owner != j)
				{
					problems.Add($"light {j}: fades from slot {num4}, which is owned by light {_slots[num4].Owner}");
				}
				else if (!_slots[num4].Ready || !SameOrigin(in _slots[num4], in reference))
				{
					problems.Add($"light {j}: fades from slot {num4}, which is not a finished cube from the same point");
				}
			}
			ref ShadowLight reference2 = ref lights[j];
			if (!SameLight(in reference, in reference2, out var _))
			{
				problems.Add($"light {j} ({(reference2.Placed ? "placed" : "carried")} at {reference2.WorldX:F1},{reference2.WorldY:F1},{reference2.WorldZ:F1} reach {reference2.Range:F1}) samples slot {num2} drawn for a {(reference.Placed ? "placed" : "carried")} light at {reference.X:F1},{reference.Y:F1},{reference.Z:F1} reach {reference.Range:F1}");
			}
		}
	}
}
