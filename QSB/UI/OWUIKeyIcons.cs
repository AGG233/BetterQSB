using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace QSB.UI;

/// <summary>
/// Resolves vanilla <see cref="ButtonPromptLibrary"/> key-cap sprites for InputSystem
/// keys and generates crisp procedural 9-slice / HUD vector sprites in memory so no
/// external AssetBundle modifications are required.
/// </summary>
internal static class OWUIKeyIcons
{
	private static readonly Dictionary<KeyCode, Sprite> KeySprites = new();

	private static Sprite _solidSprite;
	private static Sprite _border1PxSprite;
	private static Sprite _border2PxSprite;
	private static Sprite _arrowUpSprite;
	private static Sprite _checkmarkSprite;
	private static Sprite _diamondSprite;

	public static Sprite SolidSprite
	{
		get
		{
			if (_solidSprite == null)
			{
				var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
				{
					hideFlags = HideFlags.DontSave,
					filterMode = FilterMode.Point
				};
				var pixels = new Color32[16];
				for (var i = 0; i < pixels.Length; i++)
				{
					pixels[i] = new Color32(255, 255, 255, 255);
				}
				tex.SetPixels32(pixels);
				tex.Apply(false, true);
				_solidSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
				_solidSprite.hideFlags = HideFlags.DontSave;
			}
			return _solidSprite;
		}
	}

	public static Sprite Border1PxSprite => _border1PxSprite ??= CreateBorderSprite(16, 1);

	public static Sprite Border2PxSprite => _border2PxSprite ??= CreateBorderSprite(16, 2);

	public static Sprite ArrowUpSprite => _arrowUpSprite ??= CreateArrowUpSprite();

	public static Sprite CheckmarkSprite => _checkmarkSprite ??= CreateCheckmarkSprite();

	public static Sprite DiamondSprite => _diamondSprite ??= CreateDiamondSprite();

	public static bool TryGetKeySprite(Key key, out Sprite sprite)
	{
		sprite = null;
		var keyCode = ToKeyCode(key);
		if (keyCode == KeyCode.None)
		{
			return false;
		}

		if (KeySprites.TryGetValue(keyCode, out sprite))
		{
			return sprite != null;
		}

		try
		{
			var tex = ButtonPromptLibrary.SharedInstance?.GetButtonTexture(keyCode);
			if (tex != null && !tex.name.StartsWith("Blank_"))
			{
				sprite = Sprite.Create(
					tex,
					new Rect(0f, 0f, tex.width, tex.height),
					new Vector2(0.5f, 0.5f),
					100f,
					0u,
					SpriteMeshType.FullRect,
					Vector4.zero,
					false);
				sprite.hideFlags = HideFlags.DontSave;
			}
		}
		catch
		{
			sprite = null;
		}

		KeySprites[keyCode] = sprite;
		return sprite != null;
	}

	public static string ShortKeyLabel(Key key) => key switch
	{
		Key.LeftArrow => "←",
		Key.RightArrow => "→",
		Key.UpArrow => "↑",
		Key.DownArrow => "↓",
		Key.Escape => "ESC",
		Key.Enter or Key.NumpadEnter => "ENTER",
		Key.Tab => "TAB",
		Key.Space => "SPACE",
		Key.CapsLock => "CAPS",
		Key.LeftAlt => "L-ALT",
		Key.RightAlt => "R-ALT",
		Key.LeftShift => "L-SHIFT",
		Key.RightShift => "R-SHIFT",
		Key.LeftCtrl => "L-CTRL",
		Key.RightCtrl => "R-CTRL",
		Key.Backspace => "BKSP",
		Key.Minus => "-",
		Key.Equals => "=",
		Key.Slash => "/",
		Key.Backslash => "\\",
		Key.Digit0 => "0",
		>= Key.Digit1 and <= Key.Digit9 => ((int)(key - Key.Digit1) + 1).ToString(),
		>= Key.Numpad0 and <= Key.Numpad9 => "NUM" + (int)(key - Key.Numpad0),
		_ => key.ToString().ToUpperInvariant()
	};

	public static KeyCode ToKeyCode(Key key) => key switch
	{
		Key.None => KeyCode.None,
		Key.Space => KeyCode.Space,
		Key.Enter => KeyCode.Return,
		Key.NumpadEnter => KeyCode.KeypadEnter,
		Key.Tab => KeyCode.Tab,
		Key.Backquote => KeyCode.BackQuote,
		Key.Quote => KeyCode.Quote,
		Key.Semicolon => KeyCode.Semicolon,
		Key.Comma => KeyCode.Comma,
		Key.Period => KeyCode.Period,
		Key.Slash => KeyCode.Slash,
		Key.Backslash => KeyCode.Backslash,
		Key.LeftBracket => KeyCode.LeftBracket,
		Key.RightBracket => KeyCode.RightBracket,
		Key.Minus => KeyCode.Minus,
		Key.Equals => KeyCode.Equals,
		Key.A => KeyCode.A,
		Key.B => KeyCode.B,
		Key.C => KeyCode.C,
		Key.D => KeyCode.D,
		Key.E => KeyCode.E,
		Key.F => KeyCode.F,
		Key.G => KeyCode.G,
		Key.H => KeyCode.H,
		Key.I => KeyCode.I,
		Key.J => KeyCode.J,
		Key.K => KeyCode.K,
		Key.L => KeyCode.L,
		Key.M => KeyCode.M,
		Key.N => KeyCode.N,
		Key.O => KeyCode.O,
		Key.P => KeyCode.P,
		Key.Q => KeyCode.Q,
		Key.R => KeyCode.R,
		Key.S => KeyCode.S,
		Key.T => KeyCode.T,
		Key.U => KeyCode.U,
		Key.V => KeyCode.V,
		Key.W => KeyCode.W,
		Key.X => KeyCode.X,
		Key.Y => KeyCode.Y,
		Key.Z => KeyCode.Z,
		Key.Digit1 => KeyCode.Alpha1,
		Key.Digit2 => KeyCode.Alpha2,
		Key.Digit3 => KeyCode.Alpha3,
		Key.Digit4 => KeyCode.Alpha4,
		Key.Digit5 => KeyCode.Alpha5,
		Key.Digit6 => KeyCode.Alpha6,
		Key.Digit7 => KeyCode.Alpha7,
		Key.Digit8 => KeyCode.Alpha8,
		Key.Digit9 => KeyCode.Alpha9,
		Key.Digit0 => KeyCode.Alpha0,
		Key.LeftShift => KeyCode.LeftShift,
		Key.RightShift => KeyCode.RightShift,
		Key.LeftAlt => KeyCode.LeftAlt,
		Key.RightAlt => KeyCode.RightAlt,
		Key.LeftCtrl => KeyCode.LeftControl,
		Key.RightCtrl => KeyCode.RightControl,
		Key.LeftMeta => KeyCode.LeftCommand,
		Key.RightMeta => KeyCode.RightCommand,
		Key.Escape => KeyCode.Escape,
		Key.LeftArrow => KeyCode.LeftArrow,
		Key.RightArrow => KeyCode.RightArrow,
		Key.UpArrow => KeyCode.UpArrow,
		Key.DownArrow => KeyCode.DownArrow,
		Key.Backspace => KeyCode.Backspace,
		Key.PageDown => KeyCode.PageDown,
		Key.PageUp => KeyCode.PageUp,
		Key.Home => KeyCode.Home,
		Key.End => KeyCode.End,
		Key.Insert => KeyCode.Insert,
		Key.Delete => KeyCode.Delete,
		Key.CapsLock => KeyCode.CapsLock,
		Key.NumLock => KeyCode.Numlock,
		Key.PrintScreen => KeyCode.Print,
		Key.F1 => KeyCode.F1,
		Key.F2 => KeyCode.F2,
		Key.F3 => KeyCode.F3,
		Key.F4 => KeyCode.F4,
		Key.F5 => KeyCode.F5,
		Key.F6 => KeyCode.F6,
		Key.F7 => KeyCode.F7,
		Key.F8 => KeyCode.F8,
		Key.F9 => KeyCode.F9,
		Key.F10 => KeyCode.F10,
		Key.F11 => KeyCode.F11,
		Key.F12 => KeyCode.F12,
		Key.Numpad0 => KeyCode.Keypad0,
		Key.Numpad1 => KeyCode.Keypad1,
		Key.Numpad2 => KeyCode.Keypad2,
		Key.Numpad3 => KeyCode.Keypad3,
		Key.Numpad4 => KeyCode.Keypad4,
		Key.Numpad5 => KeyCode.Keypad5,
		Key.Numpad6 => KeyCode.Keypad6,
		Key.Numpad7 => KeyCode.Keypad7,
		Key.Numpad8 => KeyCode.Keypad8,
		Key.Numpad9 => KeyCode.Keypad9,
		Key.NumpadDivide => KeyCode.KeypadDivide,
		Key.NumpadMultiply => KeyCode.KeypadMultiply,
		Key.NumpadMinus => KeyCode.KeypadMinus,
		Key.NumpadPlus => KeyCode.KeypadPlus,
		Key.NumpadPeriod => KeyCode.KeypadPeriod,
		_ => KeyCode.None
	};

	private static Sprite CreateBorderSprite(int size, int thickness)
	{
		var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
		{
			hideFlags = HideFlags.DontSave,
			filterMode = FilterMode.Point,
			wrapMode = TextureWrapMode.Clamp
		};
		var pixels = new Color32[size * size];
		for (var y = 0; y < size; y++)
		{
			for (var x = 0; x < size; x++)
			{
				var isBorder = x < thickness || x >= size - thickness || y < thickness || y >= size - thickness;
				pixels[y * size + x] = isBorder
					? new Color32(255, 255, 255, 255)
					: new Color32(0, 0, 0, 0);
			}
		}
		tex.SetPixels32(pixels);
		tex.Apply(false, true);

		var b = thickness + 1;
		var sprite = Sprite.Create(
			tex,
			new Rect(0f, 0f, size, size),
			new Vector2(0.5f, 0.5f),
			100f,
			0u,
			SpriteMeshType.FullRect,
			new Vector4(b, b, b, b),
			false);
		sprite.hideFlags = HideFlags.DontSave;
		return sprite;
	}

	private static Sprite CreateArrowUpSprite()
	{
		const int size = 32;
		var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
		{
			hideFlags = HideFlags.DontSave,
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Clamp
		};
		var pixels = new Color32[size * size];
		// Clean chevron / compass pointer pointing upward (+Y).
		for (var y = 0; y < size; y++)
		{
			for (var x = 0; x < size; x++)
			{
				var nx = (x + 0.5f) / size * 2f - 1f; // -1..1
				var ny = (y + 0.5f) / size * 2f - 1f; // -1..1
				var insideOuter = ny <= 0.85f && Mathf.Abs(nx) <= (0.85f - ny) * 0.58f && ny >= -0.68f;
				var cutout = ny <= -0.25f && Mathf.Abs(nx) <= (-0.25f - ny) * 0.72f + 0.14f;
				var alpha = insideOuter && !cutout ? (byte)255 : (byte)0;
				pixels[y * size + x] = new Color32(255, 255, 255, alpha);
			}
		}
		tex.SetPixels32(pixels);
		tex.Apply(false, true);
		var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
		sprite.hideFlags = HideFlags.DontSave;
		return sprite;
	}

	private static Sprite CreateCheckmarkSprite()
	{
		const int size = 24;
		var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
		{
			hideFlags = HideFlags.DontSave,
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Clamp
		};
		var pixels = new Color32[size * size];
		var a = new Vector2(4f, 12f);
		var b = new Vector2(9.5f, 6.5f);
		var c = new Vector2(19.5f, 17.5f);
		for (var y = 0; y < size; y++)
		{
			for (var x = 0; x < size; x++)
			{
				var p = new Vector2(x + 0.5f, y + 0.5f);
				var d = Mathf.Min(DistToSegment(p, a, b), DistToSegment(p, b, c));
				var cov = Mathf.Clamp01(1.8f - d);
				pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(cov * 255f));
			}
		}
		tex.SetPixels32(pixels);
		tex.Apply(false, true);
		var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
		sprite.hideFlags = HideFlags.DontSave;
		return sprite;
	}

	private static Sprite CreateDiamondSprite()
	{
		const int size = 16;
		var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
		{
			hideFlags = HideFlags.DontSave,
			filterMode = FilterMode.Bilinear,
			wrapMode = TextureWrapMode.Clamp
		};
		var pixels = new Color32[size * size];
		for (var y = 0; y < size; y++)
		{
			for (var x = 0; x < size; x++)
			{
				var nx = Mathf.Abs((x + 0.5f) / size * 2f - 1f);
				var ny = Mathf.Abs((y + 0.5f) / size * 2f - 1f);
				var cov = Mathf.Clamp01((0.82f - (nx + ny)) * 6f);
				pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(cov * 255f));
			}
		}
		tex.SetPixels32(pixels);
		tex.Apply(false, true);
		var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
		sprite.hideFlags = HideFlags.DontSave;
		return sprite;
	}

	private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
	{
		var ab = b - a;
		var lenSq = ab.sqrMagnitude;
		if (lenSq < 0.0001f)
		{
			return Vector2.Distance(p, a);
		}
		var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
		return Vector2.Distance(p, a + ab * t);
	}
}
