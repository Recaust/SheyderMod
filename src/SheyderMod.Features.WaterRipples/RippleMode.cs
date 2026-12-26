using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace SheyderMod.Features.WaterRipples;

[JsonConverter(typeof(StringEnumConverter))]
public enum RippleMode
{
	Surface,
	Ssr,
	Both
}
