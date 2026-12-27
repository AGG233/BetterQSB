using UnityEngine;

namespace QSB.HUD;

internal static class EyeSymbol
{
	internal static readonly Color NormalColor = new(.55f, .74f, .73f, .9f);
	private static Sprite _fallback;

	internal static Sprite Get()
	{
		foreach (var obj in Resources.FindObjectsOfTypeAll<ShipLogAstroObject>())
			if (obj != null && obj._id == "EYE_OF_THE_UNIVERSE" && obj._image != null && obj._image.sprite != null)
				return obj._image.sprite;
		if (_fallback != null) return _fallback;

		// The Eye scene can load directly without the ship-log atlas.
		var tex = new Texture2D(96, 96, TextureFormat.RGBA32, false);
		for (int y = 0; y < 96; y++)
		for (int x = 0; x < 96; x++)
		{
			var v = new Vector2(x - 48, y - 48);
			var r = v.magnitude;
			var angle = Mathf.Atan2(v.y, v.x);
			var ring = 24 + 2 * Mathf.Sin(angle * 6);
			var ray = Mathf.Abs(Mathf.Sin(6 * angle + .31f * Mathf.Sin(r * .5f)));
			bool ink = r < 8 || Mathf.Abs(r - ring) < 2.6f || r > ring && r < 43 + Mathf.Sin(3 * angle) * 3 && ray < .31f;
			tex.SetPixel(x, y, ink ? Color.white : Color.clear);
		}
		tex.Apply(false, true);
		_fallback = Sprite.Create(tex, new Rect(0, 0, 96, 96), Vector2.one * .5f);
		return _fallback;
	}
}
