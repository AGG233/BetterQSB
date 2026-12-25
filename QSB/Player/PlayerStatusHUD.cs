using QSB.Companion;
using QSB.Inputs;
using UnityEngine.InputSystem;
using QSB.Spectate;
using QSB.TriggerSync.WorldObjects;
using QSB.Utility;
using UnityEngine;

namespace QSB.Player;

/// <summary>
/// on-screen feedback for the two states that otherwise have no visible sign at all:
/// being invisible (you cannot see yourself) and spectating (you are looking through
/// someone else's eyes).
/// <para/>
/// the persistent readout is drawn at the top of the screen while a state is active, and
/// <see cref="Notify"/> posts the game's own one-shot notification when it changes.
/// </summary>
public class PlayerStatusHUD : MonoBehaviour, IAddComponentOnStart
{
	private const float Padding = 8f;
	private const int FontSize = 14;

	private static GUIStyle _style;
	private GUIStyle _signalStyle;

	public static void ResetSession()
	{
		_style = null;
	}

	/// <summary>
	/// post a short message in the game's HUD notification style.
	/// </summary>
	public static void Notify(string message)
	{
		var manager = NotificationManager.SharedInstance;
		if (manager == null || string.IsNullOrEmpty(message))
		{
			return;
		}

		manager.PostNotification(new NotificationData(NotificationTarget.Player, message, 3f));
	}

	private static GUIStyle GetStyle()
	{
		if (_style == null)
		{
			_style = new GUIStyle(GUI.skin.label)
			{
				fontSize = FontSize,
				fontStyle = FontStyle.Bold,
				alignment = TextAnchor.MiddleCenter,
				wordWrap = false
			};
		}

		_style.font = TextTranslation.GetFont(true);
		_style.normal.textColor = Color.white;
		return _style;
	}

	private void OnGUI()
	{
		if (Event.current.type != EventType.Repaint)
		{
			return;
		}

		// both states are multiplayer only, and this runs every frame from the title screen on.
		// bailing out first also keeps us away from any player lookup while there is no player.
		if (!QSBCore.IsInMultiplayer)
		{
			return;
		}

		var finale = QSBInflationTrigger.Current;
		if (finale?.FinaleStarted == true)
		{
			ShowSignal(finale);
			return;
		}

		var invisible = QSBInvisibility.IsInvisible;

		var spectateManager = SpectateManager.Instance;
		var spectating = spectateManager != null && spectateManager.IsSpectating;

		if (!invisible && !spectating)
		{
			return;
		}

		var text = string.Empty;
		var chinese = CompanionSession.Chinese;

		if (invisible)
		{
			var key = CompanionKeys.Get(Key.V);
			text = chinese ? $"隐身中     [{key}] 退出" : $"INVISIBLE     [{key}] exit";
		}

		if (spectating)
		{
			var targetName = SpectateManager.GetDisplayName(spectateManager.SpectateTarget);

			if (text.Length > 0)
			{
				text += '\n';
			}

			var viewMode = spectateManager.FollowTargetView
				? (chinese ? "跟随" : "FOLLOW")
				: (chinese ? "自由" : "FREE");
			var holdMode = spectateManager.HoldToSpectate
				? (chinese ? "按住" : "HOLD")
				: (chinese ? "持续" : "TOGGLE");
			var arrows = $"{CompanionKeys.Get(Key.LeftArrow)}/{CompanionKeys.Get(Key.RightArrow)}";
			if (arrows == "LeftArrow/RightArrow") arrows = "←/→";
			text += chinese
				? $"观战中：{targetName}     [{arrows}] 切换     [{CompanionKeys.Get(Key.T)}] 视角：{viewMode}     [{CompanionKeys.Get(Key.B)}] 退出     [{CompanionKeys.Get(Key.H)}] 模式：{holdMode}"
				: $"SPECTATING: {targetName}     [{arrows}] switch     [{CompanionKeys.Get(Key.T)}] view: {viewMode}     [{CompanionKeys.Get(Key.B)}] exit     [{CompanionKeys.Get(Key.H)}] mode: {holdMode}";
		}

		var style = GetStyle();
		var size = style.CalcSize(new GUIContent(text));
		var rect = new Rect(
			(Screen.width - size.x) / 2f - Padding,
			10f,
			size.x + Padding * 2f,
			size.y + Padding * 2f);

		GUI.color = new Color(0f, 0f, 0f, 0.6f);
		GUI.DrawTexture(rect, Texture2D.whiteTexture);
		GUI.color = Color.white;

		GUI.Label(rect, text, style);
	}

	// The helmet HUD and normal prompts can disappear when entering the sphere.
	private void ShowSignal(QSBInflationTrigger finale)
	{
		var timeLeft = finale.MessageUntil - Time.time;
		var waiting = timeLeft <= 0 && finale.WaitingFor > 0;
		if (!waiting && (timeLeft <= 0 || string.IsNullOrEmpty(finale.SignalMessage)))
		{
			return;
		}

		var text = finale.SignalMessage;
		if (waiting)
		{
			text = QSBInflationTrigger.Chinese
				? $"等待其余 {finale.WaitingFor} 名同伴"
				: $"WAITING FOR COMPANIONS   {finale.WaitingFor}";
		}

		_signalStyle ??= new GUIStyle(GUI.skin.label)
		{
			font = TextTranslation.GetFont(true),
			richText = false,
			alignment = TextAnchor.MiddleCenter
		};
		_signalStyle.fontSize = Mathf.Max(15, Screen.height / 52);
		var rect = new Rect(0, Screen.height * .76f, Screen.width, _signalStyle.fontSize * 3);
		var alpha = waiting ? .7f : Mathf.Clamp01(timeLeft * 2);
		_signalStyle.normal.textColor = new Color(0, 0, 0, alpha);
		GUI.Label(rect, text, _signalStyle);
		rect.y -= 2;
		_signalStyle.normal.textColor = new Color(1f, .86f, .66f, alpha);
		GUI.Label(rect, text, _signalStyle);
	}
}
