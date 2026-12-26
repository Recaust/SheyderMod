namespace SheyderMod.Features.DynamicShadows.Lights;

internal static class NearestFirst
{
	internal static void Insert(ShadowLight[] lights, double[] keys, ref int count, int cap, in ShadowLight light, double key)
	{
		if (count != cap || !(key >= keys[cap - 1]))
		{
			int num = ((count < cap) ? count : (cap - 1));
			while (num > 0 && keys[num - 1] > key)
			{
				lights[num] = lights[num - 1];
				keys[num] = keys[num - 1];
				num--;
			}
			lights[num] = light;
			keys[num] = key;
			if (count < cap)
			{
				count++;
			}
		}
	}
}
